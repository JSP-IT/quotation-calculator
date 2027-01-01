using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Data;

/// <summary>
/// Sample company, customers and quotations for trying the application. The VAT rates are examples only: check the
/// rates that apply to your business before using them. The data is the same in both languages: in Finnish the
/// company details, VAT rate names and texts are Finnish, and the main quotation is for a Finnish customer.
/// </summary>
public static class DemoData
{
    public const string AdminEmail = "admin@example.com";
    public const string AdminPassword = "admin-demo-2026";
    public const string UserEmail = "user@example.com";
    public const string UserPassword = "user-demo-2026";

    public static async Task SeedAsync(AppDbContext db, TimeProvider clock, IPasswordHasher<AppUser>? hasher, bool includeUsers,
        string language = Localizer.English, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clock);
        var fi = language == Localizer.Finnish;
        string T(string finnish, string english) => fi ? finnish : english;
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

        AppUser? admin = null;
        if (includeUsers && hasher is not null)
        {
            admin = new AppUser { Email = AdminEmail, DisplayName = "Aino Admin", Role = UserRole.Admin, CreatedAt = now };
            admin.PasswordHash = hasher.HashPassword(admin, AdminPassword);
            var user = new AppUser { Email = UserEmail, DisplayName = "Ville Myyjä", Role = UserRole.User, CreatedAt = now };
            user.PasswordHash = hasher.HashPassword(user, UserPassword);
            db.Users.AddRange(admin, user);
        }

        var settings = await db.Settings.SingleOrDefaultAsync(ct) ?? db.Settings.Add(new CompanySettings()).Entity;
        if (string.IsNullOrWhiteSpace(settings.CompanyName))
        {
            // Only an unconfigured company gets the sample details; a real company name means real details.
            settings.CompanyName = "Kivijärvi Interiors Oy";
            settings.BusinessId = "1234567-8";
            settings.Address = T("Satamakatu 12\n00160 Helsinki\nSuomi", "Satamakatu 12\n00160 Helsinki\nFinland");
            settings.Email = "sales@example.com";
            settings.Phone = "+358 40 123 4567";
            settings.Website = "www.example.com";
            settings.DefaultTerms = T(
                "Maksuehto 14 päivää netto. Hinnat ilman arvonlisäveroa, ellei toisin mainita. Toimitus 3–4 viikon kuluessa tilausvahvistuksesta.",
                "Payment term 14 days net. Prices exclude VAT unless otherwise stated. Delivery within 3–4 weeks of order confirmation.");
            settings.PdfFooter = T("Kivijärvi Interiors Oy · Y-tunnus 1234567-8 · Satamakatu 12, 00160 Helsinki",
                "Kivijärvi Interiors Oy · Business ID 1234567-8 · Satamakatu 12, 00160 Helsinki");
        }

        settings.ConcurrencyStamp = Guid.NewGuid().ToString("N");

        if (!await db.VatRates.AnyAsync(ct))
        {
            db.VatRates.AddRange(
                new VatRate { Name = T("Yleinen verokanta (esimerkki)", "General rate (example)"), RatePercent = 25.5m, IsDefault = true, SortOrder = 0 },
                new VatRate { Name = T("Alennettu verokanta (esimerkki)", "Reduced rate (example)"), RatePercent = 14m, SortOrder = 1 },
                new VatRate { Name = T("Alennettu verokanta (esimerkki)", "Reduced rate (example)"), RatePercent = 13.5m, SortOrder = 2 },
                new VatRate { Name = T("Nollaverokanta", "Zero rate"), RatePercent = 0m, SortOrder = 3 });
        }

