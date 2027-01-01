using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages.Quotes;
using QuotationCalculator.Web.Localization;
using TestContext = Xunit.TestContext;

namespace QuotationCalculator.Web.Tests;

/// <summary>Reading the draft file of AI Workflow Toolkit (docs/quotation-draft-file.md).</summary>
public sealed class QuotationDraftFileTests
{
    internal static byte[] Example()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuotationCalculator.slnx")))
        {
            dir = dir.Parent;
        }

        return File.ReadAllBytes(Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Repository root not found"), "docs", "quotation-draft-v1.json"));
    }

    internal static byte[] Changed(Action<JsonNode> change)
    {
        var node = JsonNode.Parse(Example())!;
        change(node);
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    internal static QuotationDraftFile Read(byte[] bytes)
    {
        var (file, problem, place) = QuotationDraftFile.Read(bytes);
        Assert.True(file is not null, $"{problem} {place}");
        return file;
    }

    private static (string? Problem, string? Place) Refusal(byte[] bytes)
    {
        var (file, problem, place) = QuotationDraftFile.Read(bytes);
        Assert.Null(file);
        return (problem, place);
    }

    private static byte[] With(string path, string json) => Changed(n =>
    {
        var parts = path.Split('/');
        foreach (var part in parts[..^1])
        {
            n = n is JsonArray ? n[int.Parse(part, CultureInfo.InvariantCulture)]! : n[part]!;
        }

        if (n is JsonArray list)
        {
            list[int.Parse(parts[^1], CultureInfo.InvariantCulture)] = JsonNode.Parse(json);
        }
        else
        {
            n[parts[^1]] = JsonNode.Parse(json);
        }
    });

    [Fact]
    public void The_example_is_read()
    {
        var file = Read(Example());
        Assert.Equal(("01a2d2ae-24a3-7e3a-a608-aedf9b08b2d3", "Website with online orders", "Green Valley Bakery"), (file.Id, file.Title, file.Customer));
        Assert.Equal(new DateTimeOffset(2027, 1, 15, 9, 30, 0, TimeSpan.Zero), file.ExportedAt);
        Assert.Equal(new DateOnly(2027, 2, 26), file.Deadline);
        Assert.Equal([(LineKind.Labor, 40m, "h"), (LineKind.Product, 1m, "pcs"), (LineKind.Labor, 2.5m, "h")], file.Rows.Select(r => (r.LineKind, r.Amount, r.Unit)));
    }

    [Fact]
    public void Unknown_fields_a_byte_order_mark_and_missing_optional_fields_are_accepted()
    {
        Assert.NotNull(QuotationDraftFile.Read((byte[])[.. Encoding.UTF8.Preamble, .. Example()]).File);
        Assert.NotNull(QuotationDraftFile.Read(Changed(n => n["rows"]![0]!["price"] = "999")).File);
        var file = Read(Changed(n =>
        {
            foreach (var name in new[] { "customer", "description", "deadline" })
            {
                n.AsObject().Remove(name);
            }
        }));
        Assert.Equal((string.Empty, string.Empty, (DateOnly?)null), (file.Customer, file.Description, file.Deadline));
        Assert.Null(Read(With("deadline", "null")).Deadline);
    }

    [Fact]
    public void The_largest_values_of_the_format_are_read()
    {
        var file = Read(Changed(n =>
        {
            n["id"] = new string('a', 80);
            n["title"] = new string('t', 200);
            n["customer"] = new string('c', 200);
            n["description"] = new string('d', 4000);
            var rows = n["rows"]!.AsArray();
            rows.Clear();
            for (var i = 0; i < 100; i++)
            {
                rows.Add(new JsonObject { ["description"] = new string('r', 300), ["kind"] = "unit", ["quantity"] = i == 0 ? "1000000" : "0.001", ["unit"] = new string('u', 20) });
            }
        }));
        Assert.Equal((100, 1_000_000m, 0.001m), (file.Rows.Count, file.Rows[0].Amount, file.Rows[1].Amount));
    }

    [Theory]
    [InlineData("", "draftFile.file.notJson")]
    [InlineData("[]", "draftFile.file.otherFormat")]
    [InlineData("""{"format":"business-suite/meeting-minutes-draft","version":1}""", "draftFile.file.otherFormat")]
    [InlineData("""{"format":"business-suite/quotation-draft"}""", "draftFile.file.otherVersion")]
    [InlineData("""{"format":"business-suite/quotation-draft","version":2}""", "draftFile.file.otherVersion")]
    [InlineData("""{"format":"business-suite/quotation-draft","version":1}""", "draftFile.file.notJson")]
    public void Another_file_gets_a_reason(string text, string problem) => Assert.Equal(problem, Refusal(Encoding.UTF8.GetBytes(text)).Problem);

    [Fact]
    public void A_cut_and_a_too_large_file_are_refused()
    {
        Assert.Equal("draftFile.file.notJson", Refusal(Example()[..300]).Problem);
        Assert.Equal("draftFile.file.tooLarge", Refusal(new byte[(1024 * 1024) + 1]).Problem);
        Assert.Equal("draftFile.file.tooLarge", QuotationDraftFile.Read(null).Problem);
    }

    [Theory]
    [InlineData("source", "\"someone-else\"", "source")]
    [InlineData("id", "\"\"", "id")]
    [InlineData("id", "\"a b\"", "id")]
    [InlineData("exportedAt", "\"yesterday\"", "exportedAt")]
    [InlineData("title", "\" \"", "title")]
    [InlineData("title", "\"two\\nlines\"", "title")]
    [InlineData("customer", "\"a\\u0007b\"", "customer")]
    [InlineData("customer", "null", "customer")]
    [InlineData("description", "\"a\\u0000b\"", "description")]
    [InlineData("deadline", "\"2027-02-30\"", "deadline")]
    [InlineData("deadline", "\"26.2.2027\"", "deadline")]
    [InlineData("rows", "[]", "rows")]
    [InlineData("rows/1", "null", "rows[1]")]
    [InlineData("rows/1/description", "\"\"", "rows[1].description")]
    [InlineData("rows/0/kind", "\"day\"", "rows[0].kind")]
    [InlineData("rows/0/unit", "\"a unit that is far too long\"", "rows[0].unit")]
    [InlineData("rows/0/quantity", "40", "rows[0].quantity")]
    [InlineData("rows/0/quantity", "\"0\"", "rows[0].quantity")]
    [InlineData("rows/0/quantity", "\"0.000\"", "rows[0].quantity")]
    [InlineData("rows/0/quantity", "\"-1\"", "rows[0].quantity")]
    [InlineData("rows/0/quantity", "\"1,5\"", "rows[0].quantity")]
    [InlineData("rows/0/quantity", "\"1.2345\"", "rows[0].quantity")]
    [InlineData("rows/0/quantity", "\"0.99999999999999999999999999999999\"", "rows[0].quantity")]
    [InlineData("rows/0/quantity", "\"1000000.001\"", "rows[0].quantity")]
    [InlineData("rows/0/quantity", "\"1e3\"", "rows[0].quantity")]
    public void A_mistake_refuses_the_whole_file_and_names_the_place(string path, string json, string place) =>
        Assert.Equal(("draftFile.file.invalid", place), Refusal(With(path, json)));

    [Theory]
    [InlineData("id", 81)]
    [InlineData("title", 201)]
    [InlineData("customer", 201)]
    [InlineData("description", 4001)]
    public void A_too_long_text_is_refused_and_never_cut(string field, int length) =>
        Assert.Equal(("draftFile.file.invalid", field), Refusal(Changed(n => n[field] = new string('x', length))));

    [Fact]
    public void At_most_one_hundred_rows_of_at_most_three_hundred_characters()
    {
        Assert.Equal("rows", Refusal(Changed(n =>
        {
            var rows = n["rows"]!.AsArray();
            while (rows.Count <= 100)
            {
                rows.Add(rows[0]!.DeepClone());
            }
        })).Place);
        Assert.Equal("rows[2].description", Refusal(Changed(n => n["rows"]![2]!["description"] = new string('x', 301))).Place);
    }
}

/// <summary>Making a quotation from a draft file: the rules of the server.</summary>
public sealed class QuotationDraftServiceTests : IAsyncLifetime
{
    private readonly TestServices s = new();
    private QuotationDraftService drafts = default!;
    private int user;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static QuotationDraftFile Example => QuotationDraftFileTests.Read(QuotationDraftFileTests.Example());

