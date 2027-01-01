using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Suite;
using TestContext = Xunit.TestContext;

namespace QuotationCalculator.Web.Tests;

/// <summary>Customers from several apps, and comparing a saved one with the record it was copied from.</summary>
public sealed class CustomerSourceTests : BunitContext
{
    private readonly TestServices s = new();
    private readonly CultureScope culture = new("en-GB");
    private readonly FakeSuite suite = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public CustomerSourceTests()
    {
        Services.AddSingleton<Localizer>();
        Services.AddSingleton(s.Customers);
        Services.AddSingleton(new SuiteSettings
        {
            Issuer = FakeOidcProvider.Issuer,
            PublicUrl = FakeOidcProvider.PublicUrl,
            DirectoryUrls = [FakeSuite.Address(FakeSuite.Customers), FakeSuite.Address(FakeSuite.Contracts)],
        });
        Services.AddSingleton<TimeProvider>(s.Clock);
        Services.AddLogging();
        Services.AddOptions();
        Services.AddSingleton<SuiteTokenStore>();
        Services.AddScoped<SuiteDirectoryLookup>();
        Services.AddHttpClient(PriceListCatalog.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => suite);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = AddAuthorization();
        var session = Services.GetRequiredService<SuiteTokenStore>().Add(1, new SuiteTokenSet { AccessToken = "token-1", AccessTokenExpiresAt = s.Clock.GetUtcNow().AddHours(1) });
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(SuiteTokenStore.SessionClaim, session));
        suite.Hosts[FakeSuite.Customers] = _ => Directory("customer-management", Customer());
        suite.Hosts[FakeSuite.Contracts] = _ => Directory("contract-reminder", new { id = "partner:4", name = "Northwind Facilities", url = "https://contracts.example.test/partners/4" });
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        suite.Dispose();
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private static HttpResponseMessage Directory(string app, params object[] items) => FakeSuite.Json(JsonSerializer.Serialize(new { contract = 1, app, items }));

    private static Dictionary<string, object?> Customer(string id = "customer:12", string name = "Northwind Facilities Oy") => new()
    {
        ["id"] = id,
        ["name"] = name,
        ["kind"] = "person",
        ["customerNumber"] = "C-12",
        ["businessId"] = "1234567-8",
        ["contactPerson"] = "Kaisa Lind",
        ["email"] = "kaisa.lind@example.com",
        ["phone"] = "",
        ["address"] = "Rantakatu 5",
        ["billingAddress"] = "PL 1",
        ["url"] = "https://customers.example.test/customers/12",
    };

    private static void WaitFor(IRenderedComponent<CustomersPage> cut, Action assertion) => cut.WaitForAssertion(assertion, TimeSpan.FromSeconds(5));

    private IRenderedComponent<CustomersPage> Search(string text)
    {
        var cut = Render<CustomersPage>();
        cut.FindAll("button").First(b => b.TextContent == "New customer").Click();
        cut.WaitForElement("#directory-q").Change(text);
        cut.Find(".directory-search").Submit();
        WaitFor(cut, () => Assert.NotEmpty(cut.FindAll(".directory-lookup h4")));
        return cut;
    }

