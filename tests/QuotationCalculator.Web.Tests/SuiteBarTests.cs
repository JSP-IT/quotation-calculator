using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotationCalculator.Web.Auth;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

public sealed class SuiteBarParseTests
{
    private const string Suite = "https://apps.example.com";

    private static SuiteBarAnswer? Parse(string json) => SuiteBarClient.Parse(JsonSerializer.Deserialize<JsonElement>(json), Suite);

    [Fact]
    public void A_valid_answer_is_kept_and_the_text_stays_plain_text()
    {
        var bar = Parse("""
            {"contract": 1, "unread": 3, "unreadText": "3 unread", "complete": false, "panelUrl": "https://apps.example.com/notifications?x=1",
             "messages": [{"id": 7, "severity": "warning", "text": "Break on <b>Saturday</b>\n8–10.", "link": "https://status.example.com/", "ends": "2026-12-13T08:00:00Z"},
                          {"id": 8, "severity": "danger", "text": "Welcome", "link": null}]}
            """)!;
        Assert.Equal((3, "3 unread", false, "https://apps.example.com/notifications?x=1", "3"), (bar.Unread, bar.UnreadText, bar.Complete, bar.PanelUrl, bar.Badge));
        Assert.Equal([new SuiteBarMessage(7, "warning", "Break on <b>Saturday</b> 8–10.", "https://status.example.com/"), new SuiteBarMessage(8, "info", "Welcome", null)],
            bar.Messages);
        Assert.Equal("99+", (bar with { Unread = 100 }).Badge);
        Assert.Equal("99", (bar with { Unread = 99 }).Badge);
    }

    [Theory]
    [InlineData("""{"contract": 2, "unread": 1, "unreadText": "1 unread"}""")]
    [InlineData("""{"unread": 1, "unreadText": "1 unread"}""")]
    [InlineData("""{"contract": 1, "unread": -1, "unreadText": "x"}""")]
    [InlineData("""{"contract": 1, "unread": 1.5, "unreadText": "x"}""")]
    [InlineData("""{"contract": 1, "unread": "1", "unreadText": "x"}""")]
    [InlineData("""{"contract": 1, "unread": 1}""")]
    [InlineData("""{"contract": 1, "unread": 1, "unreadText": " "}""")]
    [InlineData("""{"contract": 1, "unread": 1, "unreadText": "this text is far longer than forty characters"}""")]
    [InlineData("""[]""")]
    public void An_answer_that_does_not_fit_gives_no_bar(string json) => Assert.Null(Parse(json));

    [Fact]
    public void Messages_that_do_not_fit_are_left_out_and_bad_links_dropped()
    {
        var many = string.Join(",", Enumerable.Range(1, 15).Select(i => $$"""{"id": {{i + 100}}, "severity": "info", "text": "Message {{i}}"}"""));
        var bar = Parse($$"""
            {"contract": 1, "unread": 0, "unreadText": "0 unread", "panelUrl": "https://apps.example.com.evil.example/notifications",
             "messages": [{"id": 0, "text": "zero"}, {"id": -3, "text": "negative"}, {"id": "4", "text": "string id"}, {"id": 5, "text": ""},
                          {"id": 6, "text": "{{new string('x', 501)}}"}, {"id": 9, "text": "javascript link", "link": "javascript:alert(1)"},
                          {"id": 9, "text": "the same id again"}, {{many}}]}
            """)!;
        Assert.Equal($"{Suite}/notifications", bar.PanelUrl);
        Assert.Equal(10, bar.Messages.Count);
        Assert.Equal(new SuiteBarMessage(9, "info", "javascript link", null), bar.Messages[0]);
        Assert.Equal(Enumerable.Range(101, 9).Select(i => (long)i), bar.Messages.Skip(1).Select(m => m.Id));
        Assert.True(bar.Complete);
    }

    [Theory]
    [InlineData("https://apps.example.com/notifications", true)]
    [InlineData("https://apps.example.com", true)]
    [InlineData("https://apps.example.com.evil.example/notifications", false)]
    [InlineData("https://other.example.com/notifications", false)]
    [InlineData("/notifications", false)]
    [InlineData("javascript:alert(1)", false)]
    public void The_panel_link_must_be_under_the_suite_address(string url, bool under) => Assert.Equal(under, SuiteBarClient.IsUnder(url, Suite));