    private static DraftChoices Choices(QuotationDraftFile file, int? customer = null, bool another = false) =>
        new(file.Title, customer, file.Description, "Deadline", [.. file.Rows.Select(r => new DraftRowChoice(r.LineKind, r.Description, r.Amount, r.Unit))], another);

    public async ValueTask InitializeAsync()
    {
        drafts = new QuotationDraftService(s.DbFactory, s.Quotes, s.Settings);
        user = (await s.Users.CreateAsync(new UserInput("aino@example.com", "Aino", UserRole.User, "long enough password"), Ct)).Value!.Id;
        await s.Settings.SaveVatRateAsync(new VatRate { Name = "Standard", RatePercent = 25.5m, IsDefault = true }, Ct);
    }

    public ValueTask DisposeAsync() => s.DisposeAsync();

    private async Task RefusedAsync(string code, string field, DraftChoices choices, int? by)
    {
        var before = (await s.Quotes.ListAsync(ct: Ct)).Count;
        var result = await drafts.CreateAsync(Example, choices, by, Ct);
        var error = Assert.Single(result.Errors);
        Assert.Equal((code, field), (error.Code, error.Field));
        Assert.Equal(before, (await s.Quotes.ListAsync(ct: Ct)).Count);
    }

    [Fact]
    public async Task It_is_a_draft_with_the_defaults_of_a_new_row_and_no_prices()
    {
        var customer = (await s.Customers.SaveAsync(new Customer { Name = "Green Valley Bakery", Language = "en" }, Ct)).Value!;
        var made = await drafts.CreateAsync(Example, Choices(Example, customer.Id), user, Ct);
        Assert.True(made.Succeeded);

        var quote = (await s.Quotes.GetAsync(made.Value, Ct))!;
        Assert.Equal((QuoteStatus.Draft, "Website with online orders", "Q-2026-0001", customer.Id, user),
            (quote.Status, quote.Title, quote.Number, quote.CustomerId, quote.CreatedById));
        // The document language follows the customer, as in the editor.
        Assert.Equal(("en", "EUR", new DateOnly(2026, 3, 15)), (quote.Language, quote.CurrencyCode, quote.IssueDate));
        Assert.Equal(("ai-workflow-toolkit", Example.Id), (quote.SourceApp, quote.SourceRef));
        Assert.Equal(0m, quote.NetTotal);
        Assert.Equal(
            [
                (LineKind.Labor, "Design and building of the website", 40m, "h", PricingMethod.FixedPrice, 0m),
                (LineKind.Product, "Logo on the front page", 1m, "pcs", PricingMethod.Markup, 25m),
                (LineKind.Labor, "Training for the staff", 2.5m, "h", PricingMethod.FixedPrice, 0m),
            ],
            quote.Lines.Select(l => (l.Kind, l.Description, l.Quantity, l.Unit, l.Pricing, l.PricingValue)));
        Assert.All(quote.Lines, l => Assert.Equal((0m, 25.5m, 0m), (l.UnitCost, l.VatRatePercent, l.DiscountPercent)));
    }

