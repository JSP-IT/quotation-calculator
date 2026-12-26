using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

/// <summary>The language of the app and of JSP-IT Business Suite are one: chosen in either, it holds in both.</summary>
public sealed partial class SuiteLanguageTests : IClassFixture<SuiteBarFixture>
{
    private const string LanguageCookie = ".AspNetCore.Culture=";

    private static readonly Uri Page = new("/quotes", UriKind.Relative);
    private static readonly Uri Bar = new(SuiteBarClient.Path, UriKind.Relative);
    private static readonly Uri Follow = new(SuiteBarClient.Path + "/language", UriKind.Relative);

    private readonly SuiteBarFixture fixture;
    private readonly FakeDashboard dashboard;

    public SuiteLanguageTests(SuiteBarFixture fixture)
    {
        this.fixture = fixture;
        dashboard = fixture.Dashboard;
        dashboard.Requests.Clear();
        dashboard.Answers.Clear();
        dashboard.Language = null;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [GeneratedRegex("<html lang=\"([a-z]+)\"")]
    private static partial Regex HtmlLanguage();

    /// <summary>Signs in with single sign-on; the language is the one in the dashboard's link to the app.</summary>
    private async Task<(HttpClient Client, HttpResponseMessage Callback)> SignInAsync(string subject, string? lang = null)
    {
        var (client, callback) = await SingleSignOnTests.SignInAsync(fixture.App, fixture.Provider,
            FakeOidcProvider.Person(subject, subject + "@example.com", "user"), lang: lang);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        return (client, callback);
    }

    internal static async Task<string> PageLanguageAsync(HttpClient client) =>
        HtmlLanguage().Match(await client.GetStringAsync(Page, Ct)).Groups[1].Value;

    internal static async Task<HttpResponseMessage> FollowAsync(HttpClient client, string? language = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Html.HiddenFields(await client.GetStringAsync(Page, Ct))["__RequestVerificationToken"],
        };
        if (language is not null)
        {
            fields["language"] = language;
        }

        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync(Follow, form, Ct);
    }

    /// <summary>The person as the app reads them from the session cookie that a response sets.</summary>
    private ClaimsPrincipal Session(HttpResponseMessage response)
    {
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        var options = fixture.App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
        return options.TicketDataFormat.Unprotect(options.CookieManager.GetRequestCookie(http, options.Cookie.Name!))!.Principal;
    }

