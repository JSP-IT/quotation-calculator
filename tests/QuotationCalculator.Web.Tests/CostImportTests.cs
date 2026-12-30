using System.Security.Claims;
using System.Text.Json.Nodes;
using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages.Quotes;
using QuotationCalculator.Web.Localization;
using TestContext = Xunit.TestContext;

namespace QuotationCalculator.Web.Tests;

/// <summary>Importing unit costs into a draft quotation: the rules of the server.</summary>
public sealed class CostImportServiceTests : IAsyncLifetime
{
    private const string Hour = "6b0f6f0e-3c1d-4a53-9a55-0d6f3c0a7b11";
    private const string Workshop = "c2a4a1de-7f0b-4b0e-8f43-5b7c1f6f2e22";
    private const string Packing = "0e9d3b7a-52c6-4d1f-b7a8-91c4e2d5a333";

    private readonly TestServices s = new();
    private CostImportService import = default!;
    private int user;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static UnitCostFile Example => UnitCostFileTests.Read(UnitCostFileTests.Example());

    /// <summary>The example exported a day later with another cost for the installation hour.</summary>
    private static UnitCostFile Newer => UnitCostFileTests.Read(UnitCostFileTests.Changed(n =>
    {
        n["exportedAt"] = "2026-12-31T09:15:00Z";
        n["costs"]![0]!["unitCost"] = "35.5000";
    }));

    private static UnitCostFile WithVat(string? rate) => UnitCostFileTests.Read(UnitCostFileTests.Changed(n =>
        n["costs"]![1]!["tax"] = new JsonObject { ["vatIncluded"] = true, ["vatRatePercent"] = rate }));

    public async ValueTask InitializeAsync()
    {
        import = new CostImportService(s.DbFactory, s.Quotes, s.Settings, s.Clock);
        user = (await s.Users.CreateAsync(new UserInput("aino@example.com", "Aino", UserRole.User, "long enough password"), Ct)).Value!.Id;
        await s.Settings.SaveVatRateAsync(new VatRate { Name = "Standard", RatePercent = 25.5m, IsDefault = true }, Ct);
    }

    public ValueTask DisposeAsync() => s.DisposeAsync();

    private async Task<Quotation> SavedAsync(QuoteStatus status = QuoteStatus.Draft, string currency = "EUR")
    {
        var quote = TestServices.SampleQuote();
        (quote.Status, quote.CurrencyCode) = (status, currency);
        return await GetAsync((await s.Quotes.SaveAsync(quote, null, Ct)).Value);
    }

    private async Task<Quotation> GetAsync(int id) => (await s.Quotes.GetAsync(id, Ct))!;

    private Task<ServiceResult<int>> ImportAsync(Quotation quote, UnitCostFile file, bool? removeVat, params CostChoice[] choices) =>
        import.ImportAsync(quote.Id, quote.ConcurrencyStamp, file, choices, removeVat, user, Ct);

    private async Task RefusedAsync(string code, Quotation quote, UnitCostFile file, bool? removeVat, params CostChoice[] choices)
    {
        var before = await GetAsync(quote.Id);
        var result = await ImportAsync(quote, file, removeVat, choices);
        Assert.Equal(code, Assert.Single(result.Errors).Code);
        var after = await GetAsync(quote.Id);
        Assert.Equal(before.ConcurrencyStamp, after.ConcurrencyStamp);
        Assert.Equal(before.Lines.Select(l => (l.Id, l.UnitCost)), after.Lines.Select(l => (l.Id, l.UnitCost)));
    }

    [Fact]
    public async Task A_new_row_gets_the_cost_as_its_cost_and_a_price_from_the_default_markup()
    {
        var quote = await SavedAsync();
        var result = await ImportAsync(quote, Example, null, new CostChoice(Hour, null), new CostChoice(Packing, null));
        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Value);