    private static SuiteSettings Load(Dictionary<string, string?> values) =>
        SuiteSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    [Fact]
    public void The_bar_needs_single_sign_on_and_the_suite_url_and_calls_the_internal_address()
    {
        var sso = new Dictionary<string, string?>(FakeOidcProvider.Settings(localLogin: true).Select(kv => KeyValuePair.Create(kv.Key, (string?)kv.Value)));
        sso.Remove("SUITE_URL");
        Assert.False(Load(new(sso)).SuiteBarEnabled);
        Assert.False(Load(new(sso)).KeepsTokens);
        Assert.False(Load(new() { ["SUITE_URL"] = "https://apps.example.com" }).SuiteBarEnabled);

        var bar = Load(new(sso) { ["SUITE_URL"] = "https://apps.example.com/" });
        Assert.Equal((true, true, "https://apps.example.com"), (bar.SuiteBarEnabled, bar.KeepsTokens, bar.SuiteApiUrl));
        var inside = Load(new(sso) { ["SUITE_URL"] = "https://apps.example.com", ["SUITE_INTERNAL_URL"] = " http://portal:8080/ " });
        Assert.Equal(("http://portal:8080", "https://apps.example.com"), (inside.SuiteApiUrl, inside.SuiteUrl));

        // Each call to another app keeps the tokens too.
        Assert.True(Load(new(sso) { ["SUITE_CATALOG_URL"] = "http://pricelists:8080" }).KeepsTokens);
        Assert.True(Load(new(sso) { ["SUITE_CONTRACT_URL"] = "http://contracts:8080" }).KeepsTokens);
        Assert.True(Load(new(sso) { ["SUITE_DIRECTORY_URL"] = "http://contracts:8080" }).KeepsTokens);

        var e = Assert.Throws<InvalidOperationException>(() => Load(new(sso) { ["SUITE_URL"] = "https://apps.example.com", ["SUITE_INTERNAL_URL"] = "portal:8080" }));
        Assert.Contains("SUITE_INTERNAL_URL must start with", e.Message, StringComparison.Ordinal);
    }
}

/// <summary>
/// The suite dashboard's <c>/api/suite-bar</c> in memory, reached through the app's HTTP client for the suite apps.
/// Records every request; a queued answer replaces the next default answer.
/// </summary>
public sealed class FakeDashboard : HttpMessageHandler
{
    public const string InternalUrl = "http://portal.internal.test";

    public const string DefaultAnswer = """
        {"contract": 1, "unread": 3, "unreadText": "3 unread", "complete": true, "panelUrl": "http://suite.example.test/notifications",
         "messages": [{"id": 7, "severity": "warning", "text": "Service break on <b>Saturday</b>.", "link": "https://status.example.com/", "ends": "2026-12-19T08:00:00Z"},
                      {"id": 8, "severity": "info", "text": "New version of the suite", "link": null}]}
        """;

    public sealed record Received(HttpMethod Method, Uri Url, string? Authorization, string? Language, string? Body = null, string? ContentType = null);

    /// <summary>The language the person has chosen in the suite, in the default answers; a <c>PUT</c> changes it.</summary>
    public string? Language { get; set; }

    public ConcurrentQueue<Received> Requests { get; } = new();

    public ConcurrentQueue<Func<CancellationToken, Task<HttpResponseMessage>>> Answers { get; } = new();

    public void Answer(HttpStatusCode status, string? json = null) => Answers.Enqueue(_ => Task.FromResult(Json(status, json)));

    public void Down() => Answers.Enqueue(_ => throw new HttpRequestException("Connection refused (test)."));