    private async Task<IRenderedComponent<CustomersPage>> OpenSavedAsync(string app = "customer-management", string? id = "customer:12")
    {
        var saved = await s.Customers.SaveAsync(new Customer
        {
            Name = "Northwind Facilities Oy", BusinessId = "1234567-8", ContactPerson = "Kaisa Lind", Email = "kaisa.lind@example.com", Address = "Vanhakatu 1", BillingAddress = "PL 1", Language = "en",
            SourceApp = app, SourceRef = id, SourceTitle = "Northwind Facilities Oy", SourceUrl = "https://customers.example.test/customers/12",
        }, Ct);
        Assert.True(saved.Succeeded);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"customers?edit={saved.Value!.Id}");
        var cut = Render<CustomersPage>();
        cut.WaitForElement("#c-name");
        return cut;
    }

    private static void Compare(IRenderedComponent<CustomersPage> cut)
    {
        cut.Find(".source-check button").Click();
        WaitFor(cut, () => Assert.NotEmpty(cut.FindAll(".source-check p")));
    }

    [Fact]
    public async Task The_results_are_grouped_by_app_in_the_order_of_the_setting()
    {
        var cut = Search("northwind");
        Assert.Equal(["Customer Management", "Contract Reminder"], cut.FindAll(".directory-lookup h4").Select(h => h.TextContent));
        Assert.Equal(["customers", "contracts"], suite.Requests.Select(r => r.Host).OrderDescending());
        Assert.All(suite.Requests, r => Assert.Equal(("/api/suite/directory?q=northwind&limit=20", "token-1", "en"), (r.Path, r.Token, r.Language)));
        Assert.Contains("Person · no. C-12 · 1234567-8", cut.Find(".directory-entry").TextContent, StringComparison.Ordinal);
        Assert.Equal("1 found in Customer Management. 1 found in Contract Reminder.", cut.Find(".directory-lookup [role=status]").TextContent);

        cut.Find(".directory-entry button").Click();
        WaitFor(cut, () => Assert.Equal("PL 1", cut.Find("#c-billing").GetAttribute("value")));
        cut.Find("form.form-grid").Submit();
        WaitFor(cut, () => Assert.Single(cut.FindAll("tbody tr")));
        var saved = (await s.Customers.AllAsync(Ct)).Single();
        Assert.Equal(("customer-management", "customer:12", "https://customers.example.test/customers/12", "PL 1"), (saved.SourceApp, saved.SourceRef, saved.SourceUrl, saved.BillingAddress));
    }

    [Theory]
    [InlineData(0, "", "not reachable")]
    [InlineData(200, "x", "not reachable")]
    [InlineData(403, "{}", "You have no access to the other app.")]
    [InlineData(401, "{}", "did not accept your sign-in")]
    [InlineData(404, "{}", "does not offer its details")]
    public void One_app_that_fails_does_not_hide_the_others(int status, string body, string text)
    {
        if (status == 0)
        {
            suite.Hosts.Remove(FakeSuite.Customers);
        }
        else
        {
            suite.Hosts[FakeSuite.Customers] = _ => FakeSuite.Json(body, (HttpStatusCode)status);
        }

        var cut = Search("northwind");
        Assert.Equal(["Customer Management", "Contract Reminder"], cut.FindAll(".directory-lookup h4").Select(h => h.TextContent));
        Assert.Contains(text, Assert.Single(cut.FindAll(".catalog-note")).TextContent, StringComparison.Ordinal);
        Assert.Equal("Northwind Facilities", Assert.Single(cut.FindAll(".directory-entry-name")).TextContent);
        Assert.Equal("No answer from Customer Management. 1 found in Contract Reminder.", cut.Find(".directory-lookup [role=status]").TextContent);
    }

    [Fact]
    public async Task A_saved_customer_shows_what_has_changed_and_the_person_decides()
    {
        var cut = await OpenSavedAsync();
        Assert.Empty(suite.Requests);
        Compare(cut);

        // Only the app that the customer came from is asked, by the id.
        var request = Assert.Single(suite.Requests);
        Assert.Equal(("customers", "/api/suite/directory?ids=customer%3A12"), (request.Host, request.Path));
        Assert.Equal(["Address"], cut.FindAll(".source-changes dt").Select(d => d.TextContent));
        Assert.Contains("Rantakatu 5", cut.Find(".source-changes").TextContent, StringComparison.Ordinal);
        Assert.Contains("Here: Vanhakatu 1", cut.Find(".source-changes").TextContent, StringComparison.Ordinal);
        Assert.Equal("Vanhakatu 1", cut.Find("#c-address").GetAttribute("value"));

        cut.FindAll(".source-check button")[1].Click();
        WaitFor(cut, () => Assert.Equal("Rantakatu 5", cut.Find("#c-address").GetAttribute("value")));
        Assert.Equal("Vanhakatu 1", (await s.Customers.AllAsync(Ct)).Single().Address);
        Compare(cut);
        Assert.Contains("The details are the same in Customer Management.", cut.Find(".source-check").TextContent, StringComparison.Ordinal);
        Assert.Single(cut.FindAll(".source-check button"));
    }

    [Fact]
    public async Task A_merged_and_an_archived_customer_are_told_and_the_link_follows_the_remaining_one()
    {
        var remaining = Customer("customer:20", "Northwind Group Oy");
        remaining["archived"] = true;
        remaining["mergedFrom"] = new[] { "customer:12" };
        remaining["url"] = "https://customers.example.test/customers/20";
        suite.Hosts[FakeSuite.Customers] = _ => Directory("customer-management", remaining);
        var cut = await OpenSavedAsync();
        Compare(cut);
        Assert.Contains("merged into another in Customer Management: Northwind Group Oy.", cut.Find(".source-check").TextContent, StringComparison.Ordinal);
        Assert.Contains("archived in Customer Management", cut.Find(".source-check").TextContent, StringComparison.Ordinal);
        cut.FindAll(".source-check button")[1].Click();
        cut.Find("form.form-grid").Submit();
        WaitFor(cut, () => Assert.Empty(cut.FindAll("#c-name")));
        var saved = (await s.Customers.AllAsync(Ct)).Single();
        Assert.Equal(("customer:20", "https://customers.example.test/customers/20", "Northwind Group Oy"), (saved.SourceRef, saved.SourceUrl, saved.Name));
    }

    [Theory]
    [InlineData("""{"contract":1,"app":"customer-management","items":[]}""", "does not have this record any more, or you may not see it")]
    [InlineData("""{"contract":1,"app":"customer-management","items":[{"id":"customer:1","name":"Another","url":"https://customers.example.test/1"}]}""", "does not offer its details")]
    [InlineData("""{"contract":1,"app":"some-other-app","items":[]}""", "does not offer its details")]
    [InlineData("broken", "not reachable")]
    public async Task Without_the_record_the_details_stay(string body, string text)
    {
        suite.Hosts[FakeSuite.Customers] = _ => FakeSuite.Json(body);
        var cut = await OpenSavedAsync();
        Compare(cut);
        Assert.Contains(text, cut.Find(".source-check").TextContent, StringComparison.Ordinal);
        Assert.Equal("Vanhakatu 1", cut.Find("#c-address").GetAttribute("value"));
    }

    [Fact]
    public async Task A_billing_address_typed_here_stays_when_the_app_does_not_know_billing_addresses()
    {
        suite.Hosts[FakeSuite.Contracts] = _ => Directory("contract-reminder", new { id = "partner:4", name = "Northwind Facilities Oy", businessId = "1234567-8", contactPerson = "Kaisa Lind", email = "kaisa.lind@example.com", address = "Vanhakatu 1", url = "https://contracts.example.test/partners/4" });
        var cut = await OpenSavedAsync("contract-reminder", "partner:4");
        Compare(cut);
        Assert.Contains("The details are the same in Contract Reminder.", cut.Find(".source-check").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_customer_copied_by_an_earlier_version_has_no_id_and_nothing_to_compare_with()
    {
        var cut = await OpenSavedAsync(id: null);
        Assert.NotEmpty(cut.FindAll(".source-link"));
        Assert.Empty(cut.FindAll(".source-check"));
    }
}

/// <summary>The quotations of a customer, as Customer Management asks for them.</summary>
public sealed class CustomerRecordsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CustomerQuote Quote(int id, string? sourceRef = null, string businessId = "", string? app = "customer-management", int day = 1, int customer = 100) =>
        new(id, $"Q-2026-{id:0000}", "Painting", QuoteStatus.Accepted, new DateOnly(2026, 12, day), customer, sourceRef is null ? null : app, sourceRef, businessId);

    [Fact]
    public void A_quotation_belongs_to_the_customer_by_the_id_or_the_business_id_only()
    {
        CustomerQuote[] quotes =
        [
            Quote(1, "customer:12"),
            Quote(2, businessId: "fi 1234567-8", day: 3),
            Quote(3, "customer:12", app: "contract-reminder"),
            Quote(4, "customer:1"),
            Quote(5, businessId: ""),
            Quote(6, "customer:12", "FI1234567-8", day: 3),
        ];
        Assert.Equal([6, 2, 1], CustomerRecords.Find(quotes, "customer:12", "FI 1234567-8", []).Select(q => q.Id));
        Assert.Equal([6, 1], CustomerRecords.Find(quotes, "customer:12", null, []).Select(q => q.Id));
        Assert.Equal([6, 1], CustomerRecords.Find(quotes, "customer:12", "  ", []).Select(q => q.Id));
        Assert.Empty(CustomerRecords.Find(quotes, "customer:99", "7654321-0", []));
    }

    [Fact]
    public void A_quotation_belongs_to_the_customer_also_by_the_other_records_of_the_customer()
    {
        CustomerQuote[] quotes =
        [
            Quote(1, customer: 3),
            Quote(2, "partner:5", app: "contract-reminder"),
            Quote(3, "customer:8"),
            Quote(4, "customer:12", customer: 3, day: 2),
            Quote(5, "customer:3", app: "invoicing"),
            Quote(6, customer: 30),
        ];
        int[] Ids(params string[] refs) => [.. CustomerRecords.Find(quotes, "customer:12", null, refs).Select(q => q.Id)];

        Assert.Equal([4], Ids());
        // This app's own customer. A quotation that belongs for two reasons is there once.
        Assert.Equal([4, 1], Ids("quotation-calculator/customer:3"));
        // The record that the customer was copied from, also when it has been merged into the asked one.
        Assert.Equal([4, 2], Ids("contract-reminder/partner:5"));
        Assert.Equal([4, 3], Ids("customer-management/customer:8"));
        Assert.Equal([4, 3, 2, 1], Ids("quotation-calculator/customer:3", "contract-reminder/partner:5", "customer-management/customer:8"));
        // The same id in another app is another record.
        Assert.Equal([4], Ids("contract-reminder/customer:3", "quotation-calculator/partner:5", "quotation-calculator/customer:03", "timesheet/customer:8"));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("quotation-calculator/customer:3", 1)]
    [InlineData("quotation-calculator/customer:3,contract-reminder/partner:5,quotation-calculator/customer:3", 2)]
    [InlineData("customer:3", -1)]
    [InlineData("quotation-calculator/customer:3,", -1)]
    [InlineData("quotation-calculator/", -1)]
    [InlineData("/customer:3", -1)]
    [InlineData("Quotation/customer:3", -1)]
    [InlineData("quotation-calculator/customer 3", -1)]
    [InlineData("quotation-calculator/customer:3/4", -1)]
    public void The_other_records_are_checked(string? value, int count) =>
        Assert.Equal(count, CustomerRecords.TryGetRefs(value, out var refs) ? refs.Count : -1);

    [Fact]
    public async Task The_endpoint_has_the_access_rules_of_the_app_and_gives_no_amounts()
    {
        await using var app = new SuiteApp();
        var customers = app.Service<CustomerService>();
        var linked = (await customers.SaveAsync(new Customer
        {
            Name = "Asunto Oy Koivurinne", Language = "fi", SourceApp = "customer-management", SourceRef = "customer:12", SourceTitle = "Asunto Oy Koivurinne",
            SourceUrl = "https://customers.example.test/customers/12",
        }, Ct)).Value!;
        var typed = (await customers.SaveAsync(new Customer { Name = "Koivurinne", BusinessId = "1234567-8", Language = "fi" }, Ct)).Value!;
        var sameName = (await customers.SaveAsync(new Customer { Name = "Asunto Oy Koivurinne", Language = "fi" }, Ct)).Value!;
        var quotes = app.Service<QuoteService>();
        foreach (var (customer, day) in new[] { (linked, 1), (typed, 2), (sameName, 3) })
        {
            var quote = TestServices.SampleQuote($"Painting {day}");
            (quote.CustomerId, quote.Status, quote.IssueDate) = (customer.Id, QuoteStatus.Accepted, new DateOnly(2026, 3, day));
            Assert.True((await quotes.SaveAsync(quote, null, Ct)).Succeeded);
        }

        // A project in Timesheet that was opened of a quotation says nothing about its customer.
        await using (var db = await app.Service<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(Ct))
        {
            var ids = await db.Quotations.Where(q => q.CustomerId == sameName.Id).Select(q => q.Id).ToListAsync(Ct);
            db.QuoteLinks.AddRange(ids.Select(id => new QuoteLink { QuotationId = id, App = "timesheet", Ref = "timesheet-project:8", Title = "x", Url = "https://timesheet.example.test/projects/8", ProjectRef = "project:5" }));
            await db.SaveChangesAsync(Ct);
        }

        async Task<HttpResponseMessage> Get(string query, string? token, string language = "en")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(CustomerRecords.Path + query, UriKind.Relative));
            request.Headers.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
            request.Headers.TryAddWithoutValidation("Accept-Language", language);
            return await app.App.Client().SendAsync(request, Ct);
        }

        var user = app.Token("reader", "user");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("?customer=customer:12", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("?customer=customer:12", app.Token("nobody", "viewer"))).StatusCode);
        foreach (var bad in new[] { "", "?customer=", "?customer=a%20b", "?customer=customer:12&limit=0", "?customer=customer:12&limit=51", "?customer=customer:12&businessId=" + new string('1', 51),
            "?customer=customer:12&refs=customer:3", "?customer=customer:12&refs=" + string.Join(',', Enumerable.Range(1, 51).Select(i => $"timesheet/customer:{i}")) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Get(bad, user)).StatusCode);
        }

        // The customer of this app that was brought to Customer Management, which has no business ID.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get($"?customer=customer:99&refs=quotation-calculator/customer:{sameName.Id}", null)).StatusCode);
        foreach (var (refs, total) in new[] { ($"quotation-calculator/customer:{sameName.Id}", 1), ($"quotation-calculator%2Fcustomer%3A{sameName.Id}%2Ccustomer-management%2Fcustomer%3A12", 2), ("quotation-calculator/customer:999", 0), ("timesheet/timesheet-project:8", 0),
            (string.Join(',', Enumerable.Range(1001, 50).Select(i => $"timesheet/customer:{i}")), 0) })
        {
            var found = await (await Get("?customer=customer:99&refs=" + refs, user)).Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal((total, total), (found.GetProperty("total").GetInt32(), found.GetProperty("items").GetArrayLength()));
        }

        var response = await Get("?customer=customer:12&businessId=1234567-8&limit=1", user, "fi");
        Assert.Equal((HttpStatusCode.OK, "no-store"), (response.StatusCode, response.Headers.CacheControl!.ToString()));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((1, "quotation-calculator", "Tarjouslaskuri", 2), (body.GetProperty("contract").GetInt32(), body.GetProperty("app").GetString(), body.GetProperty("name").GetString(), body.GetProperty("total").GetInt32()));
        var item = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(["id", "kind", "title", "status", "statusText", "date", "url"], item.EnumerateObject().Select(p => p.Name));
        Assert.Equal(("quotation", "accepted", "Hyväksytty", "2026-03-02"), (item.GetProperty("kind").GetString(), item.GetProperty("status").GetString(), item.GetProperty("statusText").GetString(), item.GetProperty("date").GetString()));
        Assert.EndsWith(" Painting 2", item.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Matches("^quote:[0-9]+$", item.GetProperty("id").GetString());
        Assert.StartsWith(FakeOidcProvider.PublicUrl + "/quotes/", item.GetProperty("url").GetString(), StringComparison.Ordinal);
    }
}