        var harbor = new Customer
        {
            Name = T("Satamalogistiikka Oy", "Harbor Logistics Ltd"),
            BusinessId = "2345678-9",
            ContactPerson = "Emma Lindqvist",
            Email = "emma.lindqvist@example.com",
            Phone = "+358 50 765 4321",
            Address = T("Halli 4\n00980 Helsinki", "Hangar 4\n00980 Helsinki"),
            Language = fi ? Localizer.Finnish : Localizer.English,
            CreatedAt = now,
            UpdatedAt = now,
        };
        var bakery = new Customer
        {
            Name = "Leipomo Ruiskukka Oy",
            BusinessId = "3456789-0",
            ContactPerson = "Matti Virtanen",
            Email = "matti@example.com",
            Address = "Kauppakatu 3\n40100 Jyväskylä",
            Language = "fi",
            CreatedAt = now,
            UpdatedAt = now,
        };
        var studio = new Customer
        {
            Name = "Studio Aalto Design",
            ContactPerson = "Sofia Aalto",
            Email = "sofia@example.com",
            Address = "Eerikinkatu 20\n00100 Helsinki",
            Language = "fi",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Customers.AddRange(harbor, bakery, studio);
        await db.SaveChangesAsync(ct);

        var existingNumbers = await db.Quotations.CountAsync(ct);
        var number = existingNumbers + 1;
        Quotation Quote(string title, Customer customer, QuoteStatus status, int daysAgo, DiscountType discountType, decimal discount, params QuoteLine[] lines)
        {
            var issued = today.AddDays(-daysAgo);
            var q = new Quotation
            {
                Number = $"{settings.QuoteNumberPrefix}-{issued.Year}-{number++:0000}",
                Title = title,
                CustomerId = customer.Id,
                Status = status,
                IssueDate = issued,
                ValidUntil = issued.AddDays(settings.ValidityDays),
                Language = customer.Language,
                CurrencyCode = settings.CurrencyCode,
                CurrencyDecimals = settings.CurrencyDecimals,
                DiscountType = discountType,
                DiscountValue = discount,
                Terms = settings.DefaultTerms,
                CreatedById = admin?.Id,
                CreatedAt = now.AddDays(-daysAgo),
                UpdatedAt = now.AddDays(-daysAgo),
                Lines = [.. lines.Select((l, i) => { l.SortOrder = i; return l; })],
            };
            return q;
        }

        static QuoteLine Line(LineKind kind, string description, decimal qty, string unit, decimal cost, PricingMethod pricing, decimal value, decimal discount = 0m, decimal vat = 25.5m) =>
            new() { Kind = kind, Description = description, Quantity = qty, Unit = unit, UnitCost = cost, Pricing = pricing, PricingValue = value, DiscountPercent = discount, VatRatePercent = vat };

        var pcs = T("kpl", "pcs");
        var office = Quote(T("Neuvotteluhuoneen remontti", "Meeting room renovation"), harbor, QuoteStatus.Sent, 6, DiscountType.Percent, 5m,
            Line(LineKind.Material, T("Akustiikkapaneelit, 600 × 1200 mm", "Acoustic wall panels, 600 × 1200 mm"), 24m, pcs, 38.90m, PricingMethod.Markup, 35m),
            Line(LineKind.Product, T("Sähkösäätöinen neuvottelupöytä 2400 mm", "Height-adjustable meeting table 2400 mm"), 1m, pcs, 1180m, PricingMethod.Margin, 22m),
            Line(LineKind.Product, T("Ergonominen neuvottelutuoli", "Ergonomic meeting chair"), 10m, pcs, 142.50m, PricingMethod.Markup, 30m, discount: 10m),
            Line(LineKind.Labor, T("Asennus, 2 asentajaa", "Installation, 2 installers"), 14m, "h", 34m, PricingMethod.FixedPrice, 62m),
            Line(LineKind.Service, T("Kuljetus ja jätehuolto", "Delivery and waste removal"), 1m, T("erä", "lot"), 180m, PricingMethod.FixedPrice, 240m));
        office.Introduction = T("Kiitos tarjouspyynnöstänne. Tarjoamme neuvotteluhuoneenne remontin paikan päällä sovitulla tavalla.",
            "Thank you for your enquiry. We are pleased to offer the renovation of your meeting room as discussed on site.");
        office.Scenarios =
        [
            new QuoteScenario { SortOrder = 0, Name = T("Toimittajan hinnat +8 %", "Supplier prices +8 %"), CostChangePercent = 8m },
            new QuoteScenario { SortOrder = 1, Name = T("Ei alennusta, hinnat −3 %", "No discount, prices −3 %"), PriceChangePercent = -3m, OverrideDiscount = true, DiscountType = DiscountType.None },
        ];

        var bakeryQuote = Quote("Myymälän kalustus ja valaistus", bakery, QuoteStatus.Accepted, 32, DiscountType.Amount, 150m,
            Line(LineKind.Product, "Myyntitiski, tammi 3000 mm", 1m, "kpl", 2450m, PricingMethod.Markup, 28m),
            Line(LineKind.Material, "LED-kiskovalaisin", 12m, "kpl", 64.20m, PricingMethod.Markup, 40m),
            Line(LineKind.Labor, "Asennustyö", 16m, "h", 34m, PricingMethod.FixedPrice, 58m),
            Line(LineKind.Service, "Suunnittelu ja 3D-mallinnus", 6m, "h", 0m, PricingMethod.FixedPrice, 85m));
        bakeryQuote.Introduction = "Kiitos tarjouspyynnöstänne. Tarjoamme myymälän kalustuksen ja valaistuksen seuraavasti.";

        var studioQuote = Quote("Työpisteiden akustiikkaratkaisu", studio, QuoteStatus.Draft, 1, DiscountType.Percent, 12m,
            Line(LineKind.Product, "Työpistesermi, akustinen", 8m, "kpl", 289m, PricingMethod.Markup, 15m),
            Line(LineKind.Material, "Kattoabsorberi 1200 × 1200 mm", 10m, "kpl", 96m, PricingMethod.Markup, 12m),
            Line(LineKind.Labor, "Asennus", 10m, "h", 34m, PricingMethod.FixedPrice, 45m));
        studioQuote.InternalNotes = T("Asiakas pyysi isoa alennusta. Kate jää alle minimin – tarkista ennen lähettämistä.",
            "Customer asked for a large discount. Margin is below our minimum — check before sending.");

        foreach (var q in new[] { office, bakeryQuote, studioQuote })
        {
            var result = PricingEngine.Calculate(QuoteMapper.ToInput(q));
            q.NetTotal = result.NetTotal;
            q.TotalIncludingVat = result.TotalIncludingVat;
            q.Profit = result.Profit;
            q.MarginPercent = result.MarginPercent is { } m ? Math.Round(m, 4, MidpointRounding.AwayFromZero) : null;
        }

        db.Quotations.AddRange(office, bakeryQuote, studioQuote);
        await QuoteNumbers.RecordAsync(db, QuoteNumbers.Of([office, bakeryQuote, studioQuote]), ct);
        await db.SaveChangesAsync(ct);
    }
}
