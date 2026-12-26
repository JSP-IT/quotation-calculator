using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Endpoints;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

public sealed class SsoIdentityTests
{
    [Theory]
    [InlineData(new string[0], null)]
    [InlineData(new[] { "unknown", "manage-account" }, null)]
    [InlineData(new[] { "user" }, UserRole.User)]
    [InlineData(new[] { "user", "admin" }, UserRole.Admin)]
    [InlineData(new[] { "Admin", "user" }, UserRole.Admin)]
    [InlineData(new[] { " USER ", "viewer" }, UserRole.User)]
    public void The_most_privileged_known_role_wins(string[] roles, UserRole? expected) => Assert.Equal(expected, SsoIdentity.RoleFor(roles));

    [Fact]
    public void Claims_are_read_from_a_token_without_claim_mapping()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "sub-1"),
            new Claim("email", "a@example.com"),
            new Claim("email_verified", "true"),
            new Claim("preferred_username", "alice"),
            new Claim("resource_access", """{"quotation-calculator":{"roles":["admin"]},"other-app":{"roles":["user"]}}""", "JSON"),
        ], "test"));
        var identity = SsoIdentity.FromClaims(principal, "quotation-calculator")!;
        Assert.Equal(("sub-1", "a@example.com", true, "alice"), (identity.Subject, identity.Email, identity.EmailVerified, identity.Name));
        Assert.Equal(UserRole.Admin, identity.Role);

        // The roles of another client do not count, and a malformed claim gives no roles.
        Assert.Null(SsoIdentity.FromClaims(principal, "another-client")!.Role);
        var malformed = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "x"), new Claim("resource_access", "{not json")], "test"));
        Assert.Empty(SsoIdentity.FromClaims(malformed, "quotation-calculator")!.Roles);
        Assert.False(SsoIdentity.FromClaims(malformed, "quotation-calculator")!.EmailVerified);

        // Without a subject there is no identity.
        Assert.Null(SsoIdentity.FromClaims(new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "a@example.com")], "test")), "quotation-calculator"));
    }
}

public sealed class SuiteSettingsTests
{
    private static SuiteSettings Load(Dictionary<string, string?> values) =>
        SuiteSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    [Fact]
    public void Without_settings_single_sign_on_is_off_and_passwords_work()
    {
        var s = Load([]);
        Assert.False(s.Enabled);
        Assert.True(s.LocalLogin);
        Assert.Equal("quotation-calculator", s.ClientId);
        Assert.Equal(string.Empty, s.IssuerOrigin);
    }

    [Fact]
    public void Single_sign_on_settings_are_read_and_trimmed()
    {
        var secretFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secretFile, "from-file\n");
            var s = Load(new()
            {
                ["OIDC_ISSUER"] = "https://auth.example.com/realms/suite/",
                ["OIDC_CLIENT_SECRET_FILE"] = secretFile,
                ["AUTH_LOCAL_LOGIN"] = "false",
                ["PUBLIC_URL"] = "https://quotes.example.com/",
                ["SUITE_URL"] = "https://example.com/",
            });
            Assert.True(s.Enabled);
            Assert.False(s.LocalLogin);
            Assert.Equal(("https://auth.example.com/realms/suite", "from-file"), (s.Issuer, s.ClientSecret));
            Assert.Equal(("https://quotes.example.com/auth/oidc/callback", "https://quotes.example.com/"), (s.RedirectUri, s.PostLogoutRedirectUri));
            Assert.Equal(("https://example.com", "https://auth.example.com"), (s.SuiteUrl, s.IssuerOrigin));
        }
        finally
        {
            File.Delete(secretFile);
        }
    }

    [Theory]
    [InlineData(null, "false", null, null, "AUTH_LOCAL_LOGIN=false needs single sign-on")]
    [InlineData("https://auth.example.com/realms/suite", null, null, "secret", "PUBLIC_URL is required")]
    [InlineData("https://auth.example.com/realms/suite", null, "https://quotes.example.com", null, "OIDC_CLIENT_SECRET")]
    [InlineData("auth.example.com", null, "https://quotes.example.com", "secret", "OIDC_ISSUER must start with")]
    [InlineData(null, "maybe", null, null, "AUTH_LOCAL_LOGIN must be true or false")]
    public void Inconsistent_settings_stop_the_start(string? issuer, string? localLogin, string? publicUrl, string? secret, string message)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Load(new()
        {
            ["OIDC_ISSUER"] = issuer,
            ["AUTH_LOCAL_LOGIN"] = localLogin,
            ["PUBLIC_URL"] = publicUrl,
            ["OIDC_CLIENT_SECRET"] = secret,
        }));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("fi", "fi")]
    [InlineData("en-GB,en;q=0.8", "en")]
    [InlineData("sv-SE, en;q=0.5", "en")]
    [InlineData("fi;q=0.1, en;q=0.9", "en")]
    [InlineData("de", "fi")]
    [InlineData("", "fi")]
    public void Summary_language_follows_accept_language(string header, string expected) =>
        Assert.Equal(expected, SuiteSummary.Language(header, "fi"));
}

