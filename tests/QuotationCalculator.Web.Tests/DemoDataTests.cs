using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

public sealed class DemoDataTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Seeded(CompanySettings Settings, List<VatRate> VatRates, List<Customer> Customers, List<Quotation> Quotes);

    private static async Task<Seeded> SeedAsync(string language)
    {
        await using var s = new TestServices();
        await using var db = await s.DbFactory.CreateDbContextAsync(Ct);
        // An unconfigured company, as on the first start, so that the sample company details are filled in.
        (await db.Settings.SingleAsync(Ct)).CompanyName = string.Empty;
        await db.SaveChangesAsync(Ct);
        await DemoData.SeedAsync(db, s.Clock, s.Hasher, includeUsers: true, language, Ct);

        await using var read = await s.DbFactory.CreateDbContextAsync(Ct);
        return new Seeded(
            await read.Settings.SingleAsync(Ct),
            await read.VatRates.OrderBy(v => v.SortOrder).ToListAsync(Ct),
            await read.Customers.OrderBy(c => c.Id).ToListAsync(Ct),
            await read.Quotations.Include(q => q.Lines).Include(q => q.Scenarios).Include(q => q.Customer).OrderBy(q => q.Number).ToListAsync(Ct));
    }

    [Fact]
    public async Task The_english_demo_data_stays_as_it_was()
    {
        var en = await SeedAsync("en");

        Assert.StartsWith("Payment term 14 days net.", en.Settings.DefaultTerms, StringComparison.Ordinal);
        Assert.Contains("Business ID", en.Settings.PdfFooter, StringComparison.Ordinal);
        Assert.Equal("General rate (example)", en.VatRates[0].Name);
        var main = en.Quotes.Single(q => q.Title == "Meeting room renovation");
        Assert.Equal(("Harbor Logistics Ltd", "en", "en"), (main.Customer!.Name, main.Customer.Language, main.Language));
        Assert.Equal("Acoustic wall panels, 600 × 1200 mm", main.Lines[0].Description);
        Assert.Equal("Supplier prices +8 %", main.Scenarios.OrderBy(x => x.SortOrder).First().Name);
    }

    [Fact]
    public async Task The_finnish_demo_data_is_a_translation_of_the_english_one()
    {
        var en = await SeedAsync("en");
        var fi = await SeedAsync("fi");

        // The same records: numbers, statuses, dates, amounts, rows and scenarios.
        static object Shape(Quotation q) => new
        {
            q.Number,
            q.Status,
            q.IssueDate,
            q.ValidUntil,
            q.DiscountType,
            q.DiscountValue,
            q.NetTotal,
            q.TotalIncludingVat,
            q.Profit,
            q.MarginPercent,
            Lines = string.Join(";", q.Lines.OrderBy(l => l.SortOrder).Select(l => $"{l.Kind} {l.Quantity} {l.UnitCost} {l.Pricing} {l.PricingValue} {l.DiscountPercent} {l.VatRatePercent}")),
            Scenarios = string.Join(";", q.Scenarios.OrderBy(x => x.SortOrder).Select(x => $"{x.CostChangePercent} {x.PriceChangePercent} {x.OverrideDiscount} {x.DiscountType}")),
        };
        Assert.Equal(en.Quotes.Select(Shape), fi.Quotes.Select(Shape));
        Assert.Equal(en.VatRates.Select(v => (v.RatePercent, v.IsDefault)), fi.VatRates.Select(v => (v.RatePercent, v.IsDefault)));
        Assert.Equal(en.Customers.Select(c => (c.BusinessId, c.ContactPerson, c.Email)), fi.Customers.Select(c => (c.BusinessId, c.ContactPerson, c.Email)));

        // In Finnish: the company texts, the VAT rate names and the main quotation for a Finnish customer.
        Assert.StartsWith("Maksuehto 14 päivää netto.", fi.Settings.DefaultTerms, StringComparison.Ordinal);
        Assert.Equal(SuiteCashflow.PaymentTermDays(en.Settings.DefaultTerms), SuiteCashflow.PaymentTermDays(fi.Settings.DefaultTerms));
        Assert.Contains("Y-tunnus", fi.Settings.PdfFooter, StringComparison.Ordinal);
        Assert.EndsWith("Suomi", fi.Settings.Address, StringComparison.Ordinal);
        Assert.Equal(["Yleinen verokanta (esimerkki)", "Alennettu verokanta (esimerkki)", "Alennettu verokanta (esimerkki)", "Nollaverokanta"], fi.VatRates.Select(v => v.Name));
        var main = fi.Quotes.Single(q => q.Title == "Neuvotteluhuoneen remontti");
        Assert.Equal(("Satamalogistiikka Oy", "fi", "fi"), (main.Customer!.Name, main.Customer.Language, main.Language));
        Assert.Equal(["Akustiikkapaneelit, 600 × 1200 mm", "Sähkösäätöinen neuvottelupöytä 2400 mm", "Ergonominen neuvottelutuoli", "Asennus, 2 asentajaa", "Kuljetus ja jätehuolto"],
            main.Lines.OrderBy(l => l.SortOrder).Select(l => l.Description));
        Assert.Equal(["kpl", "kpl", "kpl", "h", "erä"], main.Lines.OrderBy(l => l.SortOrder).Select(l => l.Unit));
        Assert.StartsWith("Kiitos tarjouspyynnöstänne.", main.Introduction, StringComparison.Ordinal);
        Assert.Equal(["Toimittajan hinnat +8 %", "Ei alennusta, hinnat −3 %"], main.Scenarios.OrderBy(x => x.SortOrder).Select(x => x.Name));
        Assert.StartsWith("Asiakas pyysi isoa alennusta.", fi.Quotes.Single(q => q.Status == QuoteStatus.Draft).InternalNotes, StringComparison.Ordinal);
        Assert.All(fi.Quotes, q => Assert.Equal("fi", q.Language));
    }

    [Fact]
    public async Task The_demo_data_language_setting_chooses_the_finnish_demo_data()
    {
        await using var app = new AppFactory { Settings = new Dictionary<string, string> { ["QuotationCalculator:DemoDataLanguage"] = "fi" } };
        _ = app.Client();
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(Ct);

        Assert.Contains(await db.Quotations.Select(q => q.Title).ToListAsync(Ct), t => t == "Neuvotteluhuoneen remontti");
        Assert.Equal("Yleinen verokanta (esimerkki)", (await db.VatRates.SingleAsync(v => v.IsDefault, Ct)).Name);
    }
}