    [Fact]
    public async Task The_same_draft_makes_a_second_quotation_only_when_asked()
    {
        Assert.Empty(await drafts.EarlierAsync(Example, Ct));
        var first = await drafts.CreateAsync(Example, Choices(Example), user, Ct);
        await RefusedAsync(ErrorCodes.DraftAlreadyUsed, string.Empty, Choices(Example), user);
        Assert.Equal([(first.Value, "Q-2026-0001")], (await drafts.EarlierAsync(Example, Ct)).Select(q => (q.Id, q.Number)));

        // The refusal used no number, and another draft is another matter.
        var second = await drafts.CreateAsync(Example, Choices(Example, another: true), user, Ct);
        Assert.Equal("Q-2026-0002", (await s.Quotes.GetAsync(second.Value, Ct))!.Number);
        var other = Example with { Id = "another-run" };
        Assert.True((await drafts.CreateAsync(other, Choices(other), user, Ct)).Succeeded);

        // Saving again keeps the source, a copy is not made from the file, and a deleted quotation is forgotten.
        var quote = (await s.Quotes.GetAsync(first.Value, Ct))!;
        quote.Title = "Changed";
        Assert.True((await s.Quotes.SaveAsync(quote, user, Ct)).Succeeded);
        Assert.True((await s.Quotes.DuplicateAsync(first.Value, user, "copy", Ct)).Succeeded);
        Assert.Equal([first.Value, second.Value], (await drafts.EarlierAsync(Example, Ct)).Select(q => q.Id));
        Assert.True(await s.Quotes.DeleteAsync(first.Value, Ct));
        Assert.True(await s.Quotes.DeleteAsync(second.Value, Ct));
        Assert.Empty(await drafts.EarlierAsync(Example, Ct));
    }