        var saved = await GetAsync(quote.Id);
        Assert.Equal(4, saved.Lines.Count);
        var hour = saved.Lines[2];
        Assert.Equal((LineKind.Labor, "Installation hour", 1m, "h", 33.3571m), (hour.Kind, hour.Description, hour.Quantity, hour.Unit, hour.UnitCost));
        Assert.Equal((PricingMethod.Markup, 25m, 25.5m), (hour.Pricing, hour.PricingValue, hour.VatRatePercent));
        Assert.Equal(41.70m, PricingEngine.UnitPrice(QuoteMapper.ToLineInput(hour), new RoundingOptions(2)));
        Assert.Equal(LineKind.Product, saved.Lines[3].Kind);

        // The row remembers where the cost came from and how it was calculated.
        var source = hour.CostSource!;
        Assert.Equal((Hour, "Workshop: current", 33.3571m, 4670m, 140m), (source.Id, source.Scenario, source.ImportedCost, source.MonthlyCost, source.UnitsPerMonth));
        Assert.Equal(["Fitter's salary", "Employer contributions", "Van leasing", "Business insurance"], source.Expenses);
        Assert.Equal((Example.ExportedAt, s.Clock.Now), (source.ExportedAt, source.ImportedAt));
        // Rows that were not chosen are as they were.
        Assert.All(saved.Lines[..2], l => Assert.Null(l.CostSource));
        Assert.Equal(200m, saved.Lines[0].UnitCost);
    }

    [Fact]
    public async Task Updating_a_row_changes_its_cost_and_nothing_else()
    {
        var quote = await SavedAsync();
        Assert.True((await ImportAsync(quote, Example, null, new CostChoice(Hour, quote.Lines[1].Id))).Succeeded);

        var line = (await GetAsync(quote.Id)).Lines[1];
        Assert.Equal((33.3571m, Hour), (line.UnitCost, line.CostSource!.Id));
        Assert.Equal(("Installation", 10m, "h", PricingMethod.FixedPrice, 55m, 24m), (line.Description, line.Quantity, line.Unit, line.Pricing, line.PricingValue, line.VatRatePercent));
        Assert.Equal(2, (await GetAsync(quote.Id)).Lines.Count);
    }

    [Fact]
    public async Task The_same_cost_is_not_added_twice_without_saying_so()
    {
        var quote = await SavedAsync();
        Assert.True((await ImportAsync(quote, Example, null, new CostChoice(Hour, null))).Succeeded);
        quote = await GetAsync(quote.Id);
        Assert.Equal(CostMatch.Same, CostImportService.Match(quote, Example, Example.Costs[0], false).Match);

        await RefusedAsync(ErrorCodes.AlreadyImported, quote, Example, null, new CostChoice(Hour, null));
        await RefusedAsync(ErrorCodes.AlreadyImported, quote, Example, null, new CostChoice(Hour, quote.Lines[0].Id));
        await RefusedAsync(ErrorCodes.RowChosenTwice, quote, Example, null, new CostChoice(Workshop, null), new CostChoice(Workshop, null));
        // The refusal is for the whole import, also for the cost that is new.
        await RefusedAsync(ErrorCodes.AlreadyImported, quote, Example, null, new CostChoice(Workshop, null), new CostChoice(Hour, null));

        Assert.True((await ImportAsync(quote, Example, null, new CostChoice(Hour, null, AllowSecondRow: true))).Succeeded);
        Assert.Equal(2, (await GetAsync(quote.Id)).Lines.Count(l => l.CostSource?.Id == Hour));
    }

    [Fact]
    public async Task A_cost_is_matched_to_the_row_that_has_it()
    {
        var quote = await SavedAsync();
        CostMatch Match(UnitCostFile file) => CostImportService.Match(quote, file, file.Costs[0], false).Match;
        Assert.Equal(CostMatch.New, Match(Example));

        Assert.True((await ImportAsync(quote, Example, null, new CostChoice(Hour, null))).Succeeded);
        quote = await GetAsync(quote.Id);
        Assert.Equal((CostMatch.Same, CostMatch.Changed), (Match(Example), Match(Newer)));

        // The person changed the cost of the row after the import.
        quote.Lines[2].UnitCost = 40m;
        Assert.True((await s.Quotes.SaveAsync(quote, user, Ct)).Succeeded);
        quote = await GetAsync(quote.Id);
        Assert.Equal((CostMatch.ChangedByHand, CostMatch.Changed), (Match(Example), Match(Newer)));

        // The row found by the match is updated in place.
        Assert.True((await ImportAsync(quote, Newer, null, new CostChoice(Hour, quote.Lines[2].Id))).Succeeded);
        quote = await GetAsync(quote.Id);
        Assert.Equal((3, 35.5m), (quote.Lines.Count, quote.Lines[2].UnitCost));
        Assert.Equal((CostMatch.Newer, CostMatch.Same), (Match(Example), Match(Newer)));
    }

    [Theory]
    [InlineData(QuoteStatus.Sent)]
    [InlineData(QuoteStatus.Accepted)]
    [InlineData(QuoteStatus.Rejected)]
    public async Task Only_a_draft_takes_costs(QuoteStatus status)
    {
        var quote = await SavedAsync(status);
        await RefusedAsync(ErrorCodes.NotDraft, quote, Example, null, new CostChoice(Hour, null));
    }

    [Fact]
    public async Task A_quotation_that_someone_else_saved_or_sent_after_the_preview_is_not_changed()
    {
        var seen = await SavedAsync();
        var other = await GetAsync(seen.Id);
        other.Status = QuoteStatus.Sent;
        Assert.True((await s.Quotes.SaveAsync(other, null, Ct)).Succeeded);
        await RefusedAsync(ErrorCodes.Concurrency, seen, Example, null, new CostChoice(Hour, null));
    }

    [Fact]
    public async Task Vat_needs_a_decision_and_a_known_rate()
    {
        var quote = await SavedAsync();
        await RefusedAsync(ErrorCodes.VatNotChosen, quote, WithVat("25.5"), null, new CostChoice(Workshop, null));
        await RefusedAsync(ErrorCodes.VatRateUnknown, quote, WithVat(null), true, new CostChoice(Workshop, null));
        // A cost that includes no VAT needs no decision, although another cost of the file does.
        Assert.True((await ImportAsync(quote, WithVat("25.5"), null, new CostChoice(Hour, null))).Succeeded);

        quote = await GetAsync(quote.Id);
        Assert.True((await ImportAsync(quote, WithVat("25.5"), true, new CostChoice(Workshop, null))).Succeeded);
        var line = (await GetAsync(quote.Id)).Lines[^1];
        Assert.Equal(8.5316m, line.UnitCost); // 10.7072 / 1.255
        Assert.Equal((10.7072m, true, true), (line.CostSource!.UnitCost, line.CostSource.VatIncluded, line.CostSource.VatRemoved));
    }

    [Fact]
    public async Task Currency_choices_and_people_are_checked()
    {
        await RefusedAsync(ErrorCodes.OtherCurrency, await SavedAsync(currency: "SEK"), Example, null, new CostChoice(Hour, null));

        var quote = await SavedAsync();
        await RefusedAsync(ErrorCodes.NothingChosen, quote, Example, null);
        await RefusedAsync(ErrorCodes.NotFound, quote, Example, null, new CostChoice("unknown", null));
        await RefusedAsync(ErrorCodes.NotFound, quote, Example, null, new CostChoice(Hour, 999999));
        await RefusedAsync(ErrorCodes.RowChosenTwice, quote, Example, null, new CostChoice(Hour, quote.Lines[0].Id), new CostChoice(Workshop, quote.Lines[0].Id));

        async Task<string> CodeFor(int? person) =>
            Assert.Single((await import.ImportAsync(quote.Id, quote.ConcurrencyStamp, Example, [new CostChoice(Hour, null)], null, person, Ct)).Errors).Code;
        Assert.Equal(ErrorCodes.NotAllowed, await CodeFor(null));
        Assert.Equal(ErrorCodes.NotAllowed, await CodeFor(4711));
        Assert.True((await s.Users.SetActiveAsync(user, false, Ct)).Succeeded);
        Assert.Equal(ErrorCodes.NotAllowed, await CodeFor(user));
        Assert.Equal(2, (await GetAsync(quote.Id)).Lines.Count);
    }

    [Fact]
    public async Task A_copy_of_the_quotation_keeps_the_source()
    {
        var quote = await SavedAsync();
        Assert.True((await ImportAsync(quote, Example, null, new CostChoice(Hour, null))).Succeeded);
        var copy = await s.Quotes.DuplicateAsync(quote.Id, user, "copy", Ct);
        Assert.Equal(Hour, (await GetAsync(copy.Value)).Lines[2].CostSource!.Id);
    }

    [Fact]
    public async Task The_migration_keeps_the_rows_of_an_older_database()
    {
        var path = Path.Combine(Path.GetTempPath(), $"qc-old-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path};Pooling=False;Foreign Keys=False").Options;
            await using var db = new AppDbContext(options);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("EndedSessions", Ct);
            var columns = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('QuoteLines') WHERE \"notnull\" = 1 AND pk = 0").ToListAsync(Ct);
            var names = string.Join(", ", columns.Select(c => $"\"{c}\""));
