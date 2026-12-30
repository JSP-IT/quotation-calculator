using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Suite;
using TestContext = Xunit.TestContext;

namespace QuotationCalculator.Web.Tests;

public sealed class SuiteDirectoryUnitTests
{
    private static SuiteSettings Load(string? directory)
    {
        var values = FakeOidcProvider.Settings(localLogin: true).ToDictionary(kv => kv.Key, kv => (string?)kv.Value);
        values["SUITE_DIRECTORY_URL"] = directory;
        return SuiteSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }

    [Fact]
    public void The_directory_url_is_read_trimmed_and_needs_single_sign_on()
    {
        var s = Load(" http://contracts:8080/ ");
        Assert.Equal(["http://contracts:8080"], s.DirectoryUrls);
        Assert.Equal(["http://customers:8080", "http://contracts:8080"], Load("http://customers:8080/, http://contracts:8080,,http://CUSTOMERS:8080").DirectoryUrls);
        Assert.True(s.DirectoryEnabled);
        Assert.False(Load(null).DirectoryEnabled);
        var alone = SuiteSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["SUITE_DIRECTORY_URL"] = "http://contracts:8080" }).Build());
        Assert.False(alone.DirectoryEnabled);
    }

    [Theory]
    [InlineData("ftp://contracts", "SUITE_DIRECTORY_URL must start with")]
    [InlineData("http://a.test,b.test", "SUITE_DIRECTORY_URL must start with")]
    [InlineData("http://a,http://b,http://c,http://d,http://e,http://f,http://g,http://h,http://i,http://j,http://k", "SUITE_DIRECTORY_URL takes at most 10 addresses")]
    public void A_bad_directory_url_stops_the_start(string url, string message)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Load(url));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_customers_are_found_in_any_case_and_sorted_by_name()
    {
        Customer[] customers =
        [
            new() { Id = 3, Name = "Öljy-Pekka Oy", Email = "info@oljy.example.com" },
            new() { Id = 1, Name = "Aalto Builders", ContactPerson = "Ölli Virta", BusinessId = "7654321-0", Address = "Street 1\nCity" },
            new() { Id = 2, Name = "Birch Design" },
        ];
        var all = SuiteDirectory.Items(customers, string.Empty, 20, "https://quotes.example.com");
        Assert.Equal(["Aalto Builders", "Birch Design", "Öljy-Pekka Oy"], all.Select(e => e.Name));
        var first = all[0];
        Assert.Equal(("customer:1", "7654321-0", "Ölli Virta", "", "Street 1\nCity", "https://quotes.example.com/customers?edit=1"),
            (first.Id, first.BusinessId, first.ContactPerson, first.Email, first.Address, first.Url));

        Assert.Equal(["Aalto Builders", "Öljy-Pekka Oy"], SuiteDirectory.Items(customers, "öL", 20, "").Select(e => e.Name));
        Assert.Equal(["Aalto Builders"], SuiteDirectory.Items(customers, "7654321", 20, "").Select(e => e.Name));
        Assert.Equal(["Öljy-Pekka Oy"], SuiteDirectory.Items(customers, "INFO@", 20, "").Select(e => e.Name));
        Assert.Single(SuiteDirectory.Items(customers, string.Empty, 1, ""));

        // The billing address is given only when there is one.
        Assert.DoesNotContain("billingAddress", JsonSerializer.Serialize(first, JsonSerializerOptions.Web), StringComparison.Ordinal);
        customers[1].BillingAddress = "PL 1\nCity";
        Assert.Equal("PL 1\nCity", SuiteDirectory.Items(customers, "aalto", 20, "")[0].BillingAddress);
    }

    private static DirectoryResult? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return SuiteDirectoryLookup.Parse(document.RootElement);
    }

    private static string Entry(string overrides)
    {
        var entry = new Dictionary<string, object?>
        {
            ["id"] = "partner:4",
            ["name"] = "Northwind\tFacilities  Oy",
            ["businessId"] = "1234567-8",
            ["contactPerson"] = "Kaisa Lind",
            ["email"] = "kaisa@example.com",
            ["phone"] = "+358 40 123 4567",
            ["address"] = "Rantakatu 5\n\n00100 Helsinki",
            ["url"] = "https://contracts.example.test/partners/4",
        };
        foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(overrides)!)
        {
            entry[key] = value;
        }

        return JsonSerializer.Serialize(entry);
    }

    [Fact]
    public void A_directory_answer_is_read_as_plain_text()
    {
        var result = Parse($$"""{"contract":1,"app":"partner-list","name":"Partner list","items":[{{Entry("{}")}}]}""")!;
        Assert.Equal((DirectoryState.Ok, "partner-list", "Partner list"), (result.State, result.App, result.AppName));
        var entry = Assert.Single(result.Items);
        Assert.Equal(("partner:4", "Northwind Facilities Oy", "Rantakatu 5\n00100 Helsinki"), (entry.Id, entry.Name, entry.Address));
        Assert.Equal("https://contracts.example.test/partners/4", entry.Url);

        // An app of the suite is called by its name in the language of the page, whatever the answer calls it.
        using (new CultureScope("en-GB"))
        {
            Assert.Equal("Contract Reminder", Parse("""{"contract":1,"app":"contract-reminder","items":[]}""")!.AppName);
        }

        using (new CultureScope("fi-FI"))
        {
            Assert.Equal("Sopimusmuistuttaja", Parse("""{"contract":1,"app":"contract-reminder","name":"Contract Reminder","items":[]}""")!.AppName);
            Assert.Equal("Another app", Parse("""{"contract":1,"app":"another-app","name":"Another app","items":[]}""")!.AppName);
        }

    }

    [Theory]
    [InlineData("""{"id":"bad id"}""")]
    [InlineData("""{"name":"  "}""")]
    [InlineData("""{"name":null}""")]
    [InlineData("""{"url":"javascript:alert(1)"}""")]
    [InlineData("""{"url":"/partners/4"}""")]
    public void Entries_that_do_not_fit_the_contract_are_left_out(string overrides) =>
        Assert.Empty(Parse($$"""{"contract":1,"app":"contract-reminder","items":[{{Entry(overrides)}}]}""")!.Items);

    [Fact]
    public void Missing_or_too_long_details_are_empty()
    {
        var overrides = JsonSerializer.Serialize(new { email = (string?)null, phone = 12, contactPerson = new string('c', 151) });
        var entry = Assert.Single(Parse($$"""{"contract":1,"app":"contract-reminder","items":[{{Entry(overrides)}}]}""")!.Items);
        Assert.Equal(("", "", ""), (entry.Email, entry.Phone, entry.ContactPerson));
    }

    [Fact]
    public void The_optional_details_of_customer_management_are_read_and_checked()
    {
        DirectoryEntry Read(object overrides) => Assert.Single(Parse($$"""{"contract":1,"app":"customer-management","items":[{{Entry(JsonSerializer.Serialize(overrides))}}]}""")!.Items);
        var full = Read(new { kind = "person", customerNumber = "C-12", billingAddress = "PL 1\n\n00200 Helsinki", archived = true, mergedFrom = new object[] { "customer:9", "bad id", 7 } });
        Assert.Equal(("person", "C-12", "PL 1\n00200 Helsinki", true), (full.Kind, full.CustomerNumber, full.BillingAddress, full.Archived));
        Assert.Equal(["customer:9"], full.MergedFrom);

        // Without them, or with something else in them, the entry is as before.
        foreach (var plain in new[] { Read(new { }), Read(new { kind = 1, customerNumber = new string('1', 41), archived = "yes", mergedFrom = "customer:9", billingAddress = new string('x', 501) }) })
        {
            Assert.Equal((null, null, null, null, null), (plain.Kind, plain.CustomerNumber, plain.BillingAddress, plain.Archived, plain.MergedFrom));
        }

        // The same as the address, or empty: known to be the same.
        Assert.Equal(string.Empty, Read(new { billingAddress = "" }).BillingAddress);
        Assert.Equal(string.Empty, Read(new { billingAddress = "Rantakatu 5\n00100 Helsinki" }).BillingAddress);
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{"contract":2,"app":"contract-reminder","items":[]}""")]
    [InlineData("""{"contract":1,"items":[]}""")]
    [InlineData("""{"contract":1,"app":"Contract Reminder","items":[]}""")]
    [InlineData("""{"contract":1,"app":"contract-reminder","items":{}}""")]
    public void An_answer_that_is_not_a_directory_is_refused(string json) => Assert.Null(Parse(json));
}

public sealed class DirectoryFixture : IAsyncDisposable
{
    public FakeOidcProvider Provider { get; } = new();

    public AppFactory App { get; }

    public DirectoryFixture() => App = new AppFactory { Provider = Provider, Settings = FakeOidcProvider.Settings(localLogin: false) };

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Provider.Dispose();
    }
}

/// <summary>The directory endpoint, as another app of the suite calls it.</summary>
public sealed class SuiteDirectoryTests(DirectoryFixture fixture) : IClassFixture<DirectoryFixture>
{
    private readonly AppFactory app = fixture.App;
    private readonly FakeOidcProvider provider = fixture.Provider;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Token(string subject, string role) => provider.Sign(FakeOidcProvider.Person(subject, subject + "@example.com", role));

    private async Task<HttpResponseMessage> DirectoryAsync(string? token, string query = "", string? language = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(SuiteDirectory.Path + query, UriKind.Relative));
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
    public async Task The_directory_needs_a_valid_token_and_a_role()
    {
        var missing = await DirectoryAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal("Bearer", missing.Headers.WwwAuthenticate.Single().Scheme);
        var body = await missing.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("unauthenticated", body.GetProperty("error").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("message").GetString()));

        var forbidden = await DirectoryAsync(Token("dir-none", "viewer"));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("forbidden", (await forbidden.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=51")]
    [InlineData("?limit=ten")]
    [InlineData("?limit=-1")]
    public async Task Bad_parameters_give_400_with_the_error_and_a_message(string query)
    {
        var response = await DirectoryAsync(Token("dir-user", "user"), query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("validation", body.GetProperty("error").GetString());
        Assert.Contains("limit", body.GetProperty("message").GetString(), StringComparison.Ordinal);

        var tooLong = await DirectoryAsync(Token("dir-user", "user"), "?q=" + new string('x', 101));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task The_customers_are_listed_for_another_app_in_both_languages()
    {
        using (var scope = app.Services.CreateScope())
        {
            var customers = scope.ServiceProvider.GetRequiredService<CustomerService>();
            Assert.True((await customers.SaveAsync(new Customer { Name = "Zephyr Interiors Oy", BusinessId = "2345678-9", ContactPerson = "Oona Kallio", Email = "oona@zephyr.example.com", Language = "fi" }, Ct)).Succeeded);
            Assert.True((await customers.SaveAsync(new Customer { Name = "Zephyr Logistics", Language = "en" }, Ct)).Succeeded);
        }

        var response = await DirectoryAsync(Token("dir-user", "user"), "?q=zephyr&limit=5", "en");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((1, "quotation-calculator", "Quotation Calculator"), (body.GetProperty("contract").GetInt32(), body.GetProperty("app").GetString(), body.GetProperty("name").GetString()));
        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["Zephyr Interiors Oy", "Zephyr Logistics"], items.Select(i => i.GetProperty("name").GetString()));
        var first = items[0];
        Assert.Matches("^customer:[0-9]+$", first.GetProperty("id").GetString());
        Assert.Equal(("2345678-9", "Oona Kallio", "oona@zephyr.example.com", ""), (first.GetProperty("businessId").GetString(), first.GetProperty("contactPerson").GetString(),
            first.GetProperty("email").GetString(), first.GetProperty("phone").GetString()));
        Assert.StartsWith(FakeOidcProvider.PublicUrl + "/customers?edit=", first.GetProperty("url").GetString(), StringComparison.Ordinal);

        // By ids: only the asked ones, whatever q says; one that is not there is left out.
        var second = items[1].GetProperty("id").GetString();
        var byId = await (await DirectoryAsync(Token("dir-user", "user"), $"?ids={second},customer:999999&q=nothing")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(second, Assert.Single(byId.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
        Assert.Empty((await (await DirectoryAsync(Token("dir-user", "user"), "?ids=customer:999999")).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray());
        foreach (var bad in new[] { "?ids=", "?ids=a%20b", "?ids=" + string.Join(',', Enumerable.Range(1, 51).Select(i => $"customer:{i}")) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await DirectoryAsync(Token("dir-user", "user"), bad)).StatusCode);
        }

        var fi = await (await DirectoryAsync(Token("dir-user", "user"), "?q=ZEPHYR%20INT", "fi")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Tarjouslaskuri", fi.GetProperty("name").GetString());
        Assert.Single(fi.GetProperty("items").EnumerateArray());
    }
}

/// <summary>"Find in another app" on the customer form, against a fake Contract Reminder.</summary>
public sealed class DirectoryLookupTests : BunitContext
{
    private const string AccessToken = "access-token-of-the-person";

    private readonly TestServices s = new();
    private readonly CultureScope culture = new("en-GB");
    private readonly FakeContractReminder contracts = new();
    private readonly string sessionId;

    public DirectoryLookupTests()
    {
        Services.AddSingleton<Localizer>();
        Services.AddSingleton(s.Customers);
        Services.AddSingleton(new SuiteSettings
        {
            Issuer = FakeOidcProvider.Issuer,
            ClientSecret = FakeOidcProvider.ClientSecret,
            PublicUrl = FakeOidcProvider.PublicUrl,
            DirectoryUrls = [FakeContractReminder.BaseUrl],
        });
        Services.AddSingleton<TimeProvider>(s.Clock);
        Services.AddLogging();
        Services.AddOptions();
        Services.AddSingleton<SuiteTokenStore>();
        Services.AddScoped<SuiteDirectoryLookup>();
        Services.AddHttpClient(PriceListCatalog.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => contracts);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = AddAuthorization();
        sessionId = Services.GetRequiredService<SuiteTokenStore>().Add(1, new SuiteTokenSet { AccessToken = AccessToken, AccessTokenExpiresAt = s.Clock.GetUtcNow().AddHours(1) });
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(SuiteTokenStore.SessionClaim, sessionId));
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        contracts.Dispose();
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private static void WaitFor(IRenderedComponent<CustomersPage> cut, Action assertion) => cut.WaitForAssertion(assertion, TimeSpan.FromSeconds(5));

    private IRenderedComponent<CustomersPage> OpenNew()
    {
        var cut = Render<CustomersPage>();
        cut.FindAll("button").First(b => b.TextContent == "New customer").Click();
        cut.WaitForElement("#directory-q");
        return cut;
    }

    private static void Search(IRenderedComponent<CustomersPage> cut, string text)
    {
        cut.Find("#directory-q").Change(text);
        cut.Find(".directory-search").Submit();
    }

    [Fact]
    public async Task A_partner_of_contract_reminder_fills_the_new_customer_and_is_linked()
    {
        var cut = OpenNew();
        Search(cut, "northwind");

        WaitFor(cut, () => Assert.Single(cut.FindAll(".directory-entry")));
        var (path, token, _, language, _) = contracts.Requests.Last();
        Assert.Equal(("/api/suite/directory?q=northwind&limit=20", AccessToken, "en"), (path, token, language));
        Assert.Contains("1234567-8 · Kaisa Lind · kaisa.lind@northwind.example.com", cut.Find(".directory-entry").TextContent, StringComparison.Ordinal);
        Assert.Contains("1 found in Contract Reminder", cut.Find(".directory-lookup [role=status]").TextContent, StringComparison.Ordinal);

        var use = cut.Find(".directory-entry button");
        Assert.Equal("Use these details: Northwind Facilities Oy", use.GetAttribute("aria-label"));
        use.Click();

        WaitFor(cut, () => Assert.Equal("Northwind Facilities Oy", cut.Find("#c-name").GetAttribute("value")));
        Assert.Equal("1234567-8", cut.Find("#c-bid").GetAttribute("value"));
        Assert.Equal("Kaisa Lind", cut.Find("#c-contact").GetAttribute("value"));
        Assert.Equal("kaisa.lind@northwind.example.com", cut.Find("#c-email").GetAttribute("value"));
        Assert.Contains("Details filled in from Contract Reminder", cut.Markup, StringComparison.Ordinal);
        var link = cut.Find(".source-link a");
        Assert.Equal("https://contracts.example.test/partners/4", link.GetAttribute("href"));
        Assert.Contains("Details copied from Contract Reminder", cut.Find(".source-link").TextContent, StringComparison.Ordinal);

        // Nothing is saved until the person saves; then the customer keeps the link.
        Assert.Empty(await s.Customers.ListAsync(ct: TestContext.Current.CancellationToken));
        cut.Find("form.form-grid").Submit();
        WaitFor(cut, () => Assert.Single(cut.FindAll("tbody tr")));
        var saved = await s.Customers.GetAsync((await s.Customers.ListAsync(ct: TestContext.Current.CancellationToken)).Single().Id, TestContext.Current.CancellationToken);
        Assert.Equal(("contract-reminder", "partner:4", "Northwind Facilities Oy", "https://contracts.example.test/partners/4"), (saved!.SourceApp, saved.SourceRef, saved.SourceTitle, saved.SourceUrl));
        Assert.Equal("Rantakatu 5\n00100 Helsinki", saved.Address);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "You have no access to the other app")]
    [InlineData(HttpStatusCode.NotFound, "does not offer its details to other apps")]
    [InlineData(HttpStatusCode.Unauthorized, "did not accept your sign-in")]
    [InlineData(HttpStatusCode.InternalServerError, "The other app is not reachable right now")]
    public void Failures_are_explained_and_the_form_keeps_working(HttpStatusCode status, string text)
    {
        contracts.Status = status;
        var cut = OpenNew();
        Search(cut, "northwind");
        WaitFor(cut, () => Assert.Contains(text, cut.Find(".directory-lookup .catalog-note").TextContent, StringComparison.Ordinal));
        cut.Find("#c-name").Change("Typed by hand");
        Assert.Equal("Typed by hand", cut.Find("#c-name").GetAttribute("value"));
    }

    [Fact]
    public void When_contract_reminder_is_down_the_search_can_be_tried_again()
    {
        contracts.Unreachable = true;
        var cut = OpenNew();
        Search(cut, "pine");
        WaitFor(cut, () => Assert.Contains("not reachable", cut.Find(".catalog-note").TextContent, StringComparison.Ordinal));
        contracts.Unreachable = false;
        cut.Find(".catalog-note button").Click();
        WaitFor(cut, () => Assert.Single(cut.FindAll(".directory-entry")));
    }

    [Fact]
    public void Without_tokens_the_search_asks_to_sign_in_again()
    {
        Services.GetRequiredService<SuiteTokenStore>().Remove(sessionId);
        var cut = OpenNew();
        Search(cut, "pine");
        WaitFor(cut, () => Assert.Equal("/auth/oidc/login?next=%2F", cut.Find(".catalog-note a").GetAttribute("href")));
        Assert.Empty(contracts.Requests);
    }

    [Fact]
    public void Text_from_the_other_app_is_shown_as_text()
    {
        contracts.DirectoryBody = """
            {"contract":1,"app":"partner-list","name":"<b>PL</b>","items":[{"id":"partner:1","name":"<script>alert(1)</script>Acme","url":"https://contracts.example.test/partners/1"}]}
            """;
        var cut = OpenNew();
        Search(cut, "acme");
        WaitFor(cut, () => Assert.Single(cut.FindAll(".directory-entry")));
        Assert.Equal("<script>alert(1)</script>Acme", cut.Find(".directory-entry-name").TextContent);
        Assert.Empty(cut.FindAll(".directory-lookup script"));
        Assert.Empty(cut.FindAll(".directory-lookup b"));
    }

    [Fact]
    public async Task Editing_a_customer_offers_no_search_and_a_link_opens_the_customer()
    {
        var saved = await s.Customers.SaveAsync(new Customer { Name = "Birch Design", Language = "en" }, TestContext.Current.CancellationToken);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"customers?edit={saved.Value!.Id}");
        var cut = Render<CustomersPage>();
        WaitFor(cut, () => Assert.Equal("Birch Design", cut.Find("#c-name").GetAttribute("value")));
        Assert.Empty(cut.FindAll(".directory-lookup"));
    }
}

/// <summary>Without SUITE_DIRECTORY_URL the customer form is as before.</summary>
public sealed class DirectoryAloneTests : BunitContext
{
    private readonly TestServices s = new();

    protected override async ValueTask DisposeAsyncCore()
    {
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    [Fact]
    public void The_customer_form_has_no_search_without_the_setting()
    {
        Services.AddSingleton<Localizer>();
        Services.AddSingleton(s.Customers);
        Services.AddSingleton(new SuiteSettings());
        AddAuthorization().SetAuthorized("Aino");
        var cut = Render<CustomersPage>();
        cut.FindAll("button")[0].Click();
        cut.WaitForElement("#c-name");
        Assert.Empty(cut.FindAll(".directory-lookup"));
    }
}
