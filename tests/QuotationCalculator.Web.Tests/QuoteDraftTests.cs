using System.Net;
using System.Security.Claims;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages.Quotes;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Suite;
using TestContext = Xunit.TestContext;

namespace QuotationCalculator.Web.Tests;

/// <summary>The settings of the project and invoice drafts and what is sent.</summary>
public sealed class QuoteDraftBodyTests
{
    private static SuiteSettings Load(params (string Key, string Value)[] more)
    {
        var values = new Dictionary<string, string?>
        {
            ["OIDC_ISSUER"] = "https://auth.example.test/realms/suite",
            ["OIDC_CLIENT_SECRET"] = "secret",
            ["PUBLIC_URL"] = "https://quotes.example.test",
        };
        foreach (var (key, value) in more)
        {
            values[key] = value;
        }

        return SuiteSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }

    [Fact]
    public void Each_app_is_on_with_its_address_and_single_sign_on()
    {
        var on = Load(("SUITE_PROJECT_DRAFT_URL", "http://projects:8080/"), ("SUITE_INVOICE_DRAFT_URL", "http://invoices:8080"));
        Assert.Equal(("http://projects:8080", "http://invoices:8080"), (on.ProjectDraftUrl, on.InvoiceDraftUrl));
        Assert.Equal((true, true, true), (on.ProjectsEnabled, on.InvoicesEnabled, on.KeepsTokens));
        Assert.True(Load(("SUITE_PROJECT_DRAFT_URL", "http://projects:8080")).KeepsTokens);
        Assert.True(Load(("SUITE_INVOICE_DRAFT_URL", "http://invoices:8080")).KeepsTokens);
        var off = Load();
        Assert.Equal((false, false, false), (off.ProjectsEnabled, off.InvoicesEnabled, off.KeepsTokens));
        var alone = Load(("SUITE_PROJECT_DRAFT_URL", "http://projects:8080"), ("SUITE_INVOICE_DRAFT_URL", "http://invoices:8080"), ("OIDC_ISSUER", ""));
        Assert.Equal((false, false), (alone.ProjectsEnabled, alone.InvoicesEnabled));
    }

    [Fact]
    public void Timesheet_is_on_with_its_address_and_single_sign_on()
    {
        var on = Load(("SUITE_TIME_PROJECT_URL", "http://timesheet:8080/"));
        Assert.Equal(("http://timesheet:8080", true, true), (on.TimeProjectUrl, on.TimeProjectsEnabled, on.KeepsTokens));
        Assert.False(Load().TimeProjectsEnabled);
        Assert.False(Load(("SUITE_TIME_PROJECT_URL", "http://timesheet:8080"), ("OIDC_ISSUER", "")).TimeProjectsEnabled);
    }