#pragma warning disable EF1002 // The names come from the schema itself.
            await db.Database.ExecuteSqlRawAsync($"INSERT INTO QuoteLines ({names}) VALUES ({string.Join(", ", columns.Select(_ => "'7'"))})", [], Ct);
#pragma warning restore EF1002

            await migrator.MigrateAsync(cancellationToken: Ct);

            var line = await db.Set<QuoteLine>().AsNoTracking().SingleAsync(Ct);
            Assert.Equal(("7", 7m), (line.Description, line.UnitCost));
            Assert.Null(line.CostSource);

            // The row's own id is the id that it had when the column was added.
            Assert.Equal(line.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), line.RowRef);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}

/// <summary>"Import costs" in the quotation editor.</summary>
public sealed class CostImportPageTests : BunitContext
{
    private readonly TestServices s = new();
    private readonly CultureScope culture = new("en-GB");

    public CostImportPageTests()
    {
        Services.AddSingleton<Localizer>();
        Services.AddSingleton(s.Settings);
        Services.AddSingleton(s.Customers);
        Services.AddSingleton(s.Quotes);
        Services.AddSingleton<TimeProvider>(s.Clock);
        Services.AddSingleton(new QuotationCalculator.Web.Suite.SuiteSettings());
        Services.AddSingleton(new CostImportService(s.DbFactory, s.Quotes, s.Settings, s.Clock));
        JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = AddAuthorization();
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"));
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<QuoteEditor> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim().StartsWith(text, StringComparison.Ordinal));