public sealed class SsoLinkingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task People_are_linked_by_subject_then_verified_email_or_created()
    {
        await using var s = new TestServices();
        var anna = (await s.Users.CreateAsync(new UserInput("Anna@Example.com", "Anna", UserRole.User, "a long enough password"), Ct)).Value!;
        await s.Users.CreateAsync(new UserInput("taken@example.com", "Taken", UserRole.User, "a long enough password"), Ct);

        // The email of an existing user is linked only when the provider has verified it.
        var unverified = await s.Users.LinkSingleSignOnAsync("s1", "anna@example.com", emailVerified: false, "Anna A", UserRole.Admin, signIn: true, Ct);
        Assert.Equal(SsoLinkOutcome.EmailUnverified, unverified.Outcome);
        Assert.Null((await s.Users.FindAsync(anna.Id, Ct))!.OidcSubject);

        var linked = await s.Users.LinkSingleSignOnAsync("s1", "anna@example.com", emailVerified: true, "Anna A", UserRole.Admin, signIn: true, Ct);
        Assert.Equal(SsoLinkOutcome.Success, linked.Outcome);
        Assert.Equal((anna.Id, "s1", UserRole.Admin, "Anna A", true), (linked.User!.Id, linked.User.OidcSubject, linked.User.Role, linked.User.DisplayName, linked.User.HasPassword));
        Assert.NotEqual(anna.SecurityStamp, linked.User.SecurityStamp);

        // Another subject with the same email address is refused.
        Assert.Equal(SsoLinkOutcome.EmailLinkedToOther,
            (await s.Users.LinkSingleSignOnAsync("s2", "anna@example.com", emailVerified: true, null, UserRole.User, signIn: true, Ct)).Outcome);

        // By subject a changed address is taken over, unless another user has it.
        var moved = await s.Users.LinkSingleSignOnAsync("s1", "anna.new@example.com", emailVerified: false, "Anna A", UserRole.Admin, signIn: true, Ct);
        Assert.Equal("anna.new@example.com", moved.User!.Email);
        var taken = await s.Users.LinkSingleSignOnAsync("s1", "taken@example.com", emailVerified: true, "Anna A", UserRole.Admin, signIn: true, Ct);
        Assert.Equal("anna.new@example.com", taken.User!.Email);

        // A new person gets a user without a password, who cannot sign in with one.
        var created = await s.Users.LinkSingleSignOnAsync("s3", "new@example.com", emailVerified: false, " ", UserRole.User, signIn: true, Ct);
        Assert.Equal(("new@example.com", "new@example.com", false, true), (created.User!.Email, created.User.DisplayName, created.User.HasPassword, created.User.IsActive));
        Assert.Equal(SignInOutcome.InvalidCredentials, (await s.Users.SignInAsync("new@example.com", string.Empty, Ct)).Outcome);
        Assert.False((await s.Users.ChangePasswordAsync(created.User.Id, string.Empty, "a long enough password", "a long enough password", Ct)).Succeeded);
    }

    [Fact]
    public async Task A_new_persons_first_requests_at_the_same_time_add_one_user()
    {
        // The dashboard asks for several things at once.
        await using var s = new TestServices();
        for (var i = 0; i < 5; i++)
        {
            var (subject, email) = ($"same{i}", $"same{i}@example.com");
            var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
                s.Users.LinkSingleSignOnAsync(subject, email, emailVerified: true, "Same", UserRole.User, signIn: false, Ct), Ct)));
            Assert.All(results, r => Assert.Equal(SsoLinkOutcome.Success, r.Outcome));
            Assert.Single(results.Select(r => r.User!.Id).Distinct());
        }
    }

    [Fact]
    public async Task The_provider_may_demote_the_last_administrator_but_not_reactivate_a_user()
    {
        await using var s = new TestServices();
        var admin = await s.Users.LinkSingleSignOnAsync("admin", "admin@example.com", emailVerified: true, "Admin", UserRole.Admin, signIn: true, Ct);
        Assert.False((await s.Users.SetRoleAsync(admin.User!.Id, UserRole.User, Ct)).Succeeded);

        var demoted = await s.Users.LinkSingleSignOnAsync("admin", "admin@example.com", emailVerified: true, "Admin", UserRole.User, signIn: true, Ct);
        Assert.Equal(UserRole.User, demoted.User!.Role);

        var other = await s.Users.LinkSingleSignOnAsync("other", "other@example.com", emailVerified: true, "Other", UserRole.User, signIn: true, Ct);
        Assert.True((await s.Users.SetActiveAsync(other.User!.Id, false, Ct)).Succeeded);
        Assert.Equal(SsoLinkOutcome.Inactive,
            (await s.Users.LinkSingleSignOnAsync("other", "other@example.com", emailVerified: true, "Other", UserRole.Admin, signIn: true, Ct)).Outcome);
        Assert.Equal(UserRole.User, (await s.Users.FindAsync(other.User.Id, Ct))!.Role);
    }

    [Fact]
    public void Summary_items_count_the_quotations_with_tones_and_links()
    {
        var today = new DateOnly(2026, 12, 6);
        QuoteSummary Quote(QuoteStatus status, DateOnly issued, DateOnly validUntil) =>
            new(1, "Q-1", "T", null, status, issued, validUntil, "EUR", 2, 100m, 125.5m, 20m, 20m);
        var quotes = new[]
        {
            Quote(QuoteStatus.Draft, today, today.AddDays(30)),
            Quote(QuoteStatus.Sent, today.AddDays(-25), today.AddDays(5)),
            Quote(QuoteStatus.Sent, today.AddDays(-2), today.AddDays(28)),
            Quote(QuoteStatus.Sent, today.AddDays(-40), today.AddDays(-10)),
            Quote(QuoteStatus.Accepted, today.AddDays(-3), today.AddDays(27)),
            Quote(QuoteStatus.Accepted, today.AddDays(-40), today.AddDays(-10)),
        };

        var items = SuiteSummary.Items(quotes, today, "en", "https://quotes.example.com");
        Assert.Equal(["drafts", "awaiting_answer", "expiring_soon", "accepted_this_month"], items.Select(i => i.Id));
        Assert.Equal([1, 2, 1, 1], items.Select(i => i.Value));
        Assert.Equal(["neutral", "neutral", "warning", "good"], items.Select(i => i.Tone));
        Assert.Equal("https://quotes.example.com/quotes?status=ExpiringSoon", items[2].Url);
        Assert.Equal("Expiring within 7 days", items[2].Label);

        var none = SuiteSummary.Items([], today, "fi", "https://quotes.example.com");
        Assert.All(none, i => Assert.Equal("neutral", i.Tone));
        Assert.Equal("Tarjousluonnokset", none[0].Label);
    }
}