    [Theory]
    [InlineData("SUITE_TIME_PROJECT_URL", "timesheet:8080", "SUITE_TIME_PROJECT_URL must start with")]
    [InlineData("SUITE_TIME_PROJECT_URL", "http://a.test,http://b.test", "SUITE_TIME_PROJECT_URL takes the address of one Timesheet")]
    [InlineData("SUITE_PROJECT_DRAFT_URL", "projects:8080", "SUITE_PROJECT_DRAFT_URL must start with")]
    [InlineData("SUITE_PROJECT_DRAFT_URL", "http://a.test,http://b.test", "SUITE_PROJECT_DRAFT_URL takes the address of one Project Management")]
    [InlineData("SUITE_INVOICE_DRAFT_URL", "ftp://invoices", "SUITE_INVOICE_DRAFT_URL must start with")]
    [InlineData("SUITE_INVOICE_DRAFT_URL", "http://a.test,http://b.test", "SUITE_INVOICE_DRAFT_URL takes the address of one Invoicing")]
    public void A_wrong_address_stops_the_start(string key, string value, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => Load((key, value))).Message, StringComparison.Ordinal);

    /// <summary>Costs 4 × 200 and 10 × 30, prices 4 × 250 and 10 × 55 with 10 % off, and a food row with another VAT rate.</summary>
    internal static Quotation Accepted()
    {
        var quote = TestServices.SampleQuote("Club room renovation");
        quote.Id = 42;
        quote.Number = "Q-2026-0042";
        quote.Status = QuoteStatus.Accepted;
        quote.InternalNotes = "Leave room for haggling.";
        quote.Customer = new Customer
        {
            Name = "Asunto Oy Koivurinne", BusinessId = "1234567-8", ContactPerson = "Anna Laine", Email = "anna.laine@example.com", Phone = "040 123 4567",
            Address = "Koivukuja 3\n00100 Helsinki", BillingAddress = "PL 1\n00200 Helsinki", Notes = "Pays late.", SourceApp = "customer-management", SourceRef = "customer:12",
            SourceTitle = "Asunto Oy Koivurinne", SourceUrl = "https://customers.example.test/customers/12",
        };
        quote.Lines.Add(new QuoteLine { SortOrder = 2, Kind = LineKind.Product, Description = "Opening party", Quantity = 1m, Unit = "pcs", UnitCost = 40m, Pricing = PricingMethod.FixedPrice, PricingValue = 100m, DiscountPercent = 50m, VatRatePercent = 13.5m });
        foreach (var (line, i) in quote.Lines.Select((l, i) => (l, i)))
        {
            line.RowRef = "r" + (i + 1);
        }

        quote.NetTotal = 1440m;
        return quote;
    }

    private static readonly string[] Secrets = ["cost", "margin", "profit", "markup", "haggling", "Pays late", "200", "\"30"];

    [Fact]
    public void A_project_draft_has_what_the_contract_says_and_no_costs()
    {
        var body = QuoteDrafts.ProjectBody(Accepted(), new ProjectChoice("Club room", new DateOnly(2027, 1, 4), null, ["r2", "r1"]), repeat: false, "https://quotes.example.test").ToJsonString();
        Assert.Equal(
            """{"name":"Club room","customer":{"app":"customer-management","id":"customer:12","name":"Asunto Oy Koivurinne","businessId":"1234567-8","contactPerson":"Anna Laine","email":"anna.laine@example.com","phone":"040 123 4567","address":"Koivukuja 3\n00100 Helsinki"},"startDate":"2027-01-04","endDate":null,"budget":{"amount":"1440.00","currency":"EUR"},"tasks":[{"title":"Cabinets","estimatedHours":null},{"title":"Installation","estimatedHours":"10.00"}],"notes":null,"source":{"app":"quotation-calculator","id":"quote:42","title":"Q-2026-0042 Club room renovation","url":"https://quotes.example.test/quotes/42"}}""",
            body);
        Assert.DoesNotContain(Secrets.Except(["200"]), s => body.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_project_for_timesheet_has_what_the_contract_says_and_no_contact_details()
    {
        var quote = Accepted();
        var project = new QuoteLink { App = "project-management", Ref = "project:5", Title = "Club room", Url = "https://projects.example.test/projects/5", Code = "P-2027-005" };
        Assert.Equal(
            """{"project":{"app":"project-management","id":"project:5","code":"P-2027-005","name":"Club room","url":"https://projects.example.test/projects/5"},"customer":{"app":"customer-management","id":"customer:12","name":"Asunto Oy Koivurinne","businessId":"1234567-8","url":"https://customers.example.test/customers/12"},"billable":true}""",
            QuoteDrafts.TimeProjectBody(quote, project).ToJsonString());

        // A project linked by an earlier version has no code, and internal work no customer.
        (quote.Customer, project.Code) = (null, null);
        Assert.Equal("""{"project":{"app":"project-management","id":"project:5","name":"Club room","url":"https://projects.example.test/projects/5"},"billable":false}""", QuoteDrafts.TimeProjectBody(quote, project).ToJsonString());
    }

    [Fact]
    public void A_link_to_timesheet_is_not_a_project_and_not_an_invoice()
    {
        var quote = Accepted();
        var plan = QuoteDrafts.Plan(quote, ["r2"])!;
        quote.Links.Add(new QuoteLink { App = "project-management", Ref = "project:5", Title = "Club room", Url = "https://projects.example.test/projects/5" });
        var keys = (QuoteDrafts.IdempotencyKey(quote, QuoteDrafts.Projects, []), QuoteDrafts.IdempotencyKey(quote, QuoteDrafts.Invoices, []));
        var invoice = QuoteDrafts.InvoiceBody(quote, plan, repeat: false, "https://quotes.example.test").ToJsonString();
        quote.Links.Add(new QuoteLink { App = "timesheet", Ref = "timesheet-project:8", Title = "Club room", Url = "https://timesheet.example.test/projects/8", ProjectRef = "project:5" });

        Assert.Equal(keys, (QuoteDrafts.IdempotencyKey(quote, QuoteDrafts.Projects, []), QuoteDrafts.IdempotencyKey(quote, QuoteDrafts.Invoices, [])));
        Assert.Equal(invoice, QuoteDrafts.InvoiceBody(quote, plan, repeat: false, "https://quotes.example.test").ToJsonString());
        Assert.Contains("\"id\":\"project:5\"", invoice, StringComparison.Ordinal);
        Assert.Equal("timesheet-project:8", QuoteDrafts.TimeLink(quote, quote.Links[0])!.Ref);
        Assert.Null(QuoteDrafts.TimeLink(quote, new QuoteLink { App = "project-management", Ref = "project:6" }));
    }

    [Fact]
    public void An_invoice_draft_has_the_chosen_rows_with_their_prices_and_their_share_of_the_discount_by_vat_rate()
    {
        var quote = Accepted();
        quote.Links.Add(new QuoteLink { App = "project-management", Ref = "project:5", Title = "Club room", Url = "https://projects.example.test/projects/5" });
        var plan = QuoteDrafts.Plan(quote, ["r2", "r3"])!;

        // 10 % off the whole quotation: 55.00 of the 550.00 at 24 % and 5.00 of the 50.00 at 13.5 %.
        Assert.Equal((540m, 124.88m, 664.88m), (plan.Net, plan.Vat, plan.Total));
        var body = JsonSerializer.SerializeToElement(QuoteDrafts.InvoiceBody(quote, plan, repeat: false, "https://quotes.example.test"));
        Assert.Equal(["title", "reference", "customer", "currency", "pricesIncludeVat", "rows", "project", "source"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("PL 1\n00200 Helsinki", body.GetProperty("customer").GetProperty("billingAddress").GetString());
        var rows = body.GetProperty("rows").EnumerateArray().Select(r => r.GetRawText()).ToList();
        Assert.Equal("""{"id":"row:r2","name":"Installation","description":"","quantity":"10","unit":"h","unitPrice":"55","discountPercent":"0","vatRate":"24"}""", rows[0]);
        Assert.Equal("""{"id":"row:r3","name":"Opening party","description":"","quantity":"1","unit":"pcs","unitPrice":"100","discountPercent":"50","vatRate":"13.5"}""", rows[1]);
        Assert.Matches("""^\{"id":"discount:24:[0-9a-f]{16}","name":"Discount","description":"","quantity":"1","unit":"","unitPrice":"-55","discountPercent":"0","vatRate":"24"\}$""", rows[2]);
        Assert.Matches("""^\{"id":"discount:13.5:[0-9a-f]{16}",.*"unitPrice":"-5",.*"vatRate":"13.5"\}$""", rows[3]);
        Assert.Equal("""{"app":"project-management","id":"project:5","title":"Club room","url":"https://projects.example.test/projects/5"}""", body.GetProperty("project").GetRawText());
        Assert.Equal("quote:42", body.GetProperty("source").GetProperty("id").GetString());
        Assert.DoesNotContain(Secrets.Except(["200"]), s => body.GetRawText().Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(DiscountType.None, 0)]
    [InlineData(DiscountType.Percent, 7.5)]
    [InlineData(DiscountType.Amount, 100.01)]
    public void All_rows_together_make_the_total_of_the_quotation(DiscountType type, double value)
    {
        var quote = Accepted();
        (quote.DiscountType, quote.DiscountValue) = (type, (decimal)value);
        var (result, _) = QuoteMapper.TryCalculate(quote);
        var plan = QuoteDrafts.Plan(quote, [.. quote.Lines.Select(l => l.RowRef)])!;
        Assert.Equal((result!.NetTotal, result.TotalIncludingVat), (plan.Net, plan.Total));

        // The rows alone give the same, as Invoicing counts them.
        Assert.Equal(result.NetTotal, plan.Rows.Sum(r => Math.Round(r.Quantity * r.UnitPrice, 2) - Math.Round(Math.Round(r.Quantity * r.UnitPrice, 2) * r.DiscountPercent / 100m, 2)));

        // Two invoices of a part each add up to the whole.
        Assert.Equal(result.NetTotal, QuoteDrafts.Plan(quote, ["r1"])!.Net + QuoteDrafts.Plan(quote, ["r2", "r3"])!.Net);
    }

    [Fact]
    public void A_customer_typed_here_is_told_as_the_customer_here_and_long_text_goes_to_the_description()
    {
        var quote = Accepted();
        (quote.Customer!.Id, quote.Customer.SourceApp, quote.Customer.SourceRef) = (7, null, null);
        quote.Customer.BillingAddress = string.Empty;
        quote.Lines[0].Description = new string('a', 201);
        var body = JsonSerializer.SerializeToElement(QuoteDrafts.InvoiceBody(quote, QuoteDrafts.Plan(quote, ["r1"])!, repeat: true, "https://quotes.example.test"));
        Assert.Equal(["app", "id", "name", "businessId", "contactPerson", "email", "phone", "address"], body.GetProperty("customer").EnumerateObject().Select(p => p.Name));
        Assert.Equal(("quotation-calculator", "customer:7"), (body.GetProperty("customer").GetProperty("app").GetString(), body.GetProperty("customer").GetProperty("id").GetString()));
        Assert.Equal("customer:7", QuoteDrafts.ProjectBody(quote, new ProjectChoice("x", null, null, []), repeat: false, "https://quotes.example.test")["customer"]!["id"]!.GetValue<string>());
        Assert.Equal((200, 201), (body.GetProperty("rows")[0].GetProperty("name").GetString()!.Length, body.GetProperty("rows")[0].GetProperty("description").GetString()!.Length));
        Assert.True(body.GetProperty("repeat").GetBoolean());

        quote.Customer = null;
        Assert.False(QuoteDrafts.ProjectBody(quote, new ProjectChoice("x", null, null, []), repeat: false, "https://quotes.example.test").ContainsKey("customer"));
    }

    [Theory]
    [InlineData("h", 7.5, "7.5")]
    [InlineData(" H. ", 1, "1")]
    [InlineData("tuntia", 2, "2")]
    [InlineData("pcs", 2, null)]
    [InlineData("h", 100001, null)]
    public void Hours_come_from_a_row_sold_by_the_hour(string unit, double quantity, string? hours) =>
        Assert.Equal(hours, QuoteDrafts.Hours(new QuoteLine { Unit = unit, Quantity = (decimal)quantity }) is { } h ? Formatter.Invariant(h) : null);

    [Fact]
    public void The_key_is_the_same_for_the_same_request_and_another_for_another()
    {
        var quote = Accepted();
        string Key(params string[] rows) => QuoteDrafts.IdempotencyKey(quote, "invoicing", QuoteDrafts.InvoiceBody(quote, QuoteDrafts.Plan(quote, rows)!, repeat: false, "https://quotes.example.test"));
        var first = Key("r1");
        Assert.Matches("^quotation-calculator:quote:42:invoice:1:[0-9a-f]{16}$", first);
        Assert.True(first.Length <= 80);
        Assert.Equal(first, Key("r1"));
        Assert.NotEqual(first, Key("r2"));
        quote.Links.Add(new QuoteLink { App = "invoicing", Ref = "invoice:1", Title = "x", Url = "https://invoices.example.test/invoices/1" });
        Assert.StartsWith("quotation-calculator:quote:42:invoice:2:", Key("r1"), StringComparison.Ordinal);
        Assert.StartsWith("quotation-calculator:quote:42:project:1:", QuoteDrafts.IdempotencyKey(quote, "project-management", []), StringComparison.Ordinal);
    }
}

/// <summary>"Project" and "Invoices" in the quotation editor, against a real database and fake apps.</summary>
public sealed class QuoteDraftPageTests : BunitContext
{
    private readonly TestServices s = new();
    private readonly CultureScope culture = new("en-GB");
    private readonly FakeSuite suite = new();
    private readonly SuiteTokenStore tokens;
    private readonly string session;
    private SuiteSettings settings = Settings();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SuiteSettings Settings(string timesheet = "") => new()
    {
        Issuer = "https://auth.example.test/realms/suite", PublicUrl = "https://quotes.example.test",
        ProjectDraftUrl = FakeSuite.Address(FakeSuite.Projects), InvoiceDraftUrl = FakeSuite.Address(FakeSuite.Invoices), TimeProjectUrl = timesheet,
    };

    public QuoteDraftPageTests()
    {
        var auth = AddAuthorization();
        Configure(this, s, suite, () => settings);
        suite.Hosts[FakeSuite.Projects] = FakeSuite.Drafts("project", "https://projects.example.test/projects");
        suite.Hosts[FakeSuite.Invoices] = FakeSuite.Drafts("invoice", "https://invoices.example.test/invoices");
        tokens = Services.GetRequiredService<SuiteTokenStore>();
        session = tokens.Add(1, new SuiteTokenSet { AccessToken = "token-1", AccessTokenExpiresAt = s.Clock.GetUtcNow().AddHours(1) });
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(SuiteTokenStore.SessionClaim, session));
    }

    private static void Configure(BunitContext context, TestServices s, FakeSuite suite, Func<SuiteSettings> settings)
    {
        context.Services.AddSingleton<Localizer>();
        context.Services.AddSingleton(s.Settings);
        context.Services.AddSingleton(s.Customers);
        context.Services.AddSingleton(s.Quotes);
        context.Services.AddSingleton(s.DbFactory);
        context.Services.AddSingleton<TimeProvider>(s.Clock);
        context.Services.AddTransient(_ => settings());
        context.Services.AddLogging();
        context.Services.AddOptions();
        context.Services.AddSingleton<SuiteTokenStore>();
        context.Services.AddHttpClient(PriceListCatalog.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => suite);
        context.Services.AddScoped<SuiteDraftSender>();
        context.Services.AddScoped<QuoteDrafts>();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        suite.Dispose();
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private async Task<int> SaveAsync(QuoteStatus status = QuoteStatus.Accepted, bool withCustomer = true)
    {
        int? customerId = null;
        if (withCustomer)
        {
            var customer = await s.Customers.SaveAsync(new Customer { Name = "Asunto Oy Koivurinne", BusinessId = "1234567-8", Address = "Koivukuja 3", Language = "en" }, Ct);
            customerId = customer.Value!.Id;
        }

        var quote = TestServices.SampleQuote("Club room renovation");
        (quote.Status, quote.CustomerId) = (status, customerId);
        var saved = await s.Quotes.SaveAsync(quote, null, Ct);
        Assert.True(saved.Succeeded);
        return saved.Value;
    }

    private IRenderedComponent<QuoteEditor> Open(int id)
    {
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));
        cut.WaitForElement("#l0-desc");
        return cut;
    }

    private static IElement Button(IRenderedComponent<QuoteEditor> cut, string scope, string text) =>
        cut.FindAll(scope + " button").Single(b => b.TextContent.Trim() == text);

    private static Task OpenFormAsync(IRenderedComponent<QuoteEditor> cut, string app) => cut.Find($"[data-links={app}] button[aria-expanded]").ClickAsync(new());

    private Task<Quotation?> StoredAsync(int id) => s.Quotes.GetAsync(id, Ct);

    [Fact]
    public async Task Only_a_saved_accepted_quotation_offers_the_drafts()
    {
        var cut = Open(await SaveAsync());
        Assert.Equal(["Project", "Invoices"], cut.FindAll("[data-links] h2").Select(h => h.TextContent));
        Assert.Empty(cut.FindAll("[data-draft-form]"));
        foreach (var status in new[] { QuoteStatus.Draft, QuoteStatus.Sent, QuoteStatus.Rejected })
        {
            Assert.Empty(Open(await SaveAsync(status)).FindAll("[data-links]"));
        }

        Assert.Empty(Render<QuoteEditor>().FindAll("[data-links]"));

        // Unsaved changes are saved first, and an open form closes: it shows the saved quotation.
        await OpenFormAsync(cut, "invoicing");
        Assert.NotEmpty(cut.FindAll("[data-draft-form]"));
        cut.Find("#title").Input("Changed");
        Assert.Empty(cut.FindAll("[data-draft-form]"));
        Assert.All(cut.FindAll("[data-links] button"), b => Assert.True(b.HasAttribute("disabled")));
        Assert.Empty(suite.Requests);
    }

    [Fact]
    public async Task A_project_is_made_after_the_person_has_checked_it_and_the_quotation_links_to_it()
    {
        var id = await SaveAsync();
        var cut = Open(id);
        await OpenFormAsync(cut, "project-management");

        // The work is chosen, the goods are not; nothing has been sent.
        Assert.Equal([false, true], cut.FindAll(".draft-rows input").Select(i => i.HasAttribute("checked")));
        Assert.Contains("€1,395.00", cut.Find("[data-draft-form=project] .draft-sent").TextContent, StringComparison.Ordinal);
        Assert.Contains("never sent", cut.Find("[data-draft-form=project]").TextContent, StringComparison.Ordinal);
        Assert.Empty(suite.Requests);

        cut.Find("#project-name").Change("Club room, Koivurinne");
        cut.Find("#project-start").Change("2027-01-04");
        await Button(cut, "[data-draft-form]", "Make the project").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-links=project-management] a")));
        var request = Assert.Single(suite.Requests);
        Assert.Equal(("projects", "/api/suite/project-drafts", "token-1", "en"), (request.Host, request.Path, request.Token, request.Language));
        Assert.StartsWith($"quotation-calculator:quote:{id}:project:1:", request.Key, StringComparison.Ordinal);
        Assert.Equal(("Club room, Koivurinne", "2027-01-04", 1), (request.Body.GetProperty("name").GetString(), request.Body.GetProperty("startDate").GetString(), request.Body.GetProperty("tasks").GetArrayLength()));
        Assert.False(request.Body.TryGetProperty("repeat", out _));

        var link = cut.Find("[data-links=project-management] a");
        Assert.Equal(("https://projects.example.test/projects/5", "_blank", "noopener noreferrer"), (link.GetAttribute("href"), link.GetAttribute("target"), link.GetAttribute("rel")));
        Assert.Contains("Project made in Project Management.", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-draft-form]"));
        var stored = Assert.Single((await StoredAsync(id))!.Links);
        Assert.Equal(("project-management", "project:5", "Club room 5", s.Clock.GetUtcNow()), (stored.App, stored.Ref, stored.Title, stored.LinkedAt));

        // The invoice tells the project, and a copy of the quotation has no links.
        await OpenFormAsync(cut, "invoicing");
        await cut.Find("[data-draft-form=invoice] .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-links=invoicing] a")));
        Assert.Equal("project:5", suite.Requests.Last().Body.GetProperty("project").GetProperty("id").GetString());
        var copy = await s.Quotes.DuplicateAsync(id, null, "(copy)", Ct);
        Assert.Empty((await StoredAsync(copy.Value))!.Links);
    }

    [Fact]
    public async Task A_project_that_is_there_already_can_be_linked_or_another_made()
    {
        var id = await SaveAsync();
        suite.Hosts[FakeSuite.Projects] = r => r.Body.TryGetProperty("repeat", out _)
            ? FakeSuite.Json("""{"contract":1,"draft":{"id":"project:9","title":"Second","url":"https://projects.example.test/projects/9"}}""", HttpStatusCode.Created)
            : FakeSuite.Json("""{"error":"already_exists","message":"There is one.","existing":{"id":"project:8","title":"<b>First</b>","url":"https://projects.example.test/projects/8"}}""", HttpStatusCode.Conflict);
        var cut = Open(id);
        await OpenFormAsync(cut, "project-management");
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("There already is a project made of this quotation.", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Equal("https://projects.example.test/projects/8", cut.Find(".contract-note a").GetAttribute("href"));
        Assert.Empty(cut.FindAll(".contract-note b"));

        await Button(cut, ".contract-note", "Link to this quotation").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal("https://projects.example.test/projects/8", cut.Find("[data-links=project-management] a").GetAttribute("href")));
        Assert.Single(suite.Requests);

        await OpenFormAsync(cut, "project-management");
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForElement(".contract-note");
        await Button(cut, ".contract-note", "Make another project anyway").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("[data-links=project-management] a").Count));
        Assert.True(suite.Requests.Last().Body.GetProperty("repeat").GetBoolean());
        Assert.Equal(3, suite.Requests.Select(r => r.Key).Distinct().Count());
        Assert.Equal(["project:8", "project:9"], (await StoredAsync(id))!.Links.Select(l => l.Ref));
    }

    /// <summary>The same page with Timesheet connected too. Its links are followed by the tests below.</summary>
    private IRenderedComponent<QuoteEditor> OpenWithTimesheet(int id, Func<SuiteRequest, HttpResponseMessage>? timesheet)
    {
        settings = Settings(FakeSuite.Address(FakeSuite.Timesheet));
        if (timesheet is not null)
        {
            suite.Hosts[FakeSuite.Timesheet] = timesheet;
        }

        return Open(id);
    }

    private static async Task MakeProjectAsync(IRenderedComponent<QuoteEditor> cut, bool timesheet = true)
    {
        await OpenFormAsync(cut, "project-management");
        Assert.False(cut.Find("#project-time").HasAttribute("checked"));
        if (timesheet)
        {
            cut.Find("#project-time").Change(true);
        }

        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
    }

    private static string Row(IRenderedComponent<QuoteEditor> cut) => cut.Find("[data-links=project-management] .record-links").TextContent;

    [Fact]
    public async Task The_choice_opens_the_made_project_in_timesheet_and_the_row_links_to_it()
    {
        var id = await SaveAsync();
        var cut = OpenWithTimesheet(id, FakeSuite.TimeProjects());
        await MakeProjectAsync(cut);

        cut.WaitForAssertion(() => Assert.Equal("https://timesheet.example.test/projects/8", cut.Find("[data-time-link='project:5']").GetAttribute("href")));
        Assert.Equal(["projects", "timesheet"], suite.Requests.Select(r => r.Host));
        var request = suite.Requests.Last();
        Assert.Equal(("/api/suite/time-projects", "token-1", null, "en"), (request.Path, request.Token, request.Key, request.Language));
        Assert.StartsWith("""{"project":{"app":"project-management","id":"project:5","code":"P-2027-005","name":"Club room 5","url":"https://projects.example.test/projects/5"},"customer":{"app":"quotation-calculator","id":"customer:""", request.Text, StringComparison.Ordinal);
        Assert.Contains("Project made in Project Management and opened in Timesheet.", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-time-open], [data-time-warning]"));
        Assert.Contains("In Timesheet: Club room 5", Row(cut), StringComparison.Ordinal);
        Assert.Single(cut.FindAll("[data-links=project-management] .record-links > li"));

        // It counts as no project and no invoice: the next project and the invoice are as without it.
        Assert.Equal([("project-management", "project:5", null), ("timesheet", "timesheet-project:8", "project:5")], (await StoredAsync(id))!.Links.Select(l => (l.App, l.Ref, l.ProjectRef)));
        Assert.Empty(cut.FindAll("[data-links=invoicing] a"));
        await OpenFormAsync(cut, "invoicing");
        Assert.All(cut.FindAll("[data-draft-form=invoice] tbody input"), i => Assert.True(i.HasAttribute("checked")));
        await cut.Find("[data-draft-form=invoice] .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-links=invoicing] a")));
        Assert.Equal("project:5", suite.Requests.Last().Body.GetProperty("project").GetProperty("id").GetString());
        Assert.Contains(":invoice:1:", suite.Requests.Last().Key, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_choice_or_the_setting_nothing_goes_to_timesheet()
    {
        var id = await SaveAsync();
        var cut = Open(id);
        await OpenFormAsync(cut, "project-management");
        Assert.Empty(cut.FindAll("#project-time"));
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-links=project-management] a")));
        Assert.Empty(cut.FindAll("[data-time-open]"));
        Assert.Equal(DraftState.Unsupported, (await Services.GetRequiredService<QuoteDrafts>().OpenInTimesheetAsync(new ClaimsPrincipal(), id, "project:5", Ct)).State);
        Assert.Equal(["projects"], suite.Requests.Select(r => r.Host));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "{}", "Only an administrator of Timesheet can open projects there. They can take this project from Project Management.")]
    [InlineData(HttpStatusCode.Unauthorized, "{}", "Only an administrator of Timesheet can open projects there.")]
    [InlineData(HttpStatusCode.NotFound, "{}", "This version of Timesheet does not take projects from other apps.")]
    [InlineData(HttpStatusCode.InternalServerError, "{}", "Timesheet is not reachable right now. Try again in a moment")]
    [InlineData(HttpStatusCode.OK, "not json", "Timesheet is not reachable right now.")]
    [InlineData(HttpStatusCode.Created, """{"contract":1,"draft":{"id":"timesheet-project:1","url":"https://timesheet.example.test/1"}}""", "Timesheet is not reachable right now.")]
    [InlineData(HttpStatusCode.Created, """{"contract":1,"project":{"id":"timesheet-project:1","url":"javascript:alert(1)"}}""", "Timesheet is not reachable right now.")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"validation","message":"The code is <b>odd</b>."}""", "Timesheet did not accept the project. An administrator of Timesheet can take it from Project Management. The code is <b>odd</b>.")]
    [InlineData(HttpStatusCode.Conflict, "{}", "Timesheet did not accept the project.")]
    public async Task The_project_stays_made_and_linked_when_timesheet_does_not_take_it(HttpStatusCode status, string body, string text)
    {
        var id = await SaveAsync();
        var cut = OpenWithTimesheet(id, _ => FakeSuite.Json(body, status));
        await MakeProjectAsync(cut);

        cut.WaitForAssertion(() => Assert.Contains("The project was not opened in Timesheet. " + text, cut.Find("[data-time-warning]").TextContent, StringComparison.Ordinal));
        Assert.Contains(text, cut.Find("[role=status].visually-hidden").TextContent, StringComparison.Ordinal);
        Assert.Contains("Project made in Project Management.", cut.Find(".alert-success").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-draft-form], [data-time-warning] b, [data-time-link]"));
        Assert.Equal("https://projects.example.test/projects/5", cut.Find("[data-links=project-management] a").GetAttribute("href"));
        Assert.Equal("project:5", Assert.Single((await StoredAsync(id))!.Links).Ref);
        Assert.NotEmpty(cut.FindAll("[data-time-open='project:5']"));

        // The warning belongs to that message only.
        cut.Find("#title").Input("Changed");
        Assert.Empty(cut.FindAll("[data-time-warning]"));
    }

    [Fact]
    public async Task A_project_can_be_opened_in_timesheet_later_from_its_row()
    {
        var id = await SaveAsync();
        var cut = OpenWithTimesheet(id, null);
        await MakeProjectAsync(cut, timesheet: false);
        cut.WaitForElement("[data-time-open]");
        Assert.Empty(cut.FindAll("[data-time-warning]"));
        Assert.Single(suite.Requests);

        await cut.Find("[data-time-open]").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("Timesheet is not reachable right now.", cut.Find("[data-links=project-management] .contract-note").TextContent, StringComparison.Ordinal));

        // Timesheet took the project, but the answer did not come in time. Trying again gives the same one.
        var timesheet = FakeSuite.TimeProjects();
        suite.Hosts[FakeSuite.Timesheet] = r =>
        {
            timesheet(r).Dispose();
            throw new TaskCanceledException();
        };
        await cut.Find("[data-links=project-management] .contract-note button").ClickAsync(new());
        cut.WaitForElement(".contract-note");
        suite.Hosts[FakeSuite.Timesheet] = timesheet;
        await cut.Find("[data-links=project-management] .contract-note button").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal("https://timesheet.example.test/projects/8", cut.Find("[data-time-link]").GetAttribute("href")));
        Assert.Contains("Project opened in Timesheet.", cut.Find(".alert-success").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll(".contract-note, [data-time-open]"));
        Assert.Equal(4, suite.Requests.Count);
        Assert.Equal("P-2027-005", suite.Requests.Last().Body.GetProperty("project").GetProperty("code").GetString());
        Assert.Equal(2, (await StoredAsync(id))!.Links.Count);
    }

    [Fact]
    public async Task Each_project_of_a_quotation_has_its_own_project_in_timesheet()
    {
        var id = await SaveAsync();
        var cut = OpenWithTimesheet(id, FakeSuite.TimeProjects());
        await MakeProjectAsync(cut);
        cut.WaitForElement("[data-time-link='project:5']");
        await MakeProjectAsync(cut, timesheet: false);
        cut.WaitForElement("[data-time-open='project:6']");
        Assert.Contains(":project:2:", suite.Requests.Last().Key, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-time-open='project:5'], [data-time-link='project:6']"));

        await cut.Find("[data-time-open='project:6']").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal(
            ["https://timesheet.example.test/projects/8", "https://timesheet.example.test/projects/9"],
            cut.FindAll("[data-time-link]").Select(a => a.GetAttribute("href"))));
        Assert.Equal(["project:5", "project:6"], (await StoredAsync(id))!.Links.Where(l => l.App == "timesheet").Select(l => l.ProjectRef));

        // An invoice is for the latest project, and not for the one in Timesheet.
        await OpenFormAsync(cut, "invoicing");
        await cut.Find("[data-draft-form=invoice] .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-links=invoicing] a")));
        Assert.Equal("project:6", suite.Requests.Last().Body.GetProperty("project").GetProperty("id").GetString());
    }

    [Fact]
    public async Task A_project_that_was_there_already_is_linked_and_opened_in_timesheet()
    {
        var id = await SaveAsync();
        suite.Hosts[FakeSuite.Projects] = _ => FakeSuite.Json("""{"error":"already_exists","existing":{"id":"project:8","title":"First","url":"https://projects.example.test/projects/8"}}""", HttpStatusCode.Conflict);
        var cut = OpenWithTimesheet(id, FakeSuite.TimeProjects());
        await MakeProjectAsync(cut);
        cut.WaitForElement(".contract-note");
        Assert.Single(suite.Requests);
        await Button(cut, ".contract-note", "Link to this quotation").ClickAsync(new());
        cut.WaitForElement("[data-time-link='project:8']");
        Assert.Equal("""{"app":"project-management","id":"project:8","name":"First","url":"https://projects.example.test/projects/8"}""", suite.Requests.Last().Body.GetProperty("project").GetRawText());
    }

    [Fact]
    public async Task Opening_later_needs_a_saved_accepted_quotation_that_has_the_project_and_a_sign_in()
    {
        var id = await SaveAsync();
        var cut = OpenWithTimesheet(id, FakeSuite.TimeProjects());
        await MakeProjectAsync(cut, timesheet: false);
        cut.WaitForElement("[data-time-open]");
        var drafts = Services.GetRequiredService<QuoteDrafts>();
        Assert.Equal(DraftState.Changed, (await drafts.OpenInTimesheetAsync(new ClaimsPrincipal(), id, "project:99", Ct)).State);

        cut.Find("#title").Input("Changed");
        Assert.True(cut.Find("[data-time-open]").HasAttribute("disabled"));
        var saved = (await StoredAsync(id))!;
        saved.Status = QuoteStatus.Sent;
        Assert.True((await s.Quotes.SaveAsync(saved, null, Ct)).Succeeded);
        Assert.Equal(DraftState.NotAccepted, (await drafts.OpenInTimesheetAsync(new ClaimsPrincipal(), id, "project:5", Ct)).State);
        cut = Open(id);
        Assert.NotEmpty(cut.FindAll("[data-links=project-management] a"));
        Assert.Empty(cut.FindAll("[data-time-open]"));

        saved = (await StoredAsync(id))!;
        saved.Status = QuoteStatus.Accepted;
        Assert.True((await s.Quotes.SaveAsync(saved, null, Ct)).Succeeded);
        tokens.Remove(session);
        cut = Open(id);
        await cut.Find("[data-time-open]").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.StartsWith("/auth/oidc/login?next=", cut.Find(".contract-note a").GetAttribute("href"), StringComparison.Ordinal));
        Assert.DoesNotContain(suite.Requests, r => r.Host == "timesheet");
    }

    [Fact]
    public async Task The_person_chooses_the_rows_of_an_invoice_and_the_sent_ones_are_not_chosen_again()
    {
        var id = await SaveAsync();
        var rows = (await StoredAsync(id))!.Lines.Select(l => l.RowRef).ToList();
        var cut = Open(id);
        await OpenFormAsync(cut, "invoicing");
        Assert.Contains("€1,729.80", cut.Find("[data-draft-form=invoice] .draft-sent").TextContent, StringComparison.Ordinal);
        cut.FindAll("[data-draft-form=invoice] tbody input")[1].Change(false);

        // 1 000.00 less 10 %, and 24 % of VAT.
        Assert.Contains("€900.00", cut.Find("[data-draft-form=invoice] .draft-sent").TextContent, StringComparison.Ordinal);
        Assert.Contains("€1,116.00", cut.Find("[data-draft-form=invoice] .draft-sent").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("€200.00", cut.Find("[data-draft-form=invoice]").TextContent, StringComparison.Ordinal);
        Assert.Empty(suite.Requests);
        await Button(cut, "[data-draft-form]", "Make a draft of 1 rows").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Equal("https://invoices.example.test/invoices/5", cut.Find("[data-links=invoicing] a").GetAttribute("href")));
        var sent = Assert.Single(suite.Requests).Body.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToList();
        Assert.Equal("row:" + rows[0], sent[0]);
        Assert.StartsWith("discount:24:", sent[1], StringComparison.Ordinal);
        Assert.Equal([rows[0]], Assert.Single((await StoredAsync(id))!.Links).Rows);

        // Saving gives the rows new database ids but not a new id of their own.
        cut.Find("#title").Input("Club room renovation, phase 1");
        cut.FindAll("button").Single(b => b.TextContent == "Save").Click();
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-links=invoicing] button").HasAttribute("disabled")));
        Assert.Equal(rows, (await StoredAsync(id))!.Lines.Select(l => l.RowRef));
        await OpenFormAsync(cut, "invoicing");
        Assert.Equal([false, true], cut.FindAll("[data-draft-form=invoice] tbody input").Select(i => i.HasAttribute("checked")));
        Assert.Contains("Sent to an invoice draft on 15 Mar 2026", cut.Find("[data-draft-form=invoice] tbody").TextContent, StringComparison.Ordinal);

        cut.FindAll("[data-draft-form=invoice] tbody input")[1].Change(false);
        Assert.Contains("Choose at least one row.", cut.Find("[data-draft-form=invoice]").TextContent, StringComparison.Ordinal);
        Assert.True(cut.Find("[data-draft-form=invoice] .button-row .primary").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Rows_that_are_invoiced_already_need_a_second_decision()
    {
        var id = await SaveAsync();
        var row = (await StoredAsync(id))!.Lines[1].RowRef;
        var conflict = JsonSerializer.Serialize(new
        {
            error = "already_invoiced",
            rows = new[] { "row:" + row, "discount:24:0123456789abcdef", "bad id" },
            existing = new object[]
            {
                new { id = "invoice:3", title = "INV-2026-003 Club room", status = "issued", url = "https://invoices.example.test/invoices/3" },
                new { id = "invoice:4", title = "x", status = "draft", url = "javascript:alert(1)" },
            },
        });
        var drafts = suite.Hosts[FakeSuite.Invoices];
        suite.Hosts[FakeSuite.Invoices] = r => r.Body.TryGetProperty("repeat", out _) ? drafts(r) : FakeSuite.Json(conflict, HttpStatusCode.Conflict);
        var cut = Open(id);
        await OpenFormAsync(cut, "invoicing");
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains("Some of the rows are on an invoice already.", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Equal("Installation", cut.Find(".contract-note ul:not(.record-links) li").TextContent);
        Assert.Equal("https://invoices.example.test/invoices/3", Assert.Single(cut.FindAll(".contract-note a")).GetAttribute("href"));
        Assert.Empty((await StoredAsync(id))!.Links);

        await Button(cut, ".contract-note", "Make the draft anyway").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-links=invoicing] a")));
        Assert.Equal(2, suite.Requests.Select(r => r.Key).Distinct().Count());
    }

    [Fact]
    public async Task When_the_other_app_is_down_nothing_is_lost_and_trying_again_uses_the_same_key()
    {
        var id = await SaveAsync();
        var drafts = suite.Hosts[FakeSuite.Invoices];
        suite.Hosts.Remove(FakeSuite.Invoices);
        var cut = Open(id);
        await OpenFormAsync(cut, "invoicing");
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("Invoicing is not reachable right now. Nothing was lost", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));

        // The draft was made, but the answer did not come in time.
        suite.Hosts[FakeSuite.Invoices] = r =>
        {
            drafts(r).Dispose();
            throw new TaskCanceledException();
        };
        await cut.Find(".contract-note button").ClickAsync(new());
        cut.WaitForElement(".contract-note");
        Assert.Empty((await StoredAsync(id))!.Links);

        suite.Hosts[FakeSuite.Invoices] = drafts;
        await cut.Find(".contract-note button").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal("https://invoices.example.test/invoices/5", cut.Find("[data-links=invoicing] a").GetAttribute("href")));
        Assert.Equal(3, suite.Requests.Count);
        Assert.Single(suite.Requests.Select(r => r.Key).Distinct());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "{}", "You may not make invoices in Invoicing. Ask your administrator.")]
    [InlineData(HttpStatusCode.Unauthorized, "{}", "You may not make invoices in Invoicing.")]
    [InlineData(HttpStatusCode.NotFound, "{}", "This version of Invoicing does not take invoice drafts from other apps.")]
    [InlineData(HttpStatusCode.InternalServerError, "{}", "Invoicing is not reachable right now.")]
    [InlineData(HttpStatusCode.Found, "{}", "Invoicing is not reachable right now.")]
    [InlineData(HttpStatusCode.OK, "not json", "Invoicing is not reachable right now.")]
    [InlineData(HttpStatusCode.OK, "[]", "Invoicing is not reachable right now.")]
    [InlineData(HttpStatusCode.Created, """{"contract":2,"draft":{"id":"invoice:1","url":"https://invoices.example.test/1"}}""", "Invoicing is not reachable right now.")]
    [InlineData(HttpStatusCode.Created, """{"contract":1,"draft":{"id":"invoice:1","url":"javascript:alert(1)"}}""", "Invoicing is not reachable right now.")]
    [InlineData(HttpStatusCode.Created, """{"contract":1,"draft":{"id":"invoice 1","url":"https://invoices.example.test/1"}}""", "Invoicing is not reachable right now.")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"validation","message":"Some details are not valid.","issues":[{"path":"currency","message":"The currency must be <b>EUR</b>."}]}""", "Invoicing did not accept the invoice draft.Some details are not valid. The currency must be <b>EUR</b>.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, """{"error":"idempotency_key_reused","message":"The key was used."}""", "Invoicing did not accept the invoice draft.The key was used.")]
    [InlineData(HttpStatusCode.Conflict, "broken", "You may not see it in the other app.")]
    public async Task Other_answers_say_what_to_do_and_link_nothing(HttpStatusCode status, string body, string text)
    {
        var id = await SaveAsync();
        suite.Hosts[FakeSuite.Invoices] = _ => FakeSuite.Json(body, status);
        var cut = Open(id);
        await OpenFormAsync(cut, "invoicing");
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains(text, string.Concat(cut.FindAll(".contract-note p").Select(p => p.TextContent)), StringComparison.Ordinal));
        Assert.Empty(cut.FindAll(".contract-note b"));
        Assert.DoesNotContain("javascript:", cut.Markup, StringComparison.Ordinal);
        Assert.Empty((await StoredAsync(id))!.Links);
    }

    [Fact]
    public async Task An_answer_that_is_too_large_is_not_read()
    {
        var id = await SaveAsync();
        suite.Hosts[FakeSuite.Projects] = _ => FakeSuite.Json($$"""{"contract":1,"x":"{{new string('x', 70_000)}}","draft":{"id":"project:1","url":"https://projects.example.test/1"} }""", HttpStatusCode.Created);
        var cut = Open(id);
        await OpenFormAsync(cut, "project-management");
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("Project Management is not reachable right now.", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Empty((await StoredAsync(id))!.Links);
    }

    [Fact]
    public async Task A_quotation_that_somebody_saved_after_the_person_opened_it_is_not_sent()
    {
        var id = await SaveAsync();
        var cut = Open(id);
        await OpenFormAsync(cut, "invoicing");
        var other = (await StoredAsync(id))!;
        other.Lines[0].PricingValue = 50m;
        Assert.True((await s.Quotes.SaveAsync(other, null, Ct)).Succeeded);
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("The quotation has been changed after you opened it.", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Empty(suite.Requests);

        await Button(cut, ".contract-note", "Reload").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("€300.00", cut.Find("[data-draft-form=invoice] tbody").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_invoice_needs_a_customer_and_a_project_sensible_choices()
    {
        var cut = Open(await SaveAsync(withCustomer: false));
        await OpenFormAsync(cut, "invoicing");
        Assert.Contains("An invoice needs a customer.", cut.Find("[data-draft-form=invoice]").TextContent, StringComparison.Ordinal);
        Assert.True(cut.Find(".draft-form .button-row .primary").HasAttribute("disabled"));

        await OpenFormAsync(cut, "project-management");
        cut.Find("#project-start").Change("2027-03-01");
        cut.Find("#project-end").Change("2027-02-28");
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Contains("an end that is not before the start", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Empty(suite.Requests);
    }

    [Fact]
    public async Task A_session_without_tokens_asks_to_sign_in_again()
    {
        var cut = Open(await SaveAsync());
        tokens.Remove(session);
        await OpenFormAsync(cut, "invoicing");
        await cut.Find(".draft-form .button-row .primary").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.StartsWith("/auth/oidc/login?next=", cut.Find(".contract-note a").GetAttribute("href"), StringComparison.Ordinal));
        Assert.Empty(suite.Requests);
    }

    [Fact]
    public async Task Without_the_settings_there_is_no_button_but_the_links_stay()
    {
        await using var alone = new BunitContext();
        using var handler = new FakeSuite();
        alone.AddAuthorization().SetAuthorized("Aino");
        Configure(alone, s, handler, () => new SuiteSettings());
        var plain = await SaveAsync();
        var linked = await SaveAsync(withCustomer: false);
        await alone.Services.GetRequiredService<QuoteDrafts>().LinkAsync(linked, "invoicing", new DraftRecord("invoice:3", "", "https://invoices.example.test/invoices/3"), [], Ct);

        var cut = alone.Render<QuoteEditor>(p => p.Add(x => x.Id, plain));
        cut.WaitForElement("#l0-desc");
        Assert.Empty(cut.FindAll("[data-links]"));
        cut = alone.Render<QuoteEditor>(p => p.Add(x => x.Id, linked));
        cut.WaitForElement("#l0-desc");
        Assert.StartsWith("Club room renovation", cut.Find("[data-links=invoicing] a").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-links] button"));

        var drafts = alone.Services.GetRequiredService<QuoteDrafts>();
        var quote = (await StoredAsync(plain))!;
        Assert.Equal(DraftState.Unsupported, (await drafts.MakeProjectAsync(new ClaimsPrincipal(), plain, quote.ConcurrencyStamp, new ProjectChoice("x", null, null, []), false, Ct)).State);
        Assert.Equal(DraftState.Unsupported, (await drafts.MakeInvoiceAsync(new ClaimsPrincipal(), plain, quote.ConcurrencyStamp, [quote.Lines[0].RowRef], false, Ct)).State);
        Assert.Empty(handler.Requests);
    }
}

/// <summary>What is stored: the ids of the rows and the links.</summary>
public sealed class QuoteLinkStorageTests : IAsyncLifetime
{
    private readonly TestServices s = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => s.DisposeAsync();

    [Fact]
    public async Task A_row_keeps_its_id_and_a_copy_of_it_gets_another()
    {
        var id = (await s.Quotes.SaveAsync(TestServices.SampleQuote(), null, Ct)).Value;
        var quote = (await s.Quotes.GetAsync(id, Ct))!;
        var refs = quote.Lines.Select(l => l.RowRef).ToList();
        Assert.Equal(2, refs.Distinct().Count());
        Assert.All(refs, r => Assert.True(QuoteLinks.ValidRow(r)));
        quote.Lines.Reverse();
        await s.Quotes.SaveAsync(quote, null, Ct);
        Assert.Equal(Enumerable.Reverse(refs), (await s.Quotes.GetAsync(id, Ct))!.Lines.Select(l => l.RowRef));

        var copy = (await s.Quotes.DuplicateAsync(id, null, "(copy)", Ct)).Value;
        Assert.Empty((await s.Quotes.GetAsync(copy, Ct))!.Lines.Select(l => l.RowRef).Intersect(refs));
    }

    [Fact]
    public async Task Saving_keeps_the_links_and_deleting_the_quotation_removes_them()
    {
        var id = (await s.Quotes.SaveAsync(TestServices.SampleQuote(), null, Ct)).Value;
        await using var db = await s.DbFactory.CreateDbContextAsync(Ct);
        db.QuoteLinks.Add(new QuoteLink { QuotationId = id, App = "invoicing", Ref = "invoice:1", Title = "x", Url = "https://invoices.example.test/1", LinkedAt = s.Clock.GetUtcNow(), Rows = ["a", "b"] });
        await db.SaveChangesAsync(Ct);
        await s.Quotes.SaveAsync((await s.Quotes.GetAsync(id, Ct))!, null, Ct);
        Assert.Equal(["a", "b"], Assert.Single((await s.Quotes.GetAsync(id, Ct))!.Links).Rows);
        await s.Quotes.DeleteAsync(id, Ct);
        Assert.Equal(0, await db.QuoteLinks.CountAsync(Ct));
    }
}