    private static void Upload(IRenderedComponent<QuoteEditor> cut, byte[] file) =>
        cut.FindComponent<CostImport>().FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>()
            .UploadFiles(InputFileContent.CreateFromBinary(file, "unit-costs.json"));

    private async Task<(IRenderedComponent<QuoteEditor> Cut, int Id)> OpenAsync(QuoteStatus status = QuoteStatus.Draft)
    {
        var ct = TestContext.Current.CancellationToken;
        await s.Users.CreateAsync(new UserInput("aino@example.com", "Aino", UserRole.User, "long enough password"), ct);
        await s.Settings.SaveVatRateAsync(new VatRate { Name = "Standard", RatePercent = 25.5m, IsDefault = true }, ct);
        var quote = TestServices.SampleQuote();
        quote.Status = status;
        var id = (await s.Quotes.SaveAsync(quote, null, ct)).Value;
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));
        cut.WaitForElement("#l0-desc");
        return (cut, id);
    }

    [Fact]
    public async Task The_preview_shows_the_effect_and_only_the_button_saves()
    {
        var ct = TestContext.Current.CancellationToken;
        var (cut, id) = await OpenAsync();
        Button(cut, "Import costs").Click();
        Upload(cut, UnitCostFileTests.Example());
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".cost-item").Count));
        Assert.Contains("3 costs from the scenario Workshop: current", cut.Find(".cost-import [role=status]").TextContent, StringComparison.Ordinal);
        Assert.Contains("€4,670.00 per month ÷ 140 h", cut.FindAll(".cost-item")[0].TextContent, StringComparison.Ordinal);

        // A new row by default: cost and selling price are separate figures.
        var result = cut.FindAll(".cost-result")[0].TextContent;
        Assert.Contains("€33.3571", result, StringComparison.Ordinal);
        Assert.Contains("€41.70", result, StringComparison.Ordinal);
        Assert.Contains("markup 25%", result, StringComparison.Ordinal);

        // Update the installation row with the first cost, leave the second out, add the third.
        var lineId = (await s.Quotes.GetAsync(id, ct))!.Lines[1].Id;
        cut.Find("#cost-0").Change($"line-{lineId}");
        cut.Find("#cost-1").Change("skip");
        Assert.Contains("before €30.00", cut.FindAll(".cost-result")[0].InnerHtml, StringComparison.Ordinal);
        Assert.Contains("fixed price", cut.FindAll(".cost-result")[0].TextContent, StringComparison.Ordinal);
        Assert.Equal(2, (await s.Quotes.GetAsync(id, ct))!.Lines.Count);

        Button(cut, "Import (2)").Click();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".line-item").Count));
        Assert.Empty(cut.FindAll(".cost-import"));
        Assert.Contains("Costs imported to 2 rows and saved.", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Cost from Expense Calculator: Installation hour", cut.FindAll(".line-cost-source summary")[0].TextContent, StringComparison.Ordinal);
        var saved = (await s.Quotes.GetAsync(id, ct))!;
        Assert.Equal([200m, 33.3571m, 1.1357m], saved.Lines.Select(l => l.UnitCost));
        Assert.Equal(55m, saved.Lines[1].PricingValue);

        // The same file again: the costs that are there are left out unless a second row is asked for.
        Button(cut, "Import costs").Click();
        Upload(cut, UnitCostFileTests.Example());
        cut.WaitForAssertion(() => Assert.Contains("Row 2 already has this cost.", cut.Markup, StringComparison.Ordinal));
        cut.Find("#cost-1").Change("skip");
        Assert.True(Button(cut, "Import (0)").HasAttribute("disabled"));
        cut.Find("#cost-0").Change("new");
        Assert.True(Button(cut, "Import (1)").HasAttribute("disabled"));
        cut.Find(".cost-item input[type=checkbox]").Change(true);
        Assert.False(Button(cut, "Import (1)").HasAttribute("disabled"));

        cut.Find(".cost-import").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".cost-import")));
        Assert.Equal(3, (await s.Quotes.GetAsync(id, ct))!.Lines.Count);
    }

    [Fact]
    public async Task Vat_must_be_decided_and_a_wrong_file_is_explained()
    {
        var (cut, _) = await OpenAsync();
        Button(cut, "Import costs").Click();
        Upload(cut, "{}"u8.ToArray());
        cut.WaitForAssertion(() => Assert.Contains("This is not a unit cost file", cut.Find("#costs-file-error").TextContent, StringComparison.Ordinal));
        Assert.Empty(cut.FindAll(".cost-item"));

        Upload(cut, UnitCostFileTests.Changed(n =>
        {
            n["costs"]![0]!["name"] = "<b>Hour</b>";
            n["costs"]![0]!["tax"] = new JsonObject { ["vatIncluded"] = true, ["vatRatePercent"] = "25" };
        }));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".cost-vat input[type=radio]").Count));
        Assert.Empty(cut.FindAll(".cost-vat input[checked]"));
        Assert.Empty(cut.FindAll(".cost-item b"));
        Assert.True(Button(cut, "Import (3)").HasAttribute("disabled"));
        cut.FindAll(".cost-vat input")[0].Change("on");
        Assert.False(Button(cut, "Import (3)").HasAttribute("disabled"));
        Assert.Contains("€26.6857", cut.FindAll(".cost-result")[0].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_currency_cannot_be_imported()
    {
        var (cut, _) = await OpenAsync();
        Button(cut, "Import costs").Click();
        Upload(cut, UnitCostFileTests.Changed(n => n["currency"] = "SEK"));
        cut.WaitForAssertion(() => Assert.Contains("The costs are in SEK and this quotation is in EUR", cut.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.StartsWith("Import (", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Only_a_saved_draft_offers_the_import()
    {
        var (cut, _) = await OpenAsync(QuoteStatus.Sent);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Contains("Import costs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unsaved_changes_must_be_saved_first()
    {
        var (cut, _) = await OpenAsync();
        cut.Find("#l0-desc").Input("Wall cabinets");
        Assert.True(Button(cut, "Import costs").HasAttribute("disabled"));
    }
}
