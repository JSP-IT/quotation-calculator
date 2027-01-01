using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

/// <summary>An app of its own with single sign-on only and no sample data, as a fresh suite installation has.</summary>
internal sealed class SuiteApp : IAsyncDisposable
{
    public const string Admin = "export-admin";

    public SuiteApp(FakeOidcProvider? provider = null)
    {
        Provider = provider ?? new FakeOidcProvider();
        App = new AppFactory { SeedDemoData = false, Provider = Provider, Settings = FakeOidcProvider.Settings(localLogin: false) };
    }

    public FakeOidcProvider Provider { get; }

    public AppFactory App { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public string Token(string subject = Admin, string role = "admin", string? email = null) =>
        Provider.Sign(FakeOidcProvider.Person(subject, email ?? subject + "@example.com", role));

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token = null, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? Token());
        return await App.Client().SendAsync(request, Ct);
    }

    public async Task<string> ExportAsync()
    {
        var response = await SendAsync(HttpMethod.Get, SuiteExport.ExportPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        return await response.Content.ReadAsStringAsync(Ct);
    }

    public async Task<JsonElement> StatusAsync()
    {
        var response = await SendAsync(HttpMethod.Get, SuiteExport.ImportPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    public async Task<HttpResponseMessage> ImportAsync(JsonNode document, string exportId = "8d0f6c1e-4a51-4c11-9d2b-5d1f3c9e7a10", JsonArray? urlRewrites = null)
    {
        var body = new JsonObject
        {
            ["contract"] = 1,
            ["exportId"] = exportId,
            ["document"] = document.DeepClone(),
            ["urlRewrites"] = urlRewrites ?? [],
        };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return await SendAsync(HttpMethod.Post, SuiteExport.ImportPath, content: content);
    }

    public async Task<HttpStatusCode> DemoAsync(HttpMethod method)
    {
        var response = await SendAsync(method, SuiteDemo.Path + (method == HttpMethod.Post ? "?tz=Europe/Helsinki" : string.Empty));
        return response.StatusCode;
    }

    public T Service<T>()
        where T : notnull => App.Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    public AppDbContext Db() => App.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Provider.Dispose();
    }
}

public sealed class SuiteExportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A tiny "PNG": the signature is all the app checks.</summary>
    private static readonly byte[] Logo = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8];

    private static JsonNode WithoutExportedAt(string json)
    {
        var node = JsonNode.Parse(json)!;
        node.AsObject().Remove("exportedAt");
        return node;
    }

    /// <summary>
    /// Fills an app with varied data of its own: settings with a logo, VAT rates, customers (one deleted, for a gap in
    /// the ids), people (one deactivated) and quotations of every status with rows and scenarios, plus the suite's demo
    /// data and a real quotation for a demo customer by a demo user.
    /// </summary>
    private static async Task FillAsync(SuiteApp source)
    {
        Assert.Equal(HttpStatusCode.OK, await source.DemoAsync(HttpMethod.Post));
        var settings = source.Service<SettingsService>();
        var input = await settings.GetAsync(Ct);
        input.CompanyName = "Remonttipalvelu Esimerkki Oy";
        input.BusinessId = "1234567-8";
        input.Address = "Teollisuustie 1\n00100 Helsinki";
        input.AccentColor = "#336699";
        input.DefaultTerms = "14 days net.";
        input.PdfFooter = "Thank you!";
        input.TargetMarginPercent = 30m;
        Assert.True((await settings.SaveAsync(input, Ct)).Succeeded);
        Assert.True((await settings.SetLogoAsync(Logo, Ct)).Succeeded);
        Assert.True((await settings.SaveVatRateAsync(new VatRate { Name = "General", RatePercent = 25.5m, IsDefault = true }, Ct)).Succeeded);
        Assert.True((await settings.SaveVatRateAsync(new VatRate { Name = "Food", RatePercent = 14m, IsActive = false }, Ct)).Succeeded);

        var users = source.Service<UserService>();
        var anna = (await users.CreateAsync(new UserInput("anna@example.com", "Anna Laine", UserRole.User, "a long enough password"), Ct)).Value!;
        var olli = (await users.CreateAsync(new UserInput("olli@example.com", "Olli Leppänen", UserRole.Admin, "a long enough password"), Ct)).Value!;
        Assert.True((await users.SetActiveAsync(olli.Id, false, Ct)).Succeeded);

        var customers = source.Service<CustomerService>();
        var first = (await customers.SaveAsync(new Customer { Name = "Asunto Oy Esimerkki", Email = "board@example.com", Language = "fi", Notes = "Board meets monthly." }, Ct)).Value!;
        var gone = (await customers.SaveAsync(new Customer { Name = "Removed Ltd", Language = "en" }, Ct)).Value!;
        Assert.True((await customers.DeleteAsync(gone.Id, Ct)).Succeeded);
        // The details of the second customer were copied from a partner in Contract Reminder.
        var second = (await customers.SaveAsync(new Customer
        {
            Name = "Café Kulma",
            ContactPerson = "Sari",
            Language = "en",
            SourceApp = "contract-reminder",
            SourceTitle = "Café Kulma",
            SourceUrl = "https://contracts.old.example/partners/3",
        }, Ct)).Value!;
        await using (var setup = source.Db())
        {
            // The first one from Customer Management, with the id of its record there.
            await setup.Customers.Where(c => c.Id == first.Id).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.BillingAddress, "PL 1\n00100 Helsinki")
                .SetProperty(c => c.SourceApp, "customer-management")
                .SetProperty(c => c.SourceRef, "customer:12")
                .SetProperty(c => c.SourceTitle, "Asunto Oy Esimerkki")
                .SetProperty(c => c.SourceUrl, "https://customers.old.example/customers/12"), Ct);
        }

        var quotes = source.Service<QuoteService>();
        await using var db = source.Db();
        var admin = await db.Users.SingleAsync(u => u.OidcSubject == SuiteApp.Admin, Ct);
        async Task<int> Save(string title, int? customer, QuoteStatus status, int? by, Action<Quotation>? change = null)
        {
            var quote = TestServices.SampleQuote(title);
            quote.CustomerId = customer;
            quote.Status = status;
            change?.Invoke(quote);
            var result = await quotes.SaveAsync(quote, by, Ct);
            Assert.True(result.Succeeded, string.Join(", ", result.Errors));
            return result.Value;
        }

        await Save("Stairwell painting", first.Id, QuoteStatus.Sent, admin.Id, q =>
        {
            q.InternalNotes = "Check the scaffolding.";
            q.Scenarios = [new QuoteScenario { Name = "Costs +8 %", CostChangePercent = 8m }, new QuoteScenario { Name = "No discount", OverrideDiscount = true }];
        });
        var accepted = await Save("Floor renewal", second.Id, QuoteStatus.Accepted, olli.Id, q =>
        {
            (q.DiscountType, q.DiscountValue) = (DiscountType.Amount, 100m);
            // A row added from a price list in Price List Builder remembers the item and its price.
            q.Lines.Add(new QuoteLine
            {
                SortOrder = 2, Kind = LineKind.Product, Description = "Floor wax", Quantity = 2m, Unit = "l", Pricing = PricingMethod.FixedPrice,
                PricingValue = 3.90m, VatRatePercent = 25.5m, CatalogItemId = "list-8:row-3", CatalogPrice = 4.90m, CatalogVatIncluded = true,
            });
        });
        // The accepted quotation became a contract draft in Contract Reminder.
        await db.Quotations.Where(q => q.Id == accepted).ExecuteUpdateAsync(s => s
            .SetProperty(q => q.ContractRef, "contract:12")
            .SetProperty(q => q.ContractUrl, "https://contracts.old.example/contracts/12")
            .SetProperty(q => q.ContractLinkedAt, new DateTimeOffset(2026, 12, 10, 8, 30, 0, TimeSpan.Zero)), Ct);
        // A project and an invoice draft of its first row were made too.
        var row = await db.QuoteLines.Where(l => l.QuotationId == accepted).OrderBy(l => l.SortOrder).Select(l => l.RowRef).FirstAsync(Ct);
        db.QuoteLinks.Add(new QuoteLink
        {
            QuotationId = accepted, App = "project-management", Ref = "project:5", Title = "Floor renewal", Url = "https://projects.old.example/projects/5",
            LinkedAt = new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero), Code = "P-2026-005",
        });
        db.QuoteLinks.Add(new QuoteLink
        {
            QuotationId = accepted, App = "invoicing", Ref = "invoice:31", Title = "Floor renewal", Url = "https://invoices.old.example/invoices/31",
            LinkedAt = new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero), Rows = [row],
        });
        // The project was opened in Timesheet later.
        db.QuoteLinks.Add(new QuoteLink
        {
            QuotationId = accepted, App = "timesheet", Ref = "timesheet-project:8", Title = "Floor renewal", Url = "https://timesheet.old.example/projects/8",
            LinkedAt = new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero), ProjectRef = "project:5",
        });
        await db.SaveChangesAsync(Ct);
        await Save("Draft without a customer", null, QuoteStatus.Draft, anna.Id, q =>
        {
            // Made from a draft file of AI Workflow Toolkit.
            (q.SourceApp, q.SourceRef) = ("ai-workflow-toolkit", "01a2d2ae-24a3-7e3a-a608-aedf9b08b2d3");
            // A cost imported from Expense Calculator remembers its source.
            var file = UnitCostFileTests.Read(UnitCostFileTests.Example());
            q.Lines[1].CostSource = file.ToSource(file.Costs[0], removeVat: false, new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));
        });
        await Save("Rejected lighting", first.Id, QuoteStatus.Rejected, null);
        var deleted = await Save("Deleted quotation", second.Id, QuoteStatus.Draft, admin.Id);
        Assert.True(await quotes.DeleteAsync(deleted, Ct));

        // A real quotation for a demo customer by a demo user: the references are left out of the export.
        var demoCustomer = await db.Customers.FirstAsync(c => c.IsDemo, Ct);
        var demoUser = await db.Users.FirstAsync(u => u.IsDemo, Ct);
        await Save("For a demo customer", demoCustomer.Id, QuoteStatus.Sent, demoUser.Id);
    }

    [Fact]
    public async Task Export_and_import_need_an_administrator_and_are_off_without_single_sign_on()
    {
        await using var app = new SuiteApp();
        var person = app.Token("export-user", "user");
        foreach (var (method, path) in new[] { (HttpMethod.Get, SuiteExport.ExportPath), (HttpMethod.Get, SuiteExport.ImportPath), (HttpMethod.Post, SuiteExport.ImportPath) })
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
            var missing = await app.App.Client().SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
            Assert.Equal("Bearer", missing.Headers.WwwAuthenticate.Single().Scheme);
            var refused = await app.SendAsync(method, path, person);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("no-store", refused.Headers.CacheControl!.ToString());
        }

        await using var plain = new AppFactory { SeedDemoData = false };
        foreach (var (method, path) in new[] { (HttpMethod.Get, SuiteExport.ExportPath), (HttpMethod.Get, SuiteExport.ImportPath), (HttpMethod.Post, SuiteExport.ImportPath) })
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", app.Token());
            Assert.Equal(HttpStatusCode.NotFound, (await plain.Client().SendAsync(request, Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task The_export_has_everything_of_the_organization_and_nothing_of_the_demo_or_the_passwords()
    {
        await using var source = new SuiteApp();
        await FillAsync(source);
        var json = await source.ExportAsync();
        var document = JsonNode.Parse(json)!;

        Assert.Equal((1, "quotation-calculator", "quotation-calculator-suite-export", 1),
            ((int)document["contract"]!, (string)document["app"]!, (string)document["format"]!, (int)document["formatVersion"]!));
        Assert.Matches(@"^\d+\.\d+\.\d+$", (string)document["appVersion"]!);
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$", (string)document["exportedAt"]!);
        foreach (var secret in new[] { "passwordHash", "securityStamp", "oidcSubject", "demo.invalid", "DEMO-", "concurrencyStamp", "lastImportId" })
        {
            Assert.DoesNotContain(secret, json, StringComparison.OrdinalIgnoreCase);
        }

        var users = document["users"]!.AsArray();
        Assert.Equal(["anna@example.com", "export-admin@example.com", "olli@example.com"], users.Select(u => (string)u!["email"]!));
        Assert.Equal(["u1", "u2", "u3"], users.Select(u => (string)u!["ref"]!));
        Assert.False((bool)users[2]!["active"]!);
        Assert.Equal("{}", users[0]!["prefs"]!.ToJsonString());

        var data = document["data"]!;
        Assert.Equal(Convert.ToBase64String(Logo), (string)data["settings"]!["logo"]!["data"]!);
        Assert.Equal("image/png", (string)data["settings"]!["logo"]!["contentType"]!);
        Assert.Equal("30.0", (string)data["settings"]!["targetMarginPercent"]!);
        Assert.Equal(["General", "Food"], data["vatRates"]!.AsArray().Select(v => (string)v!["name"]!));
        Assert.Equal("25.5", (string)data["vatRates"]![0]!["ratePercent"]!);
        var customers = data["customers"]!.AsArray();
        Assert.Equal(["Asunto Oy Esimerkki", "Café Kulma"], customers.Select(c => (string)c!["name"]!));
        Assert.Equal(2, (int)customers[1]!["id"]! - (int)customers[0]!["id"]!);
        Assert.Equal("""{"app":"customer-management","title":"Asunto Oy Esimerkki","url":"https://customers.old.example/customers/12","id":"customer:12"}""", customers[0]!["source"]!.ToJsonString());
        Assert.Equal(["PL 1\n00100 Helsinki", ""], customers.Select(c => (string)c!["billingAddress"]!));
        Assert.Equal("""{"app":"contract-reminder","title":"Café Kulma","url":"https://contracts.old.example/partners/3","id":null}""",
            customers[1]!["source"]!.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

        var quotations = data["quotations"]!.AsArray();
        Assert.Equal(5, quotations.Count);
        Assert.Equal(quotations.Select(q => (int)q!["id"]!).Order(), quotations.Select(q => (int)q!["id"]!));
        Assert.Equal(["sent", "accepted", "draft", "rejected", "sent"], quotations.Select(q => (string)q!["status"]!));
        Assert.Equal(new string?[] { "u2", "u3", "u1", null, null }, quotations.Select(q => (string?)q!["createdBy"]));
        var demoReferring = quotations[4]!;
        Assert.Null(demoReferring["customerId"]);
        Assert.Equal(2, quotations[0]!["lines"]!.AsArray().Count);
        Assert.Equal(["Costs +8 %", "No discount"], quotations[0]!["scenarios"]!.AsArray().Select(s => (string)s!["name"]!));
        Assert.Equal("fixedPrice", (string)quotations[0]!["lines"]![1]!["pricing"]!);
        Assert.Equal("amount", (string)quotations[1]!["discountType"]!);
        Assert.Equal(JsonValueKind.String, quotations[0]!["netTotal"]!.GetValueKind());
        Assert.Equal("Check the scaffolding.", (string)quotations[0]!["internalNotes"]!);
        var contractLink = quotations[1]!["contractLink"]!;
        Assert.Equal(["ref", "url", "linkedAt"], contractLink.AsObject().Select(p => p.Key));
        Assert.Equal(("contract:12", "https://contracts.old.example/contracts/12", "2026-12-10T08:30:00+00:00"),
            ((string)contractLink["ref"]!, (string)contractLink["url"]!, (string)contractLink["linkedAt"]!));
        Assert.Null(quotations[0]!["contractLink"]);
        Assert.Empty(quotations[0]!["links"]!.AsArray());
        Assert.Equal("""{"app":"ai-workflow-toolkit","id":"01a2d2ae-24a3-7e3a-a608-aedf9b08b2d3"}""", quotations[2]!["draftSource"]!.ToJsonString());
        Assert.False(quotations[0]!.AsObject().ContainsKey("draftSource"));
        var links = quotations[1]!["links"]!.AsArray();
        Assert.Equal("""{"app":"project-management","ref":"project:5","title":"Floor renewal","url":"https://projects.old.example/projects/5","linkedAt":"2026-12-11T08:00:00\u002B00:00","rows":[],"code":"P-2026-005"}""", links[0]!.ToJsonString());
        Assert.Equal(["app", "ref", "title", "url", "linkedAt", "rows"], links[1]!.AsObject().Select(p => p.Key));
        Assert.Equal("""{"app":"timesheet","ref":"timesheet-project:8","title":"Floor renewal","url":"https://timesheet.old.example/projects/8","linkedAt":"2026-12-13T08:00:00\u002B00:00","rows":[],"projectRef":"project:5"}""", links[2]!.ToJsonString());
        Assert.Equal((string)quotations[1]!["lines"]![0]!["rowRef"]!, (string)links[1]!["rows"]![0]!);
        Assert.Null(quotations[1]!["lines"]![0]!["catalogItem"]);
        var catalogItem = quotations[1]!["lines"]![2]!["catalogItem"]!;
        Assert.Equal(["id", "price", "vatIncluded"], catalogItem.AsObject().Select(p => p.Key));
        Assert.Equal(("list-8:row-3", 4.90m, true), ((string)catalogItem["id"]!,
            decimal.Parse((string)catalogItem["price"]!, System.Globalization.CultureInfo.InvariantCulture), (bool)catalogItem["vatIncluded"]!));
        // The deleted quotation had Q-2026-0005.
        Assert.Equal("""[{"prefix":"Q","year":2026,"highest":6}]""", data["quoteNumbers"]!.ToJsonString());
        Assert.Equal(2, (int)document["counts"]!["customers"]!);
        Assert.Equal(5, (int)document["counts"]!["quotations"]!);

        // Deterministic: the same data gives the same document.
        Assert.Equal(WithoutExportedAt(json).ToJsonString(), WithoutExportedAt(await source.ExportAsync()).ToJsonString());
    }

    [Fact]
    public async Task A_round_trip_into_an_empty_app_gives_the_same_document()
    {
        using var provider = new FakeOidcProvider();
        await using var source = new SuiteApp(provider);
        await FillAsync(source);
        var exported = await source.ExportAsync();

        // The new installation has the importing administrator (who signed in already) and example data.
        await using var target = new SuiteApp(provider);
        Assert.Equal(HttpStatusCode.OK, await target.DemoAsync(HttpMethod.Post));
        var before = await target.StatusAsync();
        Assert.True(before.GetProperty("empty").GetBoolean());
        Assert.True(before.GetProperty("demo").GetBoolean());
        Assert.Equal("{}", before.GetProperty("blocking").GetRawText());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("importedFrom").ValueKind);
        Assert.Equal("""[{"format":"quotation-calculator-suite-export","formatVersions":[1]}]""", before.GetProperty("accepts").GetRawText());

        // The administrator's address in another case still finds the local user.
        var document = JsonNode.Parse(exported)!;
        var admin = document["users"]!.AsArray().Single(u => (string)u!["email"]! == "export-admin@example.com")!;
        admin["email"] = "Export-Admin@Example.com";
        var response = await target.ImportAsync(document, "4f8e2a8c-2a77-4b8e-9a51-0c3a51c2d001");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("""{"contract":1,"app":"quotation-calculator","imported":{"customers":2,"quotations":5},"users":{"matched":1,"created":2}}""",
            answer.GetRawText());

        var after = await target.StatusAsync();
        Assert.False(after.GetProperty("empty").GetBoolean());
        Assert.False(after.GetProperty("demo").GetBoolean());
        Assert.Equal("""{"customers":2,"quotations":5}""", after.GetProperty("blocking").GetRawText());
        Assert.Equal("4f8e2a8c-2a77-4b8e-9a51-0c3a51c2d001", after.GetProperty("importedFrom").GetString());

        Assert.Equal(WithoutExportedAt(exported).ToJsonString(), WithoutExportedAt(await target.ExportAsync()).ToJsonString());

        // The people created by the import cannot sign in with a password and are linked at their first single sign-on.
        await using (var db = target.Db())
        {
            Assert.Equal(0, await db.Users.CountAsync(u => u.IsDemo, Ct));
            var created = await db.Users.Where(u => u.Email != "export-admin@example.com").OrderBy(u => u.Email).ToListAsync(Ct);
            Assert.All(created, u => Assert.Equal((false, (string?)null, UserRole.User), (u.HasPassword, u.OidcSubject, u.Role)));
            Assert.Equal([true, false], created.Select(u => u.IsActive));
            var settings = await db.Settings.SingleAsync(Ct);
            Assert.Equal(Logo, settings.Logo);
            Assert.Equal(("image/png", "Remonttipalvelu Esimerkki Oy"), (settings.LogoContentType, settings.CompanyName));
        }

        var anna = await target.SendAsync(HttpMethod.Get, SuiteSummary.Path, target.Token("anna-sso", "user", "anna@example.com"));
        Assert.Equal(HttpStatusCode.OK, anna.StatusCode);
        await using (var db = target.Db())
        {
            Assert.Equal("anna-sso", (await db.Users.SingleAsync(u => u.Email == "anna@example.com", Ct)).OidcSubject);
        }

        // New records get new ids after the imported ones.
        var maxCustomer = document["data"]!["customers"]!.AsArray().Max(c => (int)c!["id"]!);
        var maxQuote = document["data"]!["quotations"]!.AsArray().Max(q => (int)q!["id"]!);
        var customer = (await target.Service<CustomerService>().SaveAsync(new Customer { Name = "New customer", Language = "fi" }, Ct)).Value!;
        Assert.True(customer.Id > maxCustomer);
        var quote = TestServices.SampleQuote("After the import");
        quote.CustomerId = customer.Id;
        var saved = await target.Service<QuoteService>().SaveAsync(quote, null, Ct);
        Assert.True(saved.Succeeded);
        Assert.True(saved.Value > maxQuote);
        Assert.True((await target.Service<SettingsService>().SaveVatRateAsync(new VatRate { Name = "Zero", RatePercent = 0m }, Ct)).Succeeded);

        // Importing again is refused: the app is no longer empty.
        var again = await target.ImportAsync(document);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task An_app_with_data_of_its_own_refuses_the_import()
    {
        await using var source = new SuiteApp();
        await FillAsync(source);
        var document = JsonNode.Parse(await source.ExportAsync())!;

        await using var target = new SuiteApp();
        Assert.True((await target.Service<CustomerService>().SaveAsync(new Customer { Name = "Our own customer", Language = "fi" }, Ct)).Succeeded);
        var status = await target.StatusAsync();
        Assert.False(status.GetProperty("empty").GetBoolean());
        Assert.Equal("""{"customers":1}""", status.GetProperty("blocking").GetRawText());

        var response = await target.ImportAsync(document);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("""{"error":"not_empty","blocking":{"customers":1}}""", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetRawText());
        await using var db = target.Db();
        Assert.Equal(1, await db.Customers.CountAsync(Ct));
        Assert.Equal(1, await db.Users.CountAsync(Ct));
        Assert.Null((await db.Settings.SingleAsync(Ct)).LastImportId);
    }

    [Fact]
    public async Task The_export_of_a_new_installation_imports_too()
    {
        // No company name yet, no VAT rates, no customers or quotations: only the administrator.
        await using var source = new SuiteApp();
        var exported = await source.ExportAsync();
        await using var target = new SuiteApp();
        var response = await target.ImportAsync(JsonNode.Parse(exported)!);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"customers":0,"quotations":0}""", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("imported").GetRawText());
        Assert.Equal(WithoutExportedAt(exported).ToJsonString(), WithoutExportedAt(await target.ExportAsync()).ToJsonString());
        Assert.True((await target.StatusAsync()).GetProperty("empty").GetBoolean());
    }

    [Fact]
    public async Task A_document_that_is_not_valid_changes_nothing()
    {
        await using var source = new SuiteApp();
        await FillAsync(source);
        var exported = await source.ExportAsync();

        await using var target = new SuiteApp();
        Assert.Equal(HttpStatusCode.OK, await target.DemoAsync(HttpMethod.Post));
        int demoRows;
        await using (var db = target.Db())
        {
            demoRows = await SuiteDemoData.CountAsync(db, Ct);
        }

        async Task<JsonElement> RefusedAsync(Action<JsonNode> change, string error)
        {
            var document = JsonNode.Parse(exported)!;
            change(document);
            var response = await target.ImportAsync(document);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(error, body.GetProperty("error").GetString());
            return body;
        }

        var newer = await RefusedAsync(d => d["formatVersion"] = 2, "unsupported_format");
        Assert.Equal("""{"error":"unsupported_format"}""", newer.GetRawText());
        await RefusedAsync(d => d["format"] = "office-booking-suite-export", "unsupported_format");
        var broken = await RefusedAsync(d => d["data"]!["quotations"]![1]!["customerId"] = 999, "invalid_document");
        Assert.Contains("customerId 999", broken.GetProperty("detail").GetString(), StringComparison.Ordinal);
        await RefusedAsync(d => d["data"]!["quotations"]![0]!["createdBy"] = "u99", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![0]!["netTotal"] = 12.5, "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![0]!["status"] = "lost", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![0]!.AsObject().Remove("title"), "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![0]!["title"] = new string('x', 201), "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["id"] = (int)d["data"]!["quotations"]![0]!["id"]!, "invalid_document");
        await RefusedAsync(d => d["data"]!["customers"]![0]!["email"] = "not an address", "invalid_document");
        await RefusedAsync(d => d["data"]!["settings"]!["logo"]!["contentType"] = "image/jpeg", "invalid_document");
        await RefusedAsync(d => d["users"]![1]!["email"] = d["users"]![0]!["email"]!.DeepClone(), "invalid_document");
        await RefusedAsync(d => d["data"] = null, "invalid_document");
        await RefusedAsync(d => d["data"]!["quoteNumbers"]![0]!["highest"] = 0, "invalid_document");
        await RefusedAsync(d => d["data"]!["quoteNumbers"]![0]!["prefix"] = "", "invalid_document");
        await RefusedAsync(d => d["data"]!["quoteNumbers"]![0] = null, "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![2]!["lines"]![1]!["costSource"]!["unitCost"] = "-1.00", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["contractLink"]!["ref"] = "contract 12", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["contractLink"]!["url"] = "javascript:alert(1)", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["contractLink"]!["url"] = "/contracts/12", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["contractLink"]!.AsObject().Remove("url"), "invalid_document");
        await RefusedAsync(d => d["data"]!["customers"]![1]!["source"]!["url"] = "javascript:alert(1)", "invalid_document");
        await RefusedAsync(d => d["data"]!["customers"]![1]!["source"]!["app"] = "Contract Reminder", "invalid_document");
        await RefusedAsync(d => d["data"]!["customers"]![1]!["source"]!["title"] = "", "invalid_document");
        await RefusedAsync(d => d["data"]!["customers"]![0]!["source"]!["id"] = "customer 12", "invalid_document");
        await RefusedAsync(d => d["data"]!["customers"]![0]!["billingAddress"] = new string('x', 501), "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["links"]![0]!["url"] = "javascript:alert(1)", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["links"]![0]!["app"] = "Project Management", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["links"]![0]!["title"] = "", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["links"]![1]!["rows"] = new JsonArray("row 1"), "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["links"]![0]!["code"] = new string('x', 31), "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["links"]![2]!["projectRef"] = "project 5", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["links"] = new JsonArray([.. Enumerable.Range(0, 201).Select(_ => d["data"]!["quotations"]![1]!["links"]![0]!.DeepClone())]), "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![2]!["draftSource"]!["id"] = "a b", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![2]!["draftSource"]!["app"] = "someone-else", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["lines"]![0]!["rowRef"] = "a b", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["lines"]![0]!["rowRef"] = (string)d["data"]!["quotations"]![1]!["lines"]![1]!["rowRef"]!, "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["lines"]![2]!["catalogItem"]!["id"] = "list 8", "invalid_document");
        await RefusedAsync(d => d["data"]!["quotations"]![1]!["lines"]![2]!["catalogItem"]!["price"] = 4.9, "invalid_document");

        var badRewrite = await target.ImportAsync(JsonNode.Parse(exported)!, urlRewrites: [new JsonObject { ["from"] = "ftp://x", ["to"] = "https://y" }]);
        Assert.Equal(HttpStatusCode.BadRequest, badRewrite.StatusCode);

        await using (var db = target.Db())
        {
            Assert.Equal(demoRows, await SuiteDemoData.CountAsync(db, Ct));
            Assert.Equal(1, await db.Users.CountAsync(u => !u.IsDemo, Ct));
            Assert.Equal(0, await db.Customers.CountAsync(c => !c.IsDemo, Ct));
            Assert.Equal(0, await db.VatRates.CountAsync(Ct));
            var settings = await db.Settings.SingleAsync(Ct);
            Assert.Equal((string.Empty, (string?)null), (settings.CompanyName, settings.LastImportId));
        }

        // The links to contracts in Contract Reminder follow the suite to its new addresses; other rewrites change nothing.
        var rewritten = await target.ImportAsync(JsonNode.Parse(exported)!, urlRewrites:
        [
            new JsonObject { ["from"] = "https://quotes.old.example", ["to"] = "https://quotes.new.example" },
            new JsonObject { ["from"] = "https://contracts.old.example", ["to"] = "https://contracts.new.example/cr" },
            new JsonObject { ["from"] = "https://contracts.old.example/contracts", ["to"] = "https://contracts.new.example/c" },
            new JsonObject { ["from"] = "https://customers.old.example", ["to"] = "https://customers.new.example" },
            new JsonObject { ["from"] = "https://invoices.old.example", ["to"] = "https://invoices.new.example" },
            new JsonObject { ["from"] = "https://timesheet.old.example", ["to"] = "https://timesheet.new.example" },
        ]);
        Assert.Equal(HttpStatusCode.OK, rewritten.StatusCode);
        var expected = WithoutExportedAt(exported);
        expected["data"]!["quotations"]![1]!["contractLink"]!["url"] = "https://contracts.new.example/c/12";
        expected["data"]!["quotations"]![1]!["links"]![1]!["url"] = "https://invoices.new.example/invoices/31";
        expected["data"]!["quotations"]![1]!["links"]![2]!["url"] = "https://timesheet.new.example/projects/8";
        expected["data"]!["customers"]![0]!["source"]!["url"] = "https://customers.new.example/customers/12";
        expected["data"]!["customers"]![1]!["source"]!["url"] = "https://contracts.new.example/cr/partners/3";
        Assert.Equal(expected.ToJsonString(), WithoutExportedAt(await target.ExportAsync()).ToJsonString());
    }

    [Fact]
    public async Task The_numbering_goes_on_after_the_imported_quotations()
    {
        using var provider = new FakeOidcProvider();
        await using var source = new SuiteApp(provider);
        await FillAsync(source);
        var newest = Assert.Single(await source.Service<QuoteService>().ListAsync("For a demo customer", ct: Ct));
        Assert.Equal("Q-2026-0006", newest.Number);
        Assert.True(await source.Service<QuoteService>().DeleteAsync(newest.Id, Ct));
        var document = JsonNode.Parse(await source.ExportAsync())!;

        // The number of a quotation that was deleted before the move is not given again after it.
        await using var target = new SuiteApp(provider);
        Assert.Equal(HttpStatusCode.OK, (await target.ImportAsync(document)).StatusCode);
        Assert.Equal("Q-2026-0007", await SaveAsync(target));

        // An earlier version tells only the quotations, of which Q-2026-0004 is the newest. An app that has given higher
        // numbers itself goes on after them.
        document["data"]!.AsObject().Remove("quoteNumbers");
        await using var old = new SuiteApp(provider);
        Assert.Equal(HttpStatusCode.OK, (await old.ImportAsync(document)).StatusCode);
        var imported = Assert.Single(await old.Service<QuoteService>().ListAsync("Q-2026-0004", ct: Ct));
        Assert.True(await old.Service<QuoteService>().DeleteAsync(imported.Id, Ct));
        Assert.Equal("Q-2026-0005", await SaveAsync(old));

        await using var used = new SuiteApp(provider);
        for (var i = 0; i < 5; i++)
        {
            await SaveAsync(used, delete: true);
        }

        Assert.Equal(HttpStatusCode.OK, (await used.ImportAsync(document)).StatusCode);
        Assert.Equal("Q-2026-0006", await SaveAsync(used));

        static async Task<string> SaveAsync(SuiteApp app, bool delete = false)
        {
            var quotes = app.Service<QuoteService>();
            var id = (await quotes.SaveAsync(TestServices.SampleQuote(), null, Ct)).Value;
            var number = (await quotes.GetAsync(id, Ct))!.Number;
            Assert.True(!delete || await quotes.DeleteAsync(id, Ct));
            return number;
        }
    }

    [Fact]
    public async Task The_file_of_the_settings_page_has_the_same_document_as_the_endpoint()
    {
        using var provider = new FakeOidcProvider();
        await using var app = new AppFactory { Provider = provider, Settings = FakeOidcProvider.Settings(localLogin: true) };
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(SuiteExport.ExportPath, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", provider.Sign(FakeOidcProvider.Person(SuiteApp.Admin, "export-admin@example.com", "admin")));
        var endpoint = await app.Client().SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, endpoint.StatusCode);

        var client = app.Client();
        Assert.Equal(HttpStatusCode.Redirect, (await IntegrationTests.PostLoginAsync(client, DemoData.AdminEmail, DemoData.AdminPassword)).StatusCode);
        var file = await client.GetStringAsync(new Uri("/settings/export", UriKind.Relative), Ct);
        Assert.Equal(WithoutExportedAt(await endpoint.Content.ReadAsStringAsync(Ct)).ToJsonString(), WithoutExportedAt(file).ToJsonString());
    }

    [Fact]
    public async Task The_links_of_an_earlier_version_have_no_code_and_no_project()
    {
        using var provider = new FakeOidcProvider();
        await using var source = new SuiteApp(provider);
        await FillAsync(source);
        var old = JsonNode.Parse(await source.ExportAsync())!;
        var links = old["data"]!["quotations"]![1]!["links"]!.AsArray();
        links.RemoveAt(2);
        links[0]!.AsObject().Remove("code");

        await using var target = new SuiteApp(provider);
        Assert.Equal(HttpStatusCode.OK, (await target.ImportAsync(old)).StatusCode);
        await using var db = target.Db();
        Assert.Equal([("project-management", null, null), ("invoicing", null, null)], (await db.QuoteLinks.OrderBy(l => l.Id).ToListAsync(Ct)).Select(l => (l.App, l.Code, l.ProjectRef)));
    }

    [Fact]
    public async Task A_document_of_an_earlier_version_imports_without_the_new_fields()
    {
        using var provider = new FakeOidcProvider();
        await using var source = new SuiteApp(provider);
        await FillAsync(source);
        var old = JsonNode.Parse(await source.ExportAsync())!;
        foreach (var customer in old["data"]!["customers"]!.AsArray())
        {
            customer!.AsObject().Remove("billingAddress");
            customer["source"]!.AsObject().Remove("id");
        }

        foreach (var quote in old["data"]!["quotations"]!.AsArray())
        {
            quote!.AsObject().Remove("links");
            quote.AsObject().Remove("draftSource");
            foreach (var line in quote["lines"]!.AsArray())
            {
                line!.AsObject().Remove("rowRef");
            }
        }

        await using var target = new SuiteApp(provider);
        var answer = await target.ImportAsync(old);
        Assert.True(answer.StatusCode == HttpStatusCode.OK, await answer.Content.ReadAsStringAsync(Ct));
        await using var db = target.Db();
        Assert.All(await db.Customers.ToListAsync(Ct), c => Assert.Equal((string.Empty, (string?)null), (c.BillingAddress, c.SourceRef)));
        Assert.Equal(0, await db.QuoteLinks.CountAsync(Ct));

        // A row gets its old database id as its own id, as the migration does.
        Assert.All(await db.QuoteLines.ToListAsync(Ct), l => Assert.Equal(l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), l.RowRef));
    }
}