    [Fact]
    public async Task The_language_of_the_sign_in_address_decides_the_first_page_and_is_kept()
    {
        // Without a language the app is in its default one.
        Assert.Equal("fi", await PageLanguageAsync((await SignInAsync("lang-address")).Client));

        var (client, callback) = await SignInAsync("lang-address", "en");
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), c => c.StartsWith(LanguageCookie, StringComparison.Ordinal));
        Assert.Contains("en-GB", cookie, StringComparison.Ordinal);
        Assert.Contains("max-age=31536000", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("en", await PageLanguageAsync(client));
        Assert.Equal("en", await PageLanguageAsync(client));

        Assert.Equal("en", (await SingleSignOnTests.StartAsync(fixture.App, lang: "en")).Query["ui_locales"]);
        // The dashboard knows its own choice: nothing is sent to it.
        Assert.DoesNotContain(dashboard.Requests, r => r.Method == HttpMethod.Put);
    }

    [Theory]
    [InlineData("sv")]
    [InlineData("EN")]
    [InlineData("en fi")]
    [InlineData("")]
    public async Task An_unknown_language_in_the_address_changes_nothing(string lang)
    {
        Assert.DoesNotContain("ui_locales", (await SingleSignOnTests.StartAsync(fixture.App, lang: lang)).Query.Keys);
        var (client, callback) = await SignInAsync("lang-unknown", lang);
        Assert.DoesNotContain(callback.Headers.GetValues("Set-Cookie"), c => c.StartsWith(LanguageCookie, StringComparison.Ordinal));
        Assert.Equal("fi", await PageLanguageAsync(client));
    }

    [Fact]
    public async Task A_refused_sign_in_tells_it_in_the_language_of_the_address()
    {
        var (_, callback) = await SingleSignOnTests.SignInAsync(fixture.App, fixture.Provider, FakeOidcProvider.Person("lang-refused", "lang-refused@example.com"), lang: "en");
        Assert.Equal(HttpStatusCode.Forbidden, callback.StatusCode);
        var page = await callback.Content.ReadAsStringAsync(Ct);
        Assert.Contains("<html lang=\"en\"", page, StringComparison.Ordinal);
        Assert.Contains("Quotation Calculator</title>", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_language_of_the_bar_is_taken_into_use_and_kept()
    {
        var (client, _) = await SignInAsync("lang-bar", "fi");
        dashboard.Language = "en";
        Assert.Contains("\"language\":\"en\"", await client.GetStringAsync(Bar, Ct), StringComparison.Ordinal);

        using (var empty = new FormUrlEncodedContent([]))
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Follow, empty, Ct)).StatusCode);
        }

        Assert.Equal("fi", await PageLanguageAsync(client));

        // What the page sends does not matter: the language is the dashboard's.
        Assert.Equal(HttpStatusCode.NoContent, (await FollowAsync(client, "fi")).StatusCode);
        Assert.Equal("en", await PageLanguageAsync(client));
        // The session goes on with its bar, and the choice is not sent back.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Bar, Ct)).StatusCode);
        Assert.DoesNotContain(dashboard.Requests, r => r.Method == HttpMethod.Put);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("sv")]
    [InlineData("EN")]
    public async Task A_bar_without_a_known_language_changes_nothing(string? language)
    {
        var (client, _) = await SignInAsync("lang-none", "fi");
        dashboard.Language = language;

        Assert.DoesNotContain("\"language\"", await client.GetStringAsync(Bar, Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await FollowAsync(client)).StatusCode);
        Assert.Equal("fi", await PageLanguageAsync(client));

        // Signed out there is no bar to follow.
        using var empty = new FormUrlEncodedContent([]);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.App.Client().PostAsync(Follow, empty, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_choice_in_the_app_is_told_to_the_dashboard_and_drops_the_kept_bar()
    {
        var user = Session((await SignInAsync("lang-switch", "fi")).Callback);
        var token = fixture.Provider.AccessTokens.Last();
        var bar = fixture.App.Services.GetRequiredService<SuiteBarClient>();
        dashboard.Language = "fi";
        await bar.GetAsync(user, "fi", Ct);
        dashboard.Requests.Clear();

        await bar.ChooseLanguageAsync(user, "en", Ct);

        var put = Assert.Single(dashboard.Requests);
        Assert.Equal((HttpMethod.Put, FakeDashboard.InternalUrl + "/api/suite-bar/language", "Bearer " + token, "{\"language\":\"en\"}"),
            (put.Method, put.Url.AbsoluteUri, put.Authorization, put.Body));
        Assert.Equal("application/json", put.ContentType);
        // The bar is asked again at once, and it has the new language.
        Assert.Equal("en", (await bar.GetAsync(user, "en", Ct))!.Language);
        Assert.Equal(2, dashboard.Requests.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_the_dashboard_misses_the_choice_its_older_language_is_not_followed(bool down)
    {
        var user = Session((await SignInAsync("lang-missed", "fi")).Callback);
        var bar = fixture.App.Services.GetRequiredService<SuiteBarClient>();
        dashboard.Language = "fi";
        if (down)
        {
            dashboard.Down();
        }
        else
        {
            dashboard.Answer(HttpStatusCode.InternalServerError);
        }

        await bar.ChooseLanguageAsync(user, "en", Ct);
        Assert.Null((await bar.GetAsync(user, "en", Ct))!.Language);

        // The next choice gets through, and the app follows the suite again.
        await bar.ChooseLanguageAsync(user, "en", Ct);
        Assert.Equal("en", (await bar.GetAsync(user, "en", Ct))!.Language);
    }

    [Fact]
    public async Task An_answer_that_was_on_its_way_during_the_switch_does_not_turn_the_language_back()
    {
        var user = Session((await SignInAsync("lang-race", "fi")).Callback);
        var bar = fixture.App.Services.GetRequiredService<SuiteBarClient>();
        var asked = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        dashboard.Answers.Enqueue(async ct =>
        {
            asked.SetResult();
            await release.Task.WaitAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"contract": 1, "unread": 0, "unreadText": "0 unread", "language": "fi"}""", Encoding.UTF8, "application/json"),
            };
        });

        var early = bar.GetAsync(user, "fi", Ct);
        await asked.Task.WaitAsync(Ct);
        await bar.ChooseLanguageAsync(user, "en", Ct);
        release.SetResult();

        Assert.Null((await early)!.Language);
        Assert.Equal("en", (await bar.GetAsync(user, "fi", Ct))!.Language);
        Assert.Equal(3, dashboard.Requests.Count);
    }
}

/// <summary>Without the suite the app's language is its own, and nothing is sent anywhere.</summary>
public sealed class LanguageWithoutTheSuiteTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("without the suite address")]
    [InlineData("without single sign-on")]
    [InlineData("isolated")]
    public async Task The_switch_works_and_sends_nothing(string mode)
    {
        using var provider = new FakeOidcProvider();
        using var dashboard = new FakeDashboard { Language = "fi" };
        var settings = FakeOidcProvider.Settings(localLogin: true);
        switch (mode)
        {
            case "without the suite address":
                settings.Remove("SUITE_URL");
                break;
            case "without single sign-on":
                settings = new() { ["SUITE_URL"] = settings["SUITE_URL"] };
                break;
            default:
                settings["ISOLATED_MODE"] = "true";
                break;
        }

        await using var app = new AppFactory { Provider = settings.ContainsKey("OIDC_ISSUER") ? provider : null, Settings = settings, SuiteApps = dashboard };
        HttpClient client;
        if (mode == "without the suite address")
        {
            (client, _) = await SingleSignOnTests.SignInAsync(app, provider, FakeOidcProvider.Person("lang-alone", "lang-alone@example.com", "user"));
        }
        else
        {
            client = app.Client();
            Assert.Equal(HttpStatusCode.Redirect, (await IntegrationTests.PostLoginAsync(client, DemoData.AdminEmail, DemoData.AdminPassword)).StatusCode);
        }

        var bar = app.Services.GetRequiredService<SuiteBarClient>();
        Assert.False(bar.Enabled);
        await bar.ChooseLanguageAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(SuiteTokenStore.SessionClaim, "x")], "test")), "en", Ct);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(new Uri("/culture/en?returnUrl=%2Fquotes", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SuiteLanguageTests.FollowAsync(client)).StatusCode);
        Assert.Equal("en", await SuiteLanguageTests.PageLanguageAsync(client));
        Assert.Empty(dashboard.Requests);
    }
}
