using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using QuotationCalculator.Web.Auth;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

public sealed class SuiteCatalogUnitTests
{
    private static SuiteSettings Load(Dictionary<string, string?> values) =>
        SuiteSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    private static Dictionary<string, string?> Sso(string? catalog) => new(FakeOidcProvider.Settings(localLogin: true).Select(kv => KeyValuePair.Create(kv.Key, (string?)kv.Value)))
    {
        ["SUITE_CATALOG_URL"] = catalog,
    };

    [Fact]
    public void The_catalog_url_is_read_trimmed_and_needs_single_sign_on()
    {
        var s = Load(Sso(" http://pricelists:8080/ "));
        Assert.Equal("http://pricelists:8080", s.CatalogUrl);
        Assert.True(s.CatalogEnabled);

        Assert.False(Load(Sso(null)).CatalogEnabled);
        Assert.False(Load(Sso(" , ")).CatalogEnabled);
        // Without single sign-on the feature is off, and the app starts as before.
        var alone = Load(new() { ["SUITE_CATALOG_URL"] = "http://pricelists:8080" });
        Assert.False(alone.CatalogEnabled);
    }

    [Theory]
    [InlineData("ftp://pricelists", "SUITE_CATALOG_URL must start with")]
    [InlineData("pricelists:8080", "SUITE_CATALOG_URL must start with")]
    [InlineData("http://a.test,http://b.test", "SUITE_CATALOG_URL takes the address of one")]
    public void A_bad_catalog_url_stops_the_start(string url, string message)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Load(Sso(url)));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    private static IReadOnlyList<CatalogItem>? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return PriceListCatalog.Parse(document.RootElement);
    }

    private static string Item(string overrides)
    {
        var item = new Dictionary<string, object?>
        {
            ["id"] = "list-7:row-42",
            ["list"] = new { id = "list-7", name = "Cleaning services 2027" },
            ["name"] = "Office cleaning",
            ["description"] = "Weekly,\n up to 200 m²",
            ["unit"] = "h",
            ["price"] = "42.50",
            ["currency"] = "EUR",
            ["vatRate"] = "25.5",
            ["vatIncluded"] = false,
            ["url"] = "https://pricelists.example.test/#/lists/list-7",
        };
        foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(overrides)!)
        {
            item[key] = value;
        }

        return JsonSerializer.Serialize(item);
    }

    [Fact]
    public void A_catalog_answer_is_read_with_decimal_prices()
    {
        var items = Parse($$"""{"contract":1,"app":"price-list-builder","items":[{{Item("{}")}}, {{Item("""{"id":"b","vatRate":null,"unit":"","price":"0.1234","url":null}""")}}]}""")!;
        Assert.Equal(2, items.Count);
        var first = items[0];
        Assert.Equal(("list-7:row-42", "list-7", "Cleaning services 2027", "Office cleaning"), (first.Id, first.ListId, first.ListName, first.Name));
        // Text is one plain line.
        Assert.Equal("Weekly, up to 200 m²", first.Description);
        Assert.Equal((42.50m, "EUR", 25.5m, false), (first.Price, first.Currency, first.VatRate, first.VatIncluded));
        Assert.Equal("https://pricelists.example.test/#/lists/list-7", first.Url);
        Assert.Equal((0.1234m, (decimal?)null, "", (string?)null), (items[1].Price, items[1].VatRate, items[1].Unit, items[1].Url));
    }

    [Theory]
    [InlineData("""{"id":"bad id"}""")]
    [InlineData("""{"id":""}""")]
    [InlineData("""{"price":42.5}""")]
    [InlineData("""{"price":"42,50"}""")]
    [InlineData("""{"price":"4.12345"}""")]
    [InlineData("""{"price":"1e3"}""")]
    [InlineData("""{"currency":"eur"}""")]
    [InlineData("""{"currency":"EURO"}""")]
    [InlineData("""{"vatRate":"101"}""")]
    [InlineData("""{"vatRate":25.5}""")]
    [InlineData("""{"vatIncluded":"false"}""")]
    [InlineData("""{"name":"   "}""")]
    [InlineData("""{"name":null}""")]
    [InlineData("""{"list":"list-7"}""")]
    [InlineData("""{"description":null}""")]
    public void Items_that_do_not_fit_the_contract_are_left_out(string overrides) =>
        Assert.Empty(Parse($$"""{"contract":1,"app":"price-list-builder","items":[{{Item(overrides)}}]}""")!);

    [Theory]
    [InlineData("""{"url":"javascript:alert(1)"}""")]
    [InlineData("""{"url":"/lists/7"}""")]
    [InlineData("""{"url":"data:text/html,x"}""")]
    public void Only_http_links_are_kept(string overrides) =>
        Assert.Null(Assert.Single(Parse($$"""{"contract":1,"items":[{{Item(overrides)}}]}""")!).Url);

    [Fact]
    public void The_lengths_of_price_list_builder_are_accepted()
    {
        var overrides = JsonSerializer.Serialize(new { name = new string('n', 200), description = new string('d', 2000), unit = new string('u', 30) });
        Assert.Single(Parse($$"""{"contract":1,"items":[{{Item(overrides)}}]}""")!);
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{"contract":2,"items":[]}""")]
    [InlineData("""{"contract":"1","items":[]}""")]
    [InlineData("""{"contract":1,"items":{}}""")]
    [InlineData("""{"contract":1}""")]
    public void An_answer_that_is_not_a_catalog_is_refused(string json) => Assert.Null(Parse(json));

    [Fact]
    public void At_most_fifty_items_are_read()
    {
        var items = string.Join(",", Enumerable.Range(0, 60).Select(_ => Item("{}")));
        Assert.Equal(50, Parse($$"""{"contract":1,"items":[{{items}}]}""")!.Count);
    }

    private static CatalogItem Sample(string price = "42.50", string? vatRate = "25.5", bool vatIncluded = false, string currency = "EUR",
        string name = "Office cleaning", string description = "Weekly", string unit = "h") =>
        new("list-7:row-42", "list-7", "Cleaning services 2027", name, description, unit, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture),
            currency, vatRate is null ? null : decimal.Parse(vatRate, System.Globalization.CultureInfo.InvariantCulture), vatIncluded, null);

    [Theory]
    [InlineData("42.50", "25.5", false, 2, "42.50")]
    // Gross prices are divided by 1 + VAT and rounded to the minor unit, halves away from zero.
    [InlineData("4.90", "25.5", true, 2, "3.90")]     // 3.9043…
    [InlineData("49.90", "25.5", true, 2, "39.76")]   // 39.7609…
    [InlineData("10.00", "24", true, 2, "8.06")]      // 8.0645…
    [InlineData("100.00", "25.5", true, 0, "80")]     // 79.68… in a currency without decimals
    [InlineData("12.55", "0", true, 2, "12.55")]
    [InlineData("1.0050", "0", true, 2, "1.01")]      // a half is rounded up
    [InlineData("12.3456", null, false, 2, "12.3456")] // a net price is taken as it is
    public void The_unit_price_follows_the_quotation_s_net_prices(string price, string? vatRate, bool vatIncluded, int decimals, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            CatalogLines.NetUnitPrice(Sample(price, vatRate, vatIncluded), decimals));

    [Fact]
    public void A_row_is_an_ordinary_fixed_price_row()
    {
        var quote = new Quotation { CurrencyCode = "EUR", CurrencyDecimals = 2, Language = "fi" };
        var line = CatalogLines.ToLine(Sample("4.90", "25.5", vatIncluded: true, description: "Weekly, up to 200 m²"), quote, defaultVatRate: 24m);
        Assert.Equal((LineKind.Product, "Office cleaning – Weekly, up to 200 m²", 1m, "h"), (line.Kind, line.Description, line.Quantity, line.Unit));
        Assert.Equal((0m, PricingMethod.FixedPrice, 3.90m, 0m, 25.5m), (line.UnitCost, line.Pricing, line.PricingValue, line.DiscountPercent, line.VatRatePercent));
        Assert.Empty(QuoteValidator.ValidateLine(QuoteMapper.ToLineInput(line, preview: false)));

        // Without VAT information the row takes the default rate; without a unit the default unit of the language.
        var plain = CatalogLines.ToLine(Sample(vatRate: null, unit: ""), quote, defaultVatRate: 24m);
        Assert.Equal((24m, "kpl"), (plain.VatRatePercent, plain.Unit));

        // What does not fit a row is shortened: the description is left out, the name and the unit are cut.
        var longOne = CatalogLines.ToLine(Sample(name: new string('n', 200), description: new string('d', 2000), unit: new string('u', 30)), quote, 0m);
        Assert.Equal(new string('n', 200), longOne.Description);
        Assert.Equal(20, longOne.Unit.Length);
        Assert.EndsWith("…", longOne.Unit, StringComparison.Ordinal);
    }

    [Fact]
    public void Items_that_cannot_be_added_say_why()
    {
        var quote = new Quotation { CurrencyCode = "EUR", CurrencyDecimals = 2 };
        Assert.Null(CatalogLines.Problem(Sample(), quote));
        var currency = CatalogLines.Problem(Sample(currency: "SEK"), quote)!.Value;
        Assert.Equal("catalog.otherCurrency", currency.Key);
        Assert.Equal(["SEK", "EUR"], currency.Args);
        Assert.Equal("catalog.noVatRate", CatalogLines.Problem(Sample(vatRate: null, vatIncluded: true), quote)?.Key);
        Assert.Equal("catalog.priceOutOfRange", CatalogLines.Problem(Sample(price: "-1.00"), quote)?.Key);
        Assert.Equal("catalog.priceOutOfRange", CatalogLines.Problem(Sample(price: "1000000001.00"), quote)?.Key);
    }

    [Fact]
    public void The_audience_of_an_access_token_is_read_without_trusting_it()
    {
        using var provider = new FakeOidcProvider();
        Assert.True(PriceListCatalog.HasAudience(provider.Sign(new() { ["aud"] = new[] { "quotation-calculator", "price-list-builder" } }), "price-list-builder"));
        Assert.False(PriceListCatalog.HasAudience(provider.Sign(new() { ["aud"] = "quotation-calculator" }), "price-list-builder"));
        Assert.False(PriceListCatalog.HasAudience("opaque", "price-list-builder"));
        Assert.False(PriceListCatalog.HasAudience("a.b.c", "price-list-builder"));
    }

    [Fact]
    public void A_token_response_is_read_with_its_lifetimes()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var tokens = SuiteTokenSet.FromResponse(new OpenIdConnectMessage("""{"access_token":"a","refresh_token":"r","expires_in":300,"refresh_expires_in":1800}"""), now)!;
        Assert.Equal(("a", "r", now.AddMinutes(5), (DateTimeOffset?)now.AddMinutes(30)), (tokens.AccessToken, tokens.RefreshToken, tokens.AccessTokenExpiresAt, tokens.RefreshTokenExpiresAt));
        // The tokens never show up in a log through ToString.
        Assert.DoesNotContain("a\"", tokens.ToString(), StringComparison.Ordinal);
        Assert.Equal(nameof(SuiteTokenSet), tokens.ToString());

        var offline = SuiteTokenSet.FromResponse(new OpenIdConnectMessage("""{"access_token":"a","refresh_token":"r","expires_in":60,"refresh_expires_in":0}"""), now)!;
        Assert.Null(offline.RefreshTokenExpiresAt);
        Assert.Null(SuiteTokenSet.FromResponse(new OpenIdConnectMessage("""{"error":"invalid_grant"}"""), now));
        Assert.Null(SuiteTokenSet.FromResponse(null, now));
    }
}

/// <summary>An app with single sign-on, the fake provider, a fake Price List Builder and a clock the tests move.</summary>
public sealed class CatalogFixture : IAsyncDisposable
{
    public FakeOidcProvider Provider { get; } = new();

    public FakePriceListBuilder PriceLists { get; } = new();

    public FakeClock Clock { get; } = new(DateTimeOffset.UtcNow);

    public AppFactory App { get; }

    public CatalogFixture()
    {
        var settings = FakeOidcProvider.Settings(localLogin: true);
        settings["SUITE_CATALOG_URL"] = FakePriceListBuilder.BaseUrl + "/";
        PriceLists.ValidToken = () => Provider.AccessTokens.LastOrDefault();
        App = new AppFactory { Provider = Provider, Settings = settings, SuiteApps = PriceLists, Clock = Clock };
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Provider.Dispose();
        PriceLists.Dispose();
    }
}

public sealed class SuiteCatalogTests(CatalogFixture fixture) : IClassFixture<CatalogFixture>
{
    private readonly AppFactory app = fixture.App;
    private readonly FakeOidcProvider provider = fixture.Provider;
    private readonly FakePriceListBuilder priceLists = fixture.PriceLists;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SuiteTokenStore Store => app.Services.GetRequiredService<SuiteTokenStore>();

    /// <summary>Signs in with single sign-on and returns the client and the session as the app reads it from the cookie.</summary>
    private async Task<(HttpClient Client, HttpResponseMessage Callback, AuthenticationTicket Session)> SignInAsync(string subject)
    {
        // Each test starts from a provider in its normal state.
        provider.RefuseRefresh = false;
        provider.RefreshDelay = TimeSpan.Zero;
        provider.AccessAudiences = [FakeOidcProvider.ClientId, PriceListCatalog.App];
        priceLists.Status = null;
        priceLists.Body = null;
        priceLists.Unreachable = false;

        var (client, callback) = await SingleSignOnTests.SignInAsync(app, provider, FakeOidcProvider.Person(subject, subject + "@example.com", "user"));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = string.Join("; ", callback.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = options.TicketDataFormat.Unprotect(options.CookieManager.GetRequestCookie(http, options.Cookie.Name!))!;
        return (client, callback, ticket);
    }

    private async Task<CatalogResult> SearchAsync(ClaimsPrincipal user, string? q = null)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PriceListCatalog>().SearchAsync(user, q, Ct);
    }

    [Fact]
    public async Task The_tokens_stay_on_the_server_and_the_cookie_only_names_them()
    {
        var before = Store.Count;
        var (client, callback, session) = await SignInAsync("sub-keep");
        var accessToken = provider.AccessTokens.Last();

        Assert.Equal(before + 1, Store.Count);
        var id = session.Principal.FindFirstValue(SuiteTokenStore.SessionClaim);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", id);
        // The cookie keeps the ID token for signing out, but neither the access token nor the refresh token.
        Assert.NotNull(session.Properties.GetTokenValue("id_token"));
        Assert.Null(session.Properties.GetTokenValue("access_token"));
        Assert.Null(session.Properties.GetTokenValue("refresh_token"));
        Assert.DoesNotContain(session.Properties.Items.Values, v => v is not null && (v.Contains(accessToken, StringComparison.Ordinal) || v.Contains("refresh-", StringComparison.Ordinal)));

        // Nor do the pages that the browser gets.
        var page = await client.GetAsync(new Uri("/quotes/new", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(accessToken, html, StringComparison.Ordinal);
        Assert.DoesNotContain(id!, html, StringComparison.Ordinal);
        Assert.DoesNotContain(accessToken, string.Join("\n", callback.Headers.Select(h => string.Join(",", h.Value))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_search_uses_the_person_s_token_and_refreshes_it_before_it_expires()
    {
        var (_, _, session) = await SignInAsync("sub-refresh");
        var first = provider.AccessTokens.Last();

        var found = await SearchAsync(session.Principal, "cleaning");
        Assert.Equal(CatalogState.Ok, found.State);
        Assert.Equal(["Office cleaning", "Window cleaning"], found.Items.Select(i => i.Name));
        var request = priceLists.Requests.Last();
        Assert.Equal((first, "/api/suite/catalog?q=cleaning&limit=20"), (request.Token, request.PathAndQuery));

        // 4 min 40 s later the token expires within 30 seconds: it is refreshed first and the new one is used.
        var refreshes = provider.Refreshes;
        fixture.Clock.Now += TimeSpan.FromSeconds(280);
        Assert.Equal(CatalogState.Ok, (await SearchAsync(session.Principal)).State);
        Assert.Equal(refreshes + 1, provider.Refreshes);
        var second = provider.AccessTokens.Last();
        Assert.NotEqual(first, second);
        Assert.Equal(second, priceLists.Requests.Last().Token);

        // Parallel searches share one refresh: the single-use refresh token is never sent twice.
        provider.RefreshDelay = TimeSpan.FromMilliseconds(200);
        fixture.Clock.Now += TimeSpan.FromMinutes(5);
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SearchAsync(session.Principal)));
        Assert.All(results, r => Assert.Equal(CatalogState.Ok, r.State));
        Assert.Equal(refreshes + 2, provider.Refreshes);
        Assert.All(priceLists.Requests.TakeLast(5), r => Assert.Equal(provider.AccessTokens.Last(), r.Token));
    }

    [Fact]
    public async Task A_refused_refresh_asks_to_sign_in_again_and_forgets_the_tokens()
    {
        var (_, _, session) = await SignInAsync("sub-refused");
        var count = Store.Count;
        provider.RefuseRefresh = true;
        fixture.Clock.Now += TimeSpan.FromMinutes(10);

        Assert.Equal(CatalogState.SignIn, (await SearchAsync(session.Principal)).State);
        Assert.Equal(count - 1, Store.Count);
        provider.RefuseRefresh = false;
        Assert.Equal(CatalogState.SignIn, (await SearchAsync(session.Principal)).State);
    }

    [Fact]
    public async Task An_unreachable_provider_asks_to_sign_in_again_but_keeps_the_tokens()
    {
        var (_, _, session) = await SignInAsync("sub-provider-down");
        var count = Store.Count;
        fixture.Clock.Now += TimeSpan.FromMinutes(10);
        provider.Unreachable = true;
        try
        {
            Assert.Equal(CatalogState.SignIn, (await SearchAsync(session.Principal)).State);
            Assert.Equal(count, Store.Count);
        }
        finally
        {
            provider.Unreachable = false;
        }

        Assert.Equal(CatalogState.Ok, (await SearchAsync(session.Principal)).State);
    }

    [Fact]
    public async Task A_session_without_tokens_asks_to_sign_in_again()
    {
        var (_, _, session) = await SignInAsync("sub-without");
        // A password session, or one from before this version: the same user without a session id.
        var user = AppClaims.CreatePrincipal(new AppUser { Id = session.Principal.UserId()!.Value, DisplayName = "X", Email = "x@example.com" });
        Assert.Equal(CatalogState.SignIn, (await SearchAsync(user)).State);

        // Another user cannot use the session's tokens with its id.
        var other = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "999999"), new Claim(SuiteTokenStore.SessionClaim, session.Principal.FindFirstValue(SuiteTokenStore.SessionClaim)!)],
            CookieAuthenticationDefaults.AuthenticationScheme));
        Assert.Equal(CatalogState.SignIn, (await SearchAsync(other)).State);
        Assert.Equal(CatalogState.Ok, (await SearchAsync(session.Principal)).State);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, CatalogState.NoAccess)]
    [InlineData(HttpStatusCode.NotFound, CatalogState.Unsupported)]
    [InlineData(HttpStatusCode.MethodNotAllowed, CatalogState.Unsupported)]
    [InlineData(HttpStatusCode.InternalServerError, CatalogState.Unavailable)]
    [InlineData(HttpStatusCode.BadGateway, CatalogState.Unavailable)]
    [InlineData(HttpStatusCode.Found, CatalogState.Unavailable)]
    [InlineData(HttpStatusCode.Unauthorized, CatalogState.SignIn)]
    public async Task Answers_of_price_list_builder_map_to_states(HttpStatusCode status, CatalogState expected)
    {
        var (_, _, session) = await SignInAsync("sub-status-" + (int)status);
        priceLists.Status = status;
        var result = await SearchAsync(session.Principal);
        Assert.Equal(expected, result.State);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task A_token_without_price_list_builder_in_its_audience_means_no_role_there()
    {
        var (_, _, session) = await SignInAsync("sub-no-role");
        // Keycloak leaves Price List Builder out of the audience when the person has no role there: a 401 then means
        // no access, and signing in again would not help.
        provider.AccessAudiences = [FakeOidcProvider.ClientId];
        fixture.Clock.Now += TimeSpan.FromMinutes(10);
        priceLists.Status = HttpStatusCode.Unauthorized;
        Assert.Equal(CatalogState.NoAccess, (await SearchAsync(session.Principal)).State);
    }

    [Fact]
    public async Task Untrusted_or_missing_answers_are_not_reachable_right_now()
    {
        var (_, _, session) = await SignInAsync("sub-untrusted");
        priceLists.Body = "not json";
        Assert.Equal(CatalogState.Unavailable, (await SearchAsync(session.Principal)).State);
        priceLists.Body = """{"contract":2,"items":[]}""";
        Assert.Equal(CatalogState.Unavailable, (await SearchAsync(session.Principal)).State);
        priceLists.Body = """{"contract":1,"items":[{"id":"x"}]}""";
        Assert.Equal((CatalogState.Ok, 0), (await SearchAsync(session.Principal)) is var r ? (r.State, r.Items.Count) : default);
        priceLists.Body = null;
        priceLists.Unreachable = true;
        Assert.Equal(CatalogState.Unavailable, (await SearchAsync(session.Principal)).State);
    }

    [Fact]
    public async Task The_query_is_cut_to_a_hundred_characters()
    {
        var (_, _, session) = await SignInAsync("sub-long-query");
        await SearchAsync(session.Principal, "  " + new string('x', 150) + "  ");
        Assert.Equal("/api/suite/catalog?q=" + new string('x', 100) + "&limit=20", priceLists.Requests.Last().PathAndQuery);
    }

    [Fact]
    public async Task Signing_out_discards_the_tokens()
    {
        var (client, _, session) = await SignInAsync("sub-signout");
        var count = Store.Count;
        var page = await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct);
        var token = Html.HiddenFields(await page.Content.ReadAsStringAsync(Ct))["__RequestVerificationToken"];
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
        var signOut = await client.PostAsync(new Uri("/account/logout", UriKind.Relative), content, Ct);
        Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
        Assert.Equal(count - 1, Store.Count);
        Assert.Equal(CatalogState.SignIn, (await SearchAsync(session.Principal)).State);
    }

    [Fact]
    public async Task Signing_in_again_replaces_the_session_s_tokens()
    {
        var (client, _, first) = await SignInAsync("sub-again");
        var count = Store.Count;
        var query = await StartWithClientAsync(client);
        var claims = FakeOidcProvider.Person("sub-again", "sub-again@example.com", "user");
        claims["nonce"] = query["nonce"];
        var code = provider.IssueCode(provider.Sign(claims), query["code_challenge"]);
        var callback = await client.GetAsync(new Uri($"/auth/oidc/callback?code={code}&state={Uri.EscapeDataString(query["state"])}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        // The old session's tokens are gone; the new session has its own.
        Assert.Equal(count, Store.Count);
        Assert.Equal(CatalogState.SignIn, (await SearchAsync(first.Principal)).State);
    }

    private static async Task<Dictionary<string, string>> StartWithClientAsync(HttpClient client)
    {
        var start = await client.GetAsync(new Uri("/auth/oidc/login?next=%2Fquotes", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        return Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(start.Headers.Location!.Query).ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
    }

    [Fact]
    public async Task The_editor_offers_the_price_lists_only_when_configured()
    {
        var (client, _, _) = await SignInAsync("sub-editor");
        var html = await (await client.GetAsync(new Uri("/quotes/new", UriKind.Relative), Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("Lisää hinnastosta", WebUtility.HtmlDecode(html), StringComparison.Ordinal);

        // Without single sign-on the setting does nothing: the app works alone (the editor tests check the button).
        await using var plain = new AppFactory { Settings = new Dictionary<string, string> { ["SUITE_CATALOG_URL"] = FakePriceListBuilder.BaseUrl } };
        Assert.False(plain.Services.GetRequiredService<SuiteSettings>().CatalogEnabled);
    }
}