/// <summary>An app with single sign-on only (AUTH_LOCAL_LOGIN=false), the fake provider and the demo data.</summary>
public sealed class SsoOnlyFixture : IAsyncDisposable
{
    public FakeOidcProvider Provider { get; } = new();

    public AppFactory App { get; }

    public SsoOnlyFixture() => App = new AppFactory { Provider = Provider, Settings = FakeOidcProvider.Settings(localLogin: false) };

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Provider.Dispose();
    }
}

public sealed class SingleSignOnTests(SsoOnlyFixture fixture) : IClassFixture<SsoOnlyFixture>
{
    private readonly AppFactory app = fixture.App;
    private readonly FakeOidcProvider provider = fixture.Provider;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Starts single sign-on like a browser and returns the parameters of the authorization request.</summary>
    internal static async Task<(HttpClient Client, Dictionary<string, string> Query)> StartAsync(AppFactory app, string next = "/quotes", string? lang = null)
    {
        var client = app.Client();
        var start = await client.GetAsync(new Uri("/auth/oidc/login?next=" + Uri.EscapeDataString(next) + (lang is null ? "" : "&lang=" + Uri.EscapeDataString(lang)), UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var location = start.Headers.Location!;
        Assert.StartsWith(FakeOidcProvider.AuthorizationEndpoint + "?", location.AbsoluteUri, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query).ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
        return (client, query);
    }

    /// <summary>Runs the browser side of single sign-on with an ID token made from the claims.</summary>
    internal static async Task<(HttpClient Client, HttpResponseMessage Callback)> SignInAsync(AppFactory app, FakeOidcProvider provider,
        Dictionary<string, object?> claims, string next = "/quotes", string? lang = null)
    {
        var (client, query) = await StartAsync(app, next, lang: lang);
        claims.TryAdd("nonce", query["nonce"]);
        var code = provider.IssueCode(provider.Sign(claims), query["code_challenge"]);
        var callback = await client.GetAsync(new Uri($"/auth/oidc/callback?code={code}&state={Uri.EscapeDataString(query["state"])}", UriKind.Relative), Ct);
        return (client, callback);
    }

    /// <summary>The text of a page, with character references decoded.</summary>
    internal static async Task<string> TextAsync(HttpResponseMessage response) => WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));