    public void Hang() => Answers.Enqueue(async ct =>
    {
        await Task.Delay(Timeout.Infinite, ct);
        return Json(HttpStatusCode.OK, DefaultAnswer);
    });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Yield();
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new Received(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
            request.Headers.AcceptLanguage.Count > 0 ? request.Headers.AcceptLanguage.ToString() : null, body, request.Content?.Headers.ContentType?.ToString()));
        if (Answers.TryDequeue(out var answer))
        {
            return await answer(cancellationToken);
        }

        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Get && path == "/api/suite-bar")
        {
            return Json(HttpStatusCode.OK, Language is null ? DefaultAnswer : DefaultAnswer.Replace("{\"contract\": 1,", $"{{\"contract\": 1, \"language\": \"{Language}\",", StringComparison.Ordinal));
        }
        if (request.Method == HttpMethod.Put && path == "/api/suite-bar/language")
        {
            Language = JsonSerializer.Deserialize<JsonElement>(body!).GetProperty("language").GetString();
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (request.Method == HttpMethod.Post && path.StartsWith("/api/suite-bar/messages/", StringComparison.Ordinal) && path.EndsWith("/dismiss", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        return Json(HttpStatusCode.NotFound, """{"error": "not_found", "message": "Not found."}""");
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string? json) =>
        new(status) { Content = new StringContent(json ?? string.Empty, Encoding.UTF8, "application/json") };
}

/// <summary>The app with single sign-on (and passwords), SUITE_URL and SUITE_INTERNAL_URL, the fake provider, a fake dashboard and a clock the tests move.</summary>
public sealed class SuiteBarFixture : IAsyncDisposable
{
    public FakeOidcProvider Provider { get; } = new();

    public FakeDashboard Dashboard { get; } = new();

    public FakeClock Clock { get; } = new(DateTimeOffset.UtcNow);

    public AppFactory App { get; }

    public SuiteBarFixture()
    {
        var settings = FakeOidcProvider.Settings(localLogin: true);
        settings["SUITE_INTERNAL_URL"] = FakeDashboard.InternalUrl + "/";
        App = new AppFactory { Provider = Provider, Settings = settings, SuiteApps = Dashboard, Clock = Clock };
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Provider.Dispose();
        Dashboard.Dispose();
    }
}

public sealed class SuiteBarTests : IClassFixture<SuiteBarFixture>
{
    private readonly SuiteBarFixture fixture;
    private readonly FakeOidcProvider provider;
    private readonly FakeDashboard dashboard;

    public SuiteBarTests(SuiteBarFixture fixture)
    {
        this.fixture = fixture;
        provider = fixture.Provider;
        dashboard = fixture.Dashboard;
        dashboard.Requests.Clear();
        dashboard.Answers.Clear();
        provider.RefuseRefresh = false;
        provider.RefreshDelay = TimeSpan.Zero;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SuiteBarClient Bar => fixture.App.Services.GetRequiredService<SuiteBarClient>();

    /// <summary>Signs in with single sign-on and returns the client and the session as the app reads it from the cookie.</summary>
    private async Task<(HttpClient Client, AuthenticationTicket Session)> SignInAsync(string subject)
    {
        var (client, callback) = await SingleSignOnTests.SignInAsync(fixture.App, provider, FakeOidcProvider.Person(subject, subject + "@example.com", "user"));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = string.Join("; ", callback.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        var options = fixture.App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = options.TicketDataFormat.Unprotect(options.CookieManager.GetRequestCookie(http, options.Cookie.Name!))!;
        dashboard.Requests.Clear();
        return (client, ticket);
    }

    [Fact]
    public async Task The_bar_comes_from_the_internal_address_with_the_person_s_token_and_is_kept_for_a_minute()
    {
        var (_, session) = await SignInAsync("bar-keep");
        var user = session.Principal;
        // SUITE_URL alone is enough for the session to keep its tokens.
        Assert.NotNull(user.FindFirstValue(SuiteTokenStore.SessionClaim));
        var token = provider.AccessTokens.Last();

        var bar = await Bar.GetAsync(user, "fi", Ct);

        Assert.NotNull(bar);
        Assert.Equal((3, "3 unread", "http://suite.example.test/notifications"), (bar.Unread, bar.UnreadText, bar.PanelUrl));
        Assert.Equal([7L, 8L], bar.Messages.Select(m => m.Id));
        Assert.Equal("Service break on <b>Saturday</b>.", bar.Messages[0].Text);
        var request = Assert.Single(dashboard.Requests);
        Assert.Equal((HttpMethod.Get, $"{FakeDashboard.InternalUrl}/api/suite-bar", "Bearer " + token, "fi"),
            (request.Method, request.Url.AbsoluteUri, request.Authorization, request.Language));

        // The same session asks again within a minute: no new call. Another language is asked on its own.
        Assert.Same(bar, await Bar.GetAsync(user, "fi", Ct));
        Assert.Single(dashboard.Requests);
        await Bar.GetAsync(user, "en", Ct);
        Assert.Equal(2, dashboard.Requests.Count);
        fixture.Clock.Now += TimeSpan.FromSeconds(61);
        await Bar.GetAsync(user, "fi", Ct);
        Assert.Equal(3, dashboard.Requests.Count);

        // A dismissal is forwarded with the token and forgets the kept answers.
        await Bar.DismissAsync(user, 7, "fi", Ct);
        var dismissal = dashboard.Requests.Last();
        Assert.Equal((HttpMethod.Post, $"{FakeDashboard.InternalUrl}/api/suite-bar/messages/7/dismiss", "Bearer " + token),
            (dismissal.Method, dismissal.Url.AbsoluteUri, dismissal.Authorization));
        await Bar.GetAsync(user, "fi", Ct);
        Assert.Equal(5, dashboard.Requests.Count);
    }

    [Fact]
    public async Task Without_stored_tokens_there_is_no_bar_and_no_call()
    {
        var (_, session) = await SignInAsync("bar-without");

        // A password session, or one from before a restart: no session id, or one the store does not know.
        var password = AppClaims.CreatePrincipal(new AppUser { Id = session.Principal.UserId()!.Value, DisplayName = "X", Email = "x@example.com" });
        Assert.Null(await Bar.GetAsync(password, "en", Ct));
        var unknown = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, session.Principal.UserId()!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
             new Claim(SuiteTokenStore.SessionClaim, "unknown-session")],
            CookieAuthenticationDefaults.AuthenticationScheme));
        Assert.Null(await Bar.GetAsync(unknown, "en", Ct));
        await Bar.DismissAsync(unknown, 7, "en", Ct);
        Assert.Empty(dashboard.Requests);
    }

    [Theory]
    [InlineData("down")]
    [InlineData("500")]
    [InlineData("401")]
    [InlineData("garbage")]
    [InlineData("contract")]
    public async Task When_the_dashboard_fails_there_is_no_bar(string failure)
    {
        var (_, session) = await SignInAsync("bar-fail-" + failure);
        switch (failure)
        {
            case "down":
                dashboard.Down();
                break;
            case "500":
                dashboard.Answer(HttpStatusCode.InternalServerError, """{"error": "internal", "message": "Oops."}""");
                break;
            case "401":
                dashboard.Answer(HttpStatusCode.Unauthorized, """{"error": "invalid_token", "message": "No."}""");
                break;
            case "garbage":
                dashboard.Answer(HttpStatusCode.OK, "<html>not json</html>");
                break;
            default:
                dashboard.Answer(HttpStatusCode.OK, """{"contract": 2, "unread": 1, "unreadText": "1 unread"}""");
                break;
        }

        Assert.Null(await Bar.GetAsync(session.Principal, "en", Ct));
        Assert.Single(dashboard.Requests);

        // A failed answer is kept for a minute too, so a dashboard in trouble is not asked again at once.
        Assert.Null(await Bar.GetAsync(session.Principal, "en", Ct));
        Assert.Single(dashboard.Requests);
    }

    [Fact]
    public async Task A_dashboard_that_does_not_answer_in_three_seconds_gives_no_bar()
    {
        var (_, session) = await SignInAsync("bar-slow");
        dashboard.Hang();
        var started = TimeProvider.System.GetTimestamp();

        Assert.Null(await Bar.GetAsync(session.Principal, "en", Ct));

        Assert.InRange(TimeProvider.System.GetElapsedTime(started), TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task An_expiring_token_is_refreshed_first_and_a_refused_refresh_gives_no_bar()
    {
        var (_, session) = await SignInAsync("bar-refresh");
        var refreshes = provider.Refreshes;

        // 4 min 40 s later the token expires within 30 seconds: it is refreshed first and the new one is used.
        fixture.Clock.Now += TimeSpan.FromSeconds(280);
        Assert.NotNull(await Bar.GetAsync(session.Principal, "en", Ct));
        Assert.Equal(refreshes + 1, provider.Refreshes);
        Assert.Equal("Bearer " + provider.AccessTokens.Last(), Assert.Single(dashboard.Requests).Authorization);

        var (_, refused) = await SignInAsync("bar-refused");
        provider.RefuseRefresh = true;
        fixture.Clock.Now += TimeSpan.FromSeconds(280);
        Assert.Null(await Bar.GetAsync(refused.Principal, "en", Ct));
        Assert.Empty(dashboard.Requests);
    }

    [Fact]
    public async Task A_failed_dismissal_is_ignored()
    {
        var (_, session) = await SignInAsync("bar-dismiss");
        dashboard.Down();
        await Bar.DismissAsync(session.Principal, 7, "en", Ct);
        dashboard.Answer(HttpStatusCode.NotFound, """{"error": "not_found", "message": "Unknown message."}""");
        await Bar.DismissAsync(session.Principal, 8, "en", Ct);
        Assert.Equal(2, dashboard.Requests.Count);
    }

    [Fact]
    public async Task The_page_endpoints_answer_the_signed_in_person_and_the_dismissal_needs_the_antiforgery_token()
    {
        var (client, _) = await SignInAsync("bar-page");

        var response = await client.GetAsync(new Uri(SuiteBarClient.Path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((3, "3 unread", true, "http://suite.example.test/notifications"), (body.GetProperty("unread").GetInt32(),
            body.GetProperty("unreadText").GetString(), body.GetProperty("complete").GetBoolean(), body.GetProperty("panelUrl").GetString()));
        var message = body.GetProperty("messages")[0];
        Assert.Equal((7, "warning", "Service break on <b>Saturday</b>.", "https://status.example.com/"), (message.GetProperty("id").GetInt32(),
            message.GetProperty("severity").GetString(), message.GetProperty("text").GetString(), message.GetProperty("link").GetString()));
        Assert.False(body.TryGetProperty("badge", out _));

        // Signed out: no bar, and no redirect to the sign-in page.
        var anonymous = await fixture.App.Client().GetAsync(new Uri(SuiteBarClient.Path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NoContent, anonymous.StatusCode);

        // The dismissal: refused without the antiforgery token, forwarded with it.
        var dismiss = new Uri(SuiteBarClient.Path + "/messages/7/dismiss", UriKind.Relative);
        using (var empty = new FormUrlEncodedContent([]))
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(dismiss, empty, Ct)).StatusCode);
        }

        Assert.DoesNotContain(dashboard.Requests, r => r.Method == HttpMethod.Post);
        var page = await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var token = Html.HiddenFields(await page.Content.ReadAsStringAsync(Ct))["__RequestVerificationToken"];
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(dismiss, form, Ct)).StatusCode);
        Assert.Contains(dashboard.Requests, r => r.Method == HttpMethod.Post && r.Url.AbsolutePath == "/api/suite-bar/messages/7/dismiss");
    }

    [Fact]
    public async Task Without_the_suite_address_a_single_sign_on_session_keeps_no_tokens_and_has_no_bar()
    {
        var settings = FakeOidcProvider.Settings(localLogin: false);
        settings.Remove("SUITE_URL");
        await using var app = new AppFactory { Provider = provider, Settings = settings, SuiteApps = dashboard };
        var (client, callback) = await SingleSignOnTests.SignInAsync(app, provider, FakeOidcProvider.Person("bar-alone", "bar-alone@example.com", "user"));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = string.Join("; ", callback.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
        Assert.Null(options.TicketDataFormat.Unprotect(options.CookieManager.GetRequestCookie(http, options.Cookie.Name!))!.Principal
            .FindFirstValue(SuiteTokenStore.SessionClaim));

        Assert.False(app.Services.GetRequiredService<SuiteBarClient>().Enabled);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync(new Uri(SuiteBarClient.Path, UriKind.Relative), Ct)).StatusCode);
        Assert.DoesNotContain("suite-link", await client.GetStringAsync(new Uri("/quotes", UriKind.Relative), Ct), StringComparison.Ordinal);
        Assert.Empty(dashboard.Requests);
    }
}