    [Fact]
    public async Task Two_people_at_the_same_moment_make_one_quotation()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => drafts.CreateAsync(Example, Choices(Example), user, Ct), Ct)));
        Assert.Single(results, r => r.Succeeded);
        Assert.Single(await s.Quotes.ListAsync(ct: Ct));
    }

    [Fact]
    public async Task People_rows_texts_and_the_customer_are_checked()
    {
        var choices = Choices(Example);
        await RefusedAsync(ErrorCodes.NotAllowed, string.Empty, choices, null);
        await RefusedAsync(ErrorCodes.NotAllowed, string.Empty, choices, 999);
        await RefusedAsync(ErrorCodes.NoRows, string.Empty, choices with { Rows = [] }, user);
        await RefusedAsync(ErrorCodes.NotFound, "CustomerId", choices with { CustomerId = 999 }, user);
        await RefusedAsync(ErrorCodes.Required, "Title", choices with { Title = " " }, user);
        await RefusedAsync(ErrorCodes.TooLong, "Introduction", choices with { Introduction = new string('x', 4001) }, user);
        await RefusedAsync(ErrorCodes.TooLong, "InternalNotes", choices with { InternalNotes = new string('x', 4001) }, user);
        // One wrong row refuses the whole quotation.
        await RefusedAsync(QuoteValidator.Codes.MustBePositive, "Lines[1].Quantity", choices with { Rows = [choices.Rows[0], choices.Rows[1] with { Quantity = 0m }] }, user);
        await RefusedAsync(QuoteValidator.Codes.Required, "Lines[0].Description", choices with { Rows = [choices.Rows[0] with { Description = "" }] }, user);

        Assert.True((await s.Users.CreateAsync(new UserInput("admin@example.com", "Admin", UserRole.Admin, "long enough password"), Ct)).Succeeded);
        Assert.True((await s.Users.SetActiveAsync(user, false, Ct)).Succeeded);
        await RefusedAsync(ErrorCodes.NotAllowed, string.Empty, choices, user);
    }

    [Fact]
    public async Task The_migration_keeps_the_quotations_of_an_older_database()
    {
        var path = Path.Combine(Path.GetTempPath(), $"qc-old-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
            await using var db = new AppDbContext(options);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("QuoteNumbers", Ct);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO Quotations (Number, Title, Status, IssueDate, ValidUntil, Language, CurrencyCode, CurrencyDecimals, DiscountType, DiscountValue, Introduction, Terms,
                    InternalNotes, NetTotal, TotalIncludingVat, Profit, CreatedAt, UpdatedAt, IsDemo, ConcurrencyStamp)
                VALUES ('Q-2026-0001', 'Old', 1, '2026-12-01', '2026-12-31', 'fi', 'EUR', 2, 0, '0', '', '', '', '10', '12.55', '2', 0, 0, 0, 'x')
                """, Ct);

            await migrator.MigrateAsync(cancellationToken: Ct);

            var quote = await db.Quotations.AsNoTracking().SingleAsync(Ct);
            Assert.Equal(("Old", 10m, (string?)null, (string?)null), (quote.Title, quote.NetTotal, quote.SourceApp, quote.SourceRef));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}

/// <summary>"Open a draft file": the preview and what the editor tells after it.</summary>
public sealed class QuotationDraftPageTests : BunitContext
{
    private readonly TestServices s = new();

    public QuotationDraftPageTests()
    {
        Services.AddSingleton<Localizer>();
        Services.AddSingleton(s.Settings);
        Services.AddSingleton(s.Customers);
        Services.AddSingleton(s.Quotes);
        Services.AddSingleton<TimeProvider>(s.Clock);
        Services.AddSingleton(new QuotationCalculator.Web.Suite.SuiteSettings());
        Services.AddSingleton(new QuotationDraftService(s.DbFactory, s.Quotes, s.Settings));
        JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = AddAuthorization();
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected override async ValueTask DisposeAsyncCore()
    {
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private async Task<IRenderedComponent<QuotationDraftImport>> OpenAsync(byte[] file)
    {
        if ((await s.Users.ListAsync(Ct)).Count == 0)
        {
            await s.Users.CreateAsync(new UserInput("aino@example.com", "Aino", UserRole.User, "long enough password"), Ct);
            await s.Settings.SaveVatRateAsync(new VatRate { Name = "Standard", RatePercent = 25.5m, IsDefault = true }, Ct);
            await s.Customers.SaveAsync(new Customer { Name = "green valley bakery", Language = "fi" }, Ct);
            await s.Customers.SaveAsync(new Customer { Name = "Another customer", Language = "fi" }, Ct);
        }

        var cut = Render<QuotationDraftImport>();
        Upload(cut, file);
        return cut;
    }

    private static void Upload(IRenderedComponent<QuotationDraftImport> cut, byte[] file) =>
        cut.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromBinary(file, "draft.json"));

    private static string Text(IRenderedComponent<IComponent> cut, string selector) => cut.Find(selector).TextContent.Trim();

    private static AngleSharp.Dom.IElement Confirm(IRenderedComponent<QuotationDraftImport> cut) => cut.Find(".draft-preview button.primary");

    [Theory]
    [InlineData("en-GB", "Make a draft quotation (2 rows)", "Deadline in the draft: 26 Feb 2027", "The file has no prices", "2 rows have no price", "Choose green valley bakery")]
    [InlineData("fi-FI", "Tee tarjousluonnos (2 riviä)", "Määräaika luonnoksessa: 26.2.2027", "Tiedostossa ei ole hintoja", "2 riviltä puuttuu hinta", "Valitse green valley bakery")]
    public async Task The_preview_is_corrected_and_only_the_button_saves(string language, string confirm, string deadline, string noPrices, string unpriced, string choose)
    {
        using var culture = new CultureScope(language);
        var cut = await OpenAsync(QuotationDraftFileTests.Example());
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".line-item").Count));
        Assert.Contains(noPrices, cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Green Valley Bakery", Text(cut, "#draft-customer-help"), StringComparison.Ordinal);

        // The deadline is in the notes that are never printed, and not in the introduction.
        Assert.Contains(deadline, cut.Find("#draft-notes").GetAttribute("value"), StringComparison.Ordinal);
        Assert.DoesNotContain("2027", cut.Find("#draft-intro").GetAttribute("value"), StringComparison.Ordinal);

        // The customer with the same name is offered, not chosen.
        Assert.True(string.IsNullOrEmpty(cut.Find("#draft-customer").GetAttribute("value")));
        cut.FindAll("button").Single(b => b.TextContent == choose).Click();

        cut.Find("#draft-title").Change("New website");
        cut.Find("#d0-desc").Change("Design of the website");
        cut.Find("#d0-qty").Input("32,5");
        cut.Find("#d1-include").Change(false);
        cut.Find("#d2-kind").Change("Service");
        Assert.Equal(confirm, Confirm(cut).TextContent.Trim());
        Assert.Empty(await s.Quotes.ListAsync(ct: Ct));

        Confirm(cut).Click();
        var navigation = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => Assert.EndsWith("/quotes/1", navigation.Uri, StringComparison.Ordinal));
        var quote = (await s.Quotes.GetAsync(1, Ct))!;
        Assert.Equal(("New website", "green valley bakery", QuoteStatus.Draft), (quote.Title, quote.Customer!.Name, quote.Status));
        Assert.Equal("A new website with online orders for the bakery.\nThe orders go to the bakery's own email.", quote.Introduction);
        Assert.Contains(deadline, quote.InternalNotes, StringComparison.Ordinal);
        Assert.Equal([(LineKind.Labor, "Design of the website", 32.5m), (LineKind.Service, "Training for the staff", 2.5m)],
            quote.Lines.Select(l => (l.Kind, l.Description, l.Quantity)));

        // The editor says what is missing until every row has a price.
        var editor = Render<QuoteEditor>(p => p.Add(x => x.Id, 1));
        editor.WaitForElement("#l0-desc");
        Assert.Contains(unpriced, Text(editor, "[data-unpriced]"), StringComparison.Ordinal);
        editor.Find("#status").Change("Sent");
        Assert.NotEmpty(editor.FindAll("[data-unpriced]"));
        editor.Find("#l0-value").Input("60");
        editor.Find("#l1-cost").Input("40");
        Assert.Empty(editor.FindAll("[data-unpriced]"));
    }

    [Fact]
    public async Task The_same_file_again_shows_what_was_made_of_it()
    {
        using var culture = new CultureScope("en-GB");
        var cut = await OpenAsync(QuotationDraftFileTests.Example());
        cut.WaitForElement(".draft-preview");
        Confirm(cut).Click();
        cut.WaitForAssertion(() => Assert.EndsWith("/quotes/1", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal));

        cut = await OpenAsync(QuotationDraftFileTests.Example());
        cut.WaitForElement("#draft-another");
        Assert.Equal(("quotes/1", "Q-2026-0001"), (cut.Find(".draft-preview .alert a").GetAttribute("href"), Text(cut, ".draft-preview .alert a")));
        Assert.True(Confirm(cut).HasAttribute("disabled"));
        cut.Find("#draft-another").Change(true);
        Confirm(cut).Click();
        cut.WaitForAssertion(() => Assert.EndsWith("/quotes/2", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_quotation_made_by_somebody_else_meanwhile_is_shown()
    {
        using var culture = new CultureScope("en-GB");
        var cut = await OpenAsync(QuotationDraftFileTests.Example());
        cut.WaitForElement(".draft-preview");
        var file = QuotationDraftFileTests.Read(QuotationDraftFileTests.Example());
        Assert.True((await new QuotationDraftService(s.DbFactory, s.Quotes, s.Settings)
            .CreateAsync(file, new DraftChoices("Faster", null, "", "", [new DraftRowChoice(LineKind.Labor, "Work", 1m, "h")]), 1, Ct)).Succeeded);

        Confirm(cut).Click();
        cut.WaitForElement("#draft-another");
        Assert.Contains("A quotation has already been made from this draft.", cut.Markup, StringComparison.Ordinal);
        Assert.Single(await s.Quotes.ListAsync(ct: Ct));
    }

    [Fact]
    public async Task Mistakes_are_told_at_their_row_and_texts_are_only_text()
    {
        using var culture = new CultureScope("en-GB");
        var cut = await OpenAsync(QuotationDraftFileTests.Changed(n =>
        {
            n["customer"] = "<b>Bakery</b>";
            n["rows"]![1]!["description"] = "<i>Logo</i>";
        }));
        cut.WaitForElement(".draft-preview");
        Assert.Empty(cut.FindAll(".draft-preview b, .draft-preview i"));
        Assert.Contains("<b>Bakery</b>", Text(cut, "#draft-customer-help"), StringComparison.Ordinal);

        // The first row is left out, so the third row of the file is the second of the quotation.
        cut.Find("#d0-include").Change(false);
        cut.Find("#d2-qty").Input("0");
        cut.Find("#draft-title").Change("");
        Confirm(cut).Click();
        cut.WaitForAssertion(() => Assert.Equal("Quantity: must be greater than zero", cut.FindAll(".line-item")[2].QuerySelector("p.field-error")!.TextContent));
        Assert.Equal("is required", Text(cut, "#draft-title-error"));
        Assert.Empty(await s.Quotes.ListAsync(ct: Ct));

        foreach (var i in new[] { 1, 2 })
        {
            cut.Find($"#d{i}-include").Change(false);
        }

        Assert.True(Confirm(cut).HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("en-GB", "This is not a draft of a quotation from AI Workflow Toolkit.", "Update Quotation Calculator.", "The place: rows[0].quantity", "The file is too large.")]
    [InlineData("fi-FI", "Tämä ei ole Tekoälytyönkulut-sovelluksessa tehty tarjouksen luonnos.", "Päivitä Tarjouslaskuri.", "Kohta: rows[0].quantity", "Tiedosto on liian suuri.")]
    public async Task A_wrong_file_is_explained_and_shows_no_preview(string language, string other, string version, string place, string tooLarge)
    {
        using var culture = new CultureScope(language);
        var cut = await OpenAsync(QuotationDraftFileTests.Example());
        cut.WaitForElement(".draft-preview");
        foreach (var (file, text) in new[]
        {
            (UnitCostFileTests.Example(), other),
            (QuotationDraftFileTests.Changed(n => n["version"] = 2), version),
            (QuotationDraftFileTests.Changed(n => n["rows"]![0]!["quantity"] = "0"), place),
            (new byte[(1024 * 1024) + 1], tooLarge),
        })
        {
            Upload(cut, file);
            cut.WaitForAssertion(() => Assert.Contains(text, Text(cut, "#draft-file-error"), StringComparison.Ordinal));
            Assert.Empty(cut.FindAll(".draft-preview"));
        }
    }
}