    private static bool SetsSessionCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("qc_auth", StringComparison.Ordinal) && !c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    private async Task<HttpResponseMessage> SummaryAsync(string? token, string? language = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/suite/summary", UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (language is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Language", language);
        }

        return await app.Client().SendAsync(request, Ct);
    }

    [Fact]
    public async Task The_authorization_request_uses_pkce_state_nonce_and_the_public_redirect_uri()
    {
        var start = await app.Client().GetAsync(new Uri("/auth/oidc/login?next=%2Fquotes", UriKind.Relative), Ct);
        var cookies = start.Headers.GetValues("Set-Cookie").ToList();
        foreach (var prefix in new[] { "qc_oidc_state.", "qc_oidc_nonce." })
        {
            var cookie = Assert.Single(cookies, c => c.StartsWith(prefix, StringComparison.Ordinal));
            Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(cookies, c => c.StartsWith("qc_oidc_state.", StringComparison.Ordinal) && c.Contains("expires=", StringComparison.OrdinalIgnoreCase));

        var (_, query) = await StartAsync(app);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal(FakeOidcProvider.ClientId, query["client_id"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        // Not form_post: the provider's cross-site POST would not carry the SameSite=Lax state and nonce cookies.
        Assert.True(!query.TryGetValue("response_mode", out var mode) || mode == "query", $"response_mode={mode}");
        Assert.Equal("openid profile email", query["scope"]);
        Assert.Equal(FakeOidcProvider.PublicUrl + "/auth/oidc/callback", query["redirect_uri"]);
        Assert.False(string.IsNullOrEmpty(query["code_challenge"]));
        Assert.False(string.IsNullOrEmpty(query["state"]));
        Assert.False(string.IsNullOrEmpty(query["nonce"]));
    }

    [Fact]
    public async Task A_new_person_gets_a_user_with_the_role_from_the_token()
    {
        var (client, callback) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-new", "new.person@example.com", "user", "unknown"), "/customers");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("/customers", Html.Location(callback));
        // The session cookie must reach the first page after the provider's cross-site redirect.
        Assert.Contains(callback.Headers.GetValues("Set-Cookie"), c => c.StartsWith("qc_auth", StringComparison.Ordinal) && c.Contains("samesite=lax", StringComparison.OrdinalIgnoreCase));

        var page = await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Test sub-new", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        // A user, not an administrator.
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(new Uri("/settings", UriKind.Relative), Ct)).StatusCode);

        using var scope = app.Services.CreateScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserService>().ListAsync(Ct)).Single(u => u.Email == "new.person@example.com");
        Assert.Equal(("sub-new", UserRole.User, false), (user.OidcSubject, user.Role, user.HasPassword));
        Assert.NotNull(user.LastSignInAt);
    }

    [Fact]
    public async Task An_existing_user_is_linked_by_verified_email_and_takes_the_role_and_name_from_the_token()
    {
        var claims = FakeOidcProvider.Person("sub-demo-user", DemoData.UserEmail, "ADMIN", "user");
        claims["name"] = "Ville From Keycloak";
        var (client, callback) = await SignInAsync(app, provider, claims);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/settings", UriKind.Relative), Ct)).StatusCode);

        using var scope = app.Services.CreateScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserService>().ListAsync(Ct)).Single(u => u.Email == DemoData.UserEmail);
        Assert.Equal(("sub-demo-user", UserRole.Admin, "Ville From Keycloak", true), (user.OidcSubject, user.Role, user.DisplayName, user.HasPassword));

        // The next sign-in with a lower role replaces the role.
        var (_, again) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-demo-user", DemoData.UserEmail, "user"));
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        user = (await scope.ServiceProvider.GetRequiredService<UserService>().ListAsync(Ct)).Single(u => u.Email == DemoData.UserEmail);
        Assert.Equal(UserRole.User, user.Role);
        // The earlier session had the administrator role and has ended.
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task People_without_access_are_refused_with_a_translated_page_and_no_session()
    {
        var (_, noRole) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-norole", "norole@example.com"));
        Assert.Equal(HttpStatusCode.Forbidden, noRole.StatusCode);
        Assert.Contains("Sinulla ei ole pääsyä tähän sovellukseen", await TextAsync(noRole), StringComparison.Ordinal);
        Assert.False(SetsSessionCookie(noRole));

        var otherClient = FakeOidcProvider.Person("sub-other", "other.client@example.com");
        otherClient["resource_access"] = new Dictionary<string, object> { ["another-app"] = new Dictionary<string, object> { ["roles"] = new[] { "admin" } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await SignInAsync(app, provider, otherClient)).Callback.StatusCode);

        var unverified = FakeOidcProvider.Person("sub-unverified", DemoData.AdminEmail, "admin");
        unverified["email_verified"] = false;
        var (_, conflict) = await SignInAsync(app, provider, unverified);
        Assert.Equal(HttpStatusCode.Forbidden, conflict.StatusCode);
        Assert.Contains("eikä sitä voitu yhdistää", await TextAsync(conflict), StringComparison.Ordinal);
        Assert.False(SetsSessionCookie(conflict));

        var noEmail = FakeOidcProvider.Person("sub-noemail", string.Empty, "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await SignInAsync(app, provider, noEmail)).Callback.StatusCode);
        using var scope = app.Services.CreateScope();
        Assert.DoesNotContain(await scope.ServiceProvider.GetRequiredService<UserService>().ListAsync(Ct), u => u.OidcSubject is "sub-unverified" or "sub-norole");
    }

    [Fact]
    public async Task A_deactivated_user_stays_out()
    {
        var (_, first) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-leaver", "leaver@example.com", "user"));
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        var user = (await users.ListAsync(Ct)).Single(u => u.OidcSubject == "sub-leaver");
        Assert.True((await users.SetActiveAsync(user.Id, false, Ct)).Succeeded);

        var (_, again) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-leaver", "leaver@example.com", "admin"));
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.Contains("poistettu käytöstä", await TextAsync(again), StringComparison.Ordinal);
        Assert.False(SetsSessionCookie(again));
        Assert.Equal(HttpStatusCode.Forbidden, (await SummaryAsync(provider.Sign(FakeOidcProvider.Person("sub-leaver", "leaver@example.com", "user")))).StatusCode);
    }

    public static TheoryData<string> BadIdTokens => ["wrong issuer", "wrong audience", "expired", "unknown key", "bad signature", "wrong nonce"];

    [Theory]
    [MemberData(nameof(BadIdTokens))]
    public async Task Invalid_id_tokens_are_refused(string problem)
    {
        var (client, query) = await StartAsync(app);
        var claims = FakeOidcProvider.Person("sub-bad", "bad@example.com", "admin");
        claims["nonce"] = query["nonce"];
        string token;
        switch (problem)
        {
            case "wrong issuer":
                claims["iss"] = "http://elsewhere.example.test/realms/suite";
                token = provider.Sign(claims);
                break;
            case "wrong audience":
                claims["aud"] = "another-app";
                token = provider.Sign(claims);
                break;
            case "expired":
                claims["exp"] = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds();
                claims["iat"] = DateTimeOffset.UtcNow.AddMinutes(-20).ToUnixTimeSeconds();
                token = provider.Sign(claims);
                break;
            case "unknown key":
                token = provider.SignWithUnknownKey(claims);
                break;
            case "bad signature":
                token = provider.SignWithBadSignature(claims);
                break;
            default:
                claims["nonce"] = "not-the-nonce";
                token = provider.Sign(claims);
                break;
        }

        var code = provider.IssueCode(token, query["code_challenge"]);
        var callback = await client.GetAsync(new Uri($"/auth/oidc/callback?code={code}&state={Uri.EscapeDataString(query["state"])}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, callback.StatusCode);
        Assert.Contains("Kertakirjautuminen ei onnistunut", await TextAsync(callback), StringComparison.Ordinal);
        Assert.False(SetsSessionCookie(callback));
        // Nothing is linked or created before every check has passed.
        using var scope = app.Services.CreateScope();
        Assert.DoesNotContain(await scope.ServiceProvider.GetRequiredService<UserService>().ListAsync(Ct), u => u.OidcSubject == "sub-bad");
    }

    [Fact]
    public async Task A_wrong_state_or_a_reused_code_fails()
    {
        var (client, query) = await StartAsync(app);
        var code = provider.IssueCode(provider.Sign(FakeOidcProvider.Person("sub-state", "state@example.com", "user")), query["code_challenge"]);
        var wrongState = await client.GetAsync(new Uri($"/auth/oidc/callback?code={code}&state=forged", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, wrongState.StatusCode);

        // A callback from another browser (without the state cookie) fails too.
        var claims = FakeOidcProvider.Person("sub-state", "state@example.com", "user");
        claims["nonce"] = query["nonce"];
        code = provider.IssueCode(provider.Sign(claims), query["code_challenge"]);
        var elsewhere = await app.Client().GetAsync(new Uri($"/auth/oidc/callback?code={code}&state={Uri.EscapeDataString(query["state"])}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);

        var (_, ok) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-state", "state@example.com", "user"));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
    }

    [Fact]
    public async Task Without_local_login_there_are_no_passwords_setup_or_user_creation()
    {
        var client = app.Client();
        // The first visit goes on to single sign-on by itself; within a minute the page is shown.
        Assert.StartsWith(SingleSignOn.LoginPath, Html.Location(await client.GetAsync(new Uri("/login", UriKind.Relative), Ct)), StringComparison.Ordinal);
        var login = await client.GetStringAsync(new Uri("/login", UriKind.Relative), Ct);
        Assert.DoesNotContain("type=\"password\"", login, StringComparison.Ordinal);
        Assert.Contains("Kirjaudu: Business Suite", login, StringComparison.Ordinal);
        Assert.Contains("href=\"auth/oidc/login?next=%2F\"", login, StringComparison.Ordinal);

        var post = await client.PostAsync(new Uri("/login", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["Input.Email"] = DemoData.AdminEmail,
            ["Input.Password"] = DemoData.AdminPassword,
        }), Ct);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.False(SetsSessionCookie(post));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/setup", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(new Uri("/setup", UriKind.Relative), new FormUrlEncodedContent([]), Ct)).StatusCode);

        var (admin, _) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-admin", "sso.admin@example.com", "admin"));
        var account = WebUtility.HtmlDecode(await admin.GetStringAsync(new Uri("/account", UriKind.Relative), Ct));
        Assert.DoesNotContain("current-password", account, StringComparison.Ordinal);
        Assert.Contains("Kirjaudut kertakirjautumisella", account, StringComparison.Ordinal);

        var users = WebUtility.HtmlDecode(await admin.GetStringAsync(new Uri("/users", UriKind.Relative), Ct));
        Assert.DoesNotContain("new-user-heading", users, StringComparison.Ordinal);
        Assert.DoesNotContain("Vaihda salasana", users, StringComparison.Ordinal);
        Assert.Contains("Käyttäjät lisätään ja poistetaan kertakirjautumispalvelussa.", users, StringComparison.Ordinal);
        Assert.Contains("Kertakirjautuminen määrää roolin", users, StringComparison.Ordinal);

        // The header links back to the suite, before the app's name and only once: it is not hidden in a menu.
        var header = users[users.IndexOf("<header class=\"topbar\"", StringComparison.Ordinal)..users.IndexOf("</header>", StringComparison.Ordinal)];
        const string Link = "<a class=\"suite-link\" href=\"http://suite.example.test/\" aria-label=\"Business Suite\">";
        Assert.Contains(Link, header, StringComparison.Ordinal);
        Assert.True(header.IndexOf(Link, StringComparison.Ordinal) < header.IndexOf("class=\"brand\"", StringComparison.Ordinal));
        Assert.Equal(2, users.Split("href=\"http://suite.example.test/\"").Length);
    }

    [Fact]
    public async Task The_sign_in_page_goes_straight_to_single_sign_on_once_a_minute()
    {
        var client = app.Client();
        var login = await client.GetAsync(new Uri("/login", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/auth/oidc/login?next=%2F", Html.Location(login));
        var guard = Assert.Single(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith(SingleSignOn.AutoRedirectCookie + "=", StringComparison.Ordinal));
        foreach (var part in new[] { "max-age=60", "httponly", "samesite=lax", "path=/" })
        {
            Assert.Contains(part, guard, StringComparison.OrdinalIgnoreCase);
        }

        // Within the minute the page is shown with its button, so a lost session cookie cannot cause a loop.
        var again = await client.GetAsync(new Uri("/login", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("Kirjaudu: Business Suite", await TextAsync(again), StringComparison.Ordinal);

        // A protected page leads through the sign-in page to single sign-on and, after it, back to the page.
        var browser = app.Client();
        var page = await browser.GetAsync(new Uri("/quotes?status=Draft", UriKind.Relative), Ct);
        Assert.Equal("/login?returnUrl=%2Fquotes%3Fstatus%3DDraft", Html.Location(page));
        var redirected = await browser.GetAsync(new Uri(Html.Location(page), UriKind.Relative), Ct);
        Assert.Equal("/auth/oidc/login?next=%2Fquotes%3Fstatus%3DDraft", Html.Location(redirected));
        var start = await browser.GetAsync(new Uri(Html.Location(redirected), UriKind.Relative), Ct);
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query).ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
        var claims = FakeOidcProvider.Person("sub-auto", "auto@example.com", "user");
        claims["nonce"] = query["nonce"];
        var code = provider.IssueCode(provider.Sign(claims), query["code_challenge"]);
        var callback = await browser.GetAsync(new Uri($"/auth/oidc/callback?code={code}&state={Uri.EscapeDataString(query["state"])}", UriKind.Relative), Ct);
        Assert.Equal("/quotes?status=Draft", Html.Location(callback));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(new Uri("/quotes?status=Draft", UriKind.Relative), Ct)).StatusCode);
        // A signed-in person is sent on as before.
        Assert.Equal("/quotes", Html.Location(await browser.GetAsync(new Uri("/login?returnUrl=%2Fquotes", UriKind.Relative), Ct)));

        // Only local paths are passed on.
        foreach (var unsafeUrl in new[] { "//evil.example", "https://evil.example", "/\\evil.example" })
        {
            var response = await app.Client().GetAsync(new Uri("/login?returnUrl=" + Uri.EscapeDataString(unsafeUrl), UriKind.Relative), Ct);
            Assert.Equal("/auth/oidc/login?next=%2F", Html.Location(response));
        }
    }

    [Fact]
    public async Task Pages_with_a_message_are_shown_instead_of_going_to_single_sign_on()
    {
        var changed = await app.Client().GetAsync(new Uri("/login?changed=1", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Contains("Salasanasi vaihdettiin", await TextAsync(changed), StringComparison.Ordinal);

        // A failed single sign-on shows its message with a way back, and does not start again by itself.
        var (client, query) = await StartAsync(app);
        var failed = await client.GetAsync(new Uri($"/auth/oidc/callback?code=unknown&state={Uri.EscapeDataString(query["state"])}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        var text = await TextAsync(failed);
        Assert.Contains("Kertakirjautuminen ei onnistunut", text, StringComparison.Ordinal);
        Assert.Contains("href=\"/login\"", text, StringComparison.Ordinal);
        Assert.Null(failed.Headers.Location);
    }

    [Fact]
    public async Task After_signing_out_the_sign_in_page_stays_with_a_notice()
    {
        var (client, _) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-bye", "bye@example.com", "user"));
        var page = await client.GetStringAsync(new Uri("/quotes", UriKind.Relative), Ct);
        var signedOut = await client.PostAsync(new Uri("/account/logout", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = Html.HiddenFields(page)["__RequestVerificationToken"] }), Ct);
        Assert.StartsWith(FakeOidcProvider.EndSessionEndpoint + "?", signedOut.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
        var note = Assert.Single(signedOut.Headers.GetValues("Set-Cookie"), c => c.StartsWith(AppEndpoints.SignedOutCookie + "=", StringComparison.Ordinal));
        Assert.Contains("httponly", note, StringComparison.OrdinalIgnoreCase);

        // The provider returns to the start page, which leads to the sign-in page: it stays, with the notice.
        var start = await client.GetAsync(new Uri("/", UriKind.Relative), Ct);
        var login = await client.GetAsync(new Uri(Html.Location(start), UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var text = await TextAsync(login);
        Assert.Contains("Olet kirjautunut ulos.", text, StringComparison.Ordinal);
        Assert.Contains("Kirjaudu: Business Suite", text, StringComparison.Ordinal);

        // The notice is shown once; the next visit goes to single sign-on again.
        Assert.Equal("/auth/oidc/login?next=%2F", Html.Location(await client.GetAsync(new Uri("/login", UriKind.Relative), Ct)));
    }

    [Fact]
    public async Task Signing_out_ends_the_session_at_the_provider()
    {
        var (client, _) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-out", "out@example.com", "user"));
        var page = await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct);
        var csp = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("form-action 'self' http://auth.example.test;", csp, StringComparison.Ordinal);
        var token = Html.HiddenFields(await page.Content.ReadAsStringAsync(Ct))["__RequestVerificationToken"];

        var signedOut = await client.PostAsync(new Uri("/account/logout", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }), Ct);
        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        var location = signedOut.Headers.Location!;
        Assert.StartsWith(FakeOidcProvider.EndSessionEndpoint + "?", location.AbsoluteUri, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal(FakeOidcProvider.PublicUrl + "/", query["post_logout_redirect_uri"].ToString());
        Assert.Equal(FakeOidcProvider.ClientId, query["client_id"].ToString());
        Assert.Equal(3, query["id_token_hint"].ToString().Split('.').Length);

        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task The_summary_requires_a_valid_access_token_for_this_app()
    {
        var missing = await SummaryAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal("Bearer", missing.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal("no-store", missing.Headers.CacheControl!.ToString());

        var admin = FakeOidcProvider.Person("sub-summary-admin", "summary.admin@example.com", "admin");
        var bad = new Dictionary<string, string>
        {
            ["garbage"] = "not.a.token",
            ["unknown key"] = provider.SignWithUnknownKey(admin),
            ["bad signature"] = provider.SignWithBadSignature(admin),
            ["wrong issuer"] = provider.Sign(new(admin) { ["iss"] = "http://elsewhere.example.test/realms/suite" }),
            ["wrong audience"] = provider.Sign(new(admin) { ["aud"] = "another-app" }),
            ["expired"] = provider.Sign(new(admin) { ["exp"] = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds() }),
        };
        foreach (var (problem, token) in bad)
        {
            var response = await SummaryAsync(token);
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{problem}: {response.StatusCode}");
            Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        }

        var noRole = await SummaryAsync(provider.Sign(FakeOidcProvider.Person("sub-summary-none", "summary.none@example.com", "viewer")));
        Assert.Equal(HttpStatusCode.Forbidden, noRole.StatusCode);
    }

    [Fact]
    public async Task The_summary_counts_the_quotations_with_labels_in_both_languages()
    {
        // The dashboard's token is for several clients.
        var admin = FakeOidcProvider.Person("sub-summary-admin", "summary.admin@example.com", "admin");
        admin["aud"] = new[] { "suite-portal", FakeOidcProvider.ClientId, "another-app" };
        var fi = await SummaryAsync(provider.Sign(admin), "fi");
        Assert.Equal(HttpStatusCode.OK, fi.StatusCode);
        Assert.Equal("no-store", fi.Headers.CacheControl!.ToString());
        var body = await fi.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(1, body.GetProperty("contract").GetInt32());
        Assert.Equal("quotation-calculator", body.GetProperty("app").GetString());
        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["drafts", "awaiting_answer", "expiring_soon", "accepted_this_month"], items.Select(i => i.GetProperty("id").GetString()));
        Assert.Equal("Tarjousluonnokset", items[0].GetProperty("label").GetString());
        Assert.All(items, i => Assert.StartsWith(FakeOidcProvider.PublicUrl + "/quotes?status=", i.GetProperty("url").GetString(), StringComparison.Ordinal));
        Assert.All(items, i => Assert.True(i.GetProperty("value").GetInt32() > 0 || i.GetProperty("tone").GetString() == "neutral"));
        // The demo data: one draft and one sent quotation that is still valid.
        Assert.Equal(1, items[0].GetProperty("value").GetInt32());
        Assert.Equal(1, items[1].GetProperty("value").GetInt32());

        var en = await (await SummaryAsync(provider.Sign(admin), "en-GB,en;q=0.8")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Draft quotations", en.GetProperty("items")[0].GetProperty("label").GetString());

        // Every user sees every quotation, so a user's numbers are the same; the summary may create the user.
        var user = await SummaryAsync(provider.Sign(FakeOidcProvider.Person("sub-summary-user", "summary.user@example.com", "user")), "fi");
        Assert.Equal(HttpStatusCode.OK, user.StatusCode);
        var userItems = (await user.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("value").GetInt32());
        Assert.Equal(items.Select(i => i.GetProperty("value").GetInt32()), userItems);
        using var scope = app.Services.CreateScope();
        var created = (await scope.ServiceProvider.GetRequiredService<UserService>().ListAsync(Ct)).Single(u => u.OidcSubject == "sub-summary-user");
        Assert.Null(created.LastSignInAt);

        // The links lead to the list of the counted quotations.
        var (client, _) = await SignInAsync(app, provider, FakeOidcProvider.Person("sub-summary-user", "summary.user@example.com", "user"));
        var list = await client.GetStringAsync(new Uri("/quotes?status=AwaitingAnswer", UriKind.Relative), Ct);
        Assert.Contains("Meeting room renovation", list, StringComparison.Ordinal);
        Assert.DoesNotContain("Työpisteiden akustiikkaratkaisu", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unreachable_provider_gives_a_friendly_error()
    {
        using var p = new FakeOidcProvider { Unreachable = true };
        await using var isolated = new AppFactory { Provider = p, Settings = FakeOidcProvider.Settings(localLogin: false) };
        var response = await isolated.Client().GetAsync(new Uri("/auth/oidc/login", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("Kirjautumispalveluun ei juuri nyt saada yhteyttä", await TextAsync(response), StringComparison.Ordinal);
    }
}

/// <summary>Single sign-on next to passwords (AUTH_LOCAL_LOGIN=true), and the app without single sign-on.</summary>
public sealed class SingleSignOnWithPasswordsTests(AppFactoryFixture plain) : IClassFixture<AppFactoryFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Both_ways_to_sign_in_work_when_local_login_is_on()
    {
        using var provider = new FakeOidcProvider();
        await using var app = new AppFactory { Provider = provider, Settings = FakeOidcProvider.Settings(localLogin: true) };
        var client = app.Client();
        var login = await client.GetStringAsync(new Uri("/login", UriKind.Relative), Ct);
        Assert.Contains("type=\"password\"", login, StringComparison.Ordinal);
        Assert.Contains("auth/oidc/login", login, StringComparison.Ordinal);

        var form = new Dictionary<string, string>(Html.HiddenFields(login, "login"))
        {
            ["Input.Email"] = DemoData.AdminEmail,
            ["Input.Password"] = DemoData.AdminPassword,
        };
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync(new Uri("/login", UriKind.Relative), new FormUrlEncodedContent(form), Ct)).StatusCode);
        // A password session has no tokens, so there is no suite bar.
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync(new Uri("/suite-bar", UriKind.Relative), Ct)).StatusCode);
        var users = await client.GetStringAsync(new Uri("/users", UriKind.Relative), Ct);
        Assert.Contains("new-user-heading", users, StringComparison.Ordinal);
        Assert.DoesNotContain("Kertakirjautuminen määrää roolin", users, StringComparison.Ordinal);
        var account = await client.GetStringAsync(new Uri("/account", UriKind.Relative), Ct);
        Assert.Contains("current-password", account, StringComparison.Ordinal);

        // A password session signs out locally, without the provider.
        var token = Html.HiddenFields(users)["__RequestVerificationToken"];
        var signedOut = await client.PostAsync(new Uri("/account/logout", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }), Ct);
        Assert.Equal("/login", Html.Location(signedOut));
        var afterSignOut = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/login", UriKind.Relative), Ct));
        Assert.Contains("Olet kirjautunut ulos.", afterSignOut, StringComparison.Ordinal);
        Assert.Contains("type=\"password\"", afterSignOut, StringComparison.Ordinal);

        var (sso, callback) = await SingleSignOnTests.SignInAsync(app, provider, FakeOidcProvider.Person("sub-both", "both@example.com", "user"));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sso.GetAsync(new Uri("/quotes", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task Without_an_issuer_the_app_behaves_as_before()
    {
        var client = plain.App.Client();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/auth/oidc/login", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/suite/summary", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/suite/feed?date=2026-12-07&tz=Europe/Helsinki", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/suite/agenda?from=2026-12-01&to=2026-12-31", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/suite/notifications", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/suite/notifications?since=not-a-time", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/suite/cashflow?from=2027-01-01&to=2027-12-31", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/suite/cashflow?from=bad", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/suite/demo", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(new Uri("/api/suite/demo", UriKind.Relative), null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(new Uri("/api/suite/demo", UriKind.Relative), Ct)).StatusCode);
        var callback = await client.GetAsync(new Uri("/auth/oidc/callback?code=x&state=y", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, callback.StatusCode);
        // No suite bar either.
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync(new Uri("/suite-bar", UriKind.Relative), Ct)).StatusCode);

        var login = await client.GetAsync(new Uri("/login", UriKind.Relative), Ct);
        var html = await login.Content.ReadAsStringAsync(Ct);
        Assert.Contains("type=\"password\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("auth/oidc/login", html, StringComparison.Ordinal);
        Assert.Contains("form-action 'self';", login.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

        // The single sign-on error page uses the plain stylesheet path.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/app.css", UriKind.Relative), Ct)).StatusCode);
    }
}
