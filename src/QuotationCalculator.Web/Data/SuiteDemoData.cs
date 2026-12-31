using System.Globalization;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Data;

/// <summary>
/// The example data that the Business Suite adds to every app and removes again: customers, quotations and
/// colleagues of a fictitious small renovation company, dated relative to today. Every row it creates has
/// <c>IsDemo</c> set, and only those rows are ever removed. The colleagues are inactive users without a password or a
/// single sign-on subject, with addresses in the reserved <c>.invalid</c> domain, so nobody can sign in as them.
/// </summary>
public static class SuiteDemoData
{
    public const string EmailDomain = "demo.invalid";

    /// <summary>Put before the app's own quotation number format: DEMO-Q-2026-0001.</summary>
    public const string NumberPrefix = "DEMO-";

    /// <summary>The accepted quotation that the example data of other apps continues from.</summary>
    private const string ClubRoomFi = "Kerhohuoneen remontti";
    private const string ClubRoomEn = "Club room renovation";

    /// <summary>The id of the example quotation for the club room, or null when it is not there.</summary>
    public static async Task<int?> ClubRoomIdAsync(AppDbContext db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        return await db.Quotations.Where(q => q.IsDemo && (q.Title == ClubRoomFi || q.Title == ClubRoomEn))
            .OrderBy(q => q.Id).Select(q => (int?)q.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>The number of demo rows stored.</summary>
    public static async Task<int> CountAsync(AppDbContext db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        return await db.Users.CountAsync(u => u.IsDemo, ct)
            + await db.Customers.CountAsync(c => c.IsDemo, ct)
            + await db.Quotations.CountAsync(q => q.IsDemo, ct)
            + await db.QuoteLines.CountAsync(l => l.IsDemo, ct)
            + await db.QuoteScenarios.CountAsync(s => s.IsDemo, ct);
    }

    /// <summary>Removes the demo data, if any, and adds a fresh set in one transaction. Returns the number of demo rows.</summary>
    public static async Task<int> ReplaceAsync(AppDbContext db, int callerId, DateOnly today, TimeZoneInfo zone, DateTimeOffset now, string language,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await RemoveRowsAsync(db, ct);
        await AddRowsAsync(db, callerId, today, zone, now, language, ct);
        await transaction.CommitAsync(ct);
        return await CountAsync(db, ct);
    }

    /// <summary>Removes every demo row and nothing else, in one transaction.</summary>
    public static async Task RemoveAsync(AppDbContext db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await RemoveRowsAsync(db, ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Real quotations keep their place: a real quotation for a demo customer loses its customer, and one created by a
    /// demo user loses its creator, as when a user is removed. The concurrency stamp changes, so an editor that has the
    /// quotation open does not save the old customer back. Runs in the caller's transaction; the suite import uses it too.
    /// </summary>
    internal static async Task RemoveRowsAsync(AppDbContext db, CancellationToken ct)
    {
        var stamp = Guid.NewGuid().ToString("N");
        await db.Quotations.Where(q => !q.IsDemo && q.Customer != null && q.Customer.IsDemo)
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.CustomerId, (int?)null).SetProperty(q => q.ConcurrencyStamp, stamp), ct);
        await db.Quotations.Where(q => !q.IsDemo && q.CreatedBy != null && q.CreatedBy.IsDemo)
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.CreatedById, (int?)null), ct);

        // The rows and scenarios of a demo quotation are demo rows, also those saved again in the editor.
        await db.QuoteLines.Where(l => l.IsDemo || db.Quotations.Any(q => q.Id == l.QuotationId && q.IsDemo)).ExecuteDeleteAsync(ct);
        await db.QuoteScenarios.Where(s => s.IsDemo || db.Quotations.Any(q => q.Id == s.QuotationId && q.IsDemo)).ExecuteDeleteAsync(ct);
        await db.QuoteLinks.Where(l => db.Quotations.Any(q => q.Id == l.QuotationId && q.IsDemo)).ExecuteDeleteAsync(ct);
        await db.Quotations.Where(q => q.IsDemo).ExecuteDeleteAsync(ct);
        await db.Customers.Where(c => c.IsDemo).ExecuteDeleteAsync(ct);
        await db.Users.Where(u => u.IsDemo).ExecuteDeleteAsync(ct);
    }

    private static async Task AddRowsAsync(AppDbContext db, int callerId, DateOnly today, TimeZoneInfo zone, DateTimeOffset now, string language,
        CancellationToken ct)
    {
        var en = language == Localizer.English;
        string T(string fi, string english) => en ? english : fi;
        var settings = await db.Settings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new CompanySettings();

        // Times of the day in the zone: earlier days at the given hour, today at a fraction of the time gone by, so
        // nothing is ever in the future.
        var startOfToday = Suite.SuiteFeed.StartOfDay(today, zone);
        DateTimeOffset At(int days, int hour, double fractionToday)
        {
            if (days == 0)
            {
                return startOfToday + ((now > startOfToday ? now - startOfToday : TimeSpan.Zero) * fractionToday);
            }

            var local = today.AddDays(days).ToDateTime(new TimeOnly(hour, 0));
            return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        }

        // Colleagues: inactive, without a password or a single sign-on subject.
        var colleagues = new List<AppUser?>();
        foreach (var name in new[] { "Maija Virtanen", "Juha Nieminen", "Anna Mäkinen" })
        {
            var email = Email(name);
            if (await db.Users.AnyAsync(u => u.Email == email, ct))
            {
                colleagues.Add(null);
                continue;
            }

            var user = new AppUser { Email = email, DisplayName = name, Role = UserRole.User, IsActive = false, CreatedAt = At(-400, 9, 0), IsDemo = true };
            db.Users.Add(user);
            colleagues.Add(user);
        }

        // The invented business IDs are those that Customer Management's example customers have: by them it finds the quotations.
        Customer Customer(string fi, string english, string contact, string address, string notesFi = "", string notesEn = "", string businessId = "") => new()
        {
            Name = T(fi, english),
            BusinessId = businessId,
            ContactPerson = contact,
            Email = Email(contact),
            Address = address,
            Notes = T(notesFi, notesEn),
            Language = language,
            CreatedAt = At(-300, 9, 0),
            UpdatedAt = At(-300, 9, 0),
            IsDemo = true,
        };

        Customer[] customers =
        [
            Customer("Asunto Oy Koivurinne", "Koivurinne Housing Company", "Anna Laine", "Koivurinteentie 4\n02100 Espoo",
                "Isännöitsijä hyväksyy tarjoukset hallituksen kokouksessa.", "The property manager approves quotations at the board meeting.", "0000001-9"),
            Customer("Tilitoimisto Numeropaja Oy", "Numeropaja Accounting Ltd", "Mikko Heikkinen", "Kauppakatu 12\n40100 Jyväskylä", businessId: "0000002-7"),
            Customer("Kahvila Pikkukuppi", "Pikkukuppi Café", "Sari Koskinen", "Hämeenkatu 20\n33200 Tampere",
                "Työt vain maanantaisin, kun kahvila on kiinni.", "Work on Mondays only, when the café is closed.", "0000003-5"),
            Customer("Hotelli Järvenhelmi", "Hotel Järvenhelmi", "Timo Järvinen", "Rantatie 1\n15140 Lahti"),
            Customer("Lakitoimisto Pykälä Oy", "Pykälä Law Office Ltd", "Elina Lehtonen", "Aleksanterinkatu 30\n00100 Helsinki"),
            Customer("Hammasklinikka Hymykuoppa Oy", "Hymykuoppa Dental Clinic Ltd", "Petri Salminen", "Yliopistonkatu 8\n20100 Turku"),
            Customer("Kuntosali Voimala Oy", "Voimala Gym Ltd", "Kaisa Mäkelä", "Teollisuuskatu 5\n90130 Oulu", businessId: "0000004-3"),
            Customer("Päiväkoti Satumetsä", "Satumetsä Day Care Centre", "Jari Hämäläinen", "Metsäpolku 3\n70100 Kuopio"),
        ];
        db.Customers.AddRange(customers);
        await db.SaveChangesAsync(ct);

        // Rows: what a small renovation and interiors company sells. The VAT rate is the Finnish general rate.
        QuoteLine Paint(decimal qty) => Line(LineKind.Material, T("Sisämaali, 9 l", "Interior wall paint, 9 l"), qty, T("kpl", "pcs"), 62m, PricingMethod.Markup, 30m);
        QuoteLine Painting(decimal hours) => Line(LineKind.Labor, T("Maalaustyö", "Painting work"), hours, "h", 34m, PricingMethod.FixedPrice, 58m);
        QuoteLine Fillers() => Line(LineKind.Material, T("Tasoitteet ja suojausmateriaalit", "Fillers and protective materials"), 1m, T("erä", "lot"), 140m, PricingMethod.Markup, 25m);
        QuoteLine Vinyl(decimal m2) => Line(LineKind.Material, T("Vinyylilankku, tammi", "Vinyl plank flooring, oak"), m2, "m²", 24.5m, PricingMethod.Markup, 35m);
        QuoteLine Flooring(decimal hours) => Line(LineKind.Labor, T("Lattia-asennus", "Floor installation"), hours, "h", 34m, PricingMethod.FixedPrice, 56m);
        QuoteLine Demolition(decimal hours) => Line(LineKind.Labor, T("Purkutyö", "Demolition work"), hours, "h", 30m, PricingMethod.FixedPrice, 52m);
        QuoteLine Panels(decimal qty) => Line(LineKind.Product, T("Akustiikkapaneeli 1200 × 600 mm", "Acoustic panel 1200 × 600 mm"), qty, T("kpl", "pcs"), 48m, PricingMethod.Markup, 40m);
        QuoteLine Ceiling(decimal m2) => Line(LineKind.Material, T("Akustinen alakattolevy", "Acoustic ceiling tiles"), m2, "m²", 19m, PricingMethod.Markup, 35m);
        QuoteLine Desks(decimal qty) => Line(LineKind.Product, T("Sähköpöytä 1600 × 800 mm", "Height-adjustable desk 1600 × 800 mm"), qty, T("kpl", "pcs"), 310m, PricingMethod.Margin, 25m);
        QuoteLine Chairs(decimal qty) => Line(LineKind.Product, T("Työtuoli, ergonominen", "Ergonomic office chair"), qty, T("kpl", "pcs"), 185m, PricingMethod.Markup, 30m, discount: 5m);
        QuoteLine Lights(decimal qty) => Line(LineKind.Product, T("LED-valaisin", "LED luminaire"), qty, T("kpl", "pcs"), 89m, PricingMethod.Markup, 35m);
        QuoteLine Electrical(decimal hours) => Line(LineKind.Labor, T("Sähköasennus (alihankinta)", "Electrical installation (subcontracted)"), hours, "h", 52m, PricingMethod.Markup, 15m);
        QuoteLine Installation(decimal hours) => Line(LineKind.Labor, T("Asennustyö", "Installation work"), hours, "h", 34m, PricingMethod.FixedPrice, 56m);
        QuoteLine Design(decimal hours) => Line(LineKind.Service, T("Suunnittelu ja mittaus", "Design and measurement"), hours, "h", 0m, PricingMethod.FixedPrice, 75m);
        QuoteLine Delivery() => Line(LineKind.Service, T("Kuljetus ja jätehuolto", "Delivery and waste removal"), 1m, T("erä", "lot"), 120m, PricingMethod.FixedPrice, 190m);

        var introduction = T("Kiitos tarjouspyynnöstänne. Tarjoamme työn seuraavasti.", "Thank you for your enquiry. We are pleased to offer the work as follows.");
        var terms = T("Maksuehto 14 päivää netto. Hinnat ilman arvonlisäveroa, ellei toisin mainita. Työ alkaa kahden viikon kuluessa tilauksesta.",
            "Payment term 14 days net. Prices exclude VAT unless otherwise stated. Work starts within two weeks of the order.");
        var quotes = new List<Quotation>();

        // The quotation is issued `issued` days from today (negative: in the past) and valid until `valid` days from
        // today. The quotation is the caller's (null) or one of the colleagues'.
        Quotation Quote(string fi, string english, int customer, QuoteStatus status, int issued, int valid, int? colleague, params QuoteLine[] lines)
        {
            var created = At(issued, 9, 0.3);
            var changed = status switch
            {
                QuoteStatus.Accepted => At(Math.Min(issued + 6, 0), 14, 0.8),
                QuoteStatus.Rejected => At(Math.Min(issued + 10, 0), 11, 0.7),
                QuoteStatus.Sent => At(issued, 10, 0.5),
                _ => created,
            };

            // The colleagues were saved with the customers, so they have their ids.
            var owner = colleague is { } i && colleagues[i] is { } user ? user.Id : callerId;
            var quote = new Quotation
            {
                Title = T(fi, english),
                CustomerId = customers[customer].Id,
                Status = status,
                IssueDate = today.AddDays(issued),
                ValidUntil = today.AddDays(valid),
                Language = language,
                CurrencyCode = settings.CurrencyCode,
                CurrencyDecimals = settings.CurrencyDecimals,
                Introduction = status == QuoteStatus.Draft ? string.Empty : introduction,
                Terms = terms,
                CreatedById = owner,
                CreatedAt = created,
                UpdatedAt = changed,
                StatusChangedAt = changed,
                IsDemo = true,
                Lines = [.. lines.Select((l, n) => { l.SortOrder = n; return l; })],
            };
            quotes.Add(quote);
            return quote;
        }

        // Sent, awaiting an answer: two end today, more within 7 and 30 days and one later.
        Quote("Porraskäytävien maalaus", "Stairwell painting", 0, QuoteStatus.Sent, -30, 0, null, Paint(24), Fillers(), Painting(120), Delivery());
        Quote("Kahvilan lattian uusiminen", "Café floor renewal", 2, QuoteStatus.Sent, -30, 0, 0, Demolition(12), Vinyl(85), Flooring(30), Delivery());
        Quote("Toimiston akustiikkaparannus", "Office acoustics improvement", 1, QuoteStatus.Sent, -28, 2, null, Panels(30), Ceiling(60), Installation(18), Design(4));
        var meetingRoom = Quote("Neuvotteluhuoneen kalustus", "Meeting room furniture", 4, QuoteStatus.Sent, -25, 5, 1, Desks(6), Chairs(8), Installation(6), Delivery());
        meetingRoom.DiscountType = DiscountType.Percent;
        meetingRoom.DiscountValue = 5m;
        meetingRoom.Scenarios =
        [
            new QuoteScenario { SortOrder = 0, Name = T("Toimittajan hinnat +8 %", "Supplier prices +8 %"), CostChangePercent = 8m, IsDemo = true },
            new QuoteScenario { SortOrder = 1, Name = T("Ilman alennusta", "Without the discount"), OverrideDiscount = true, DiscountType = DiscountType.None, IsDemo = true },
        ];
        Quote("Vastaanottotilojen maalaus", "Reception area painting", 5, QuoteStatus.Sent, -18, 12, null, Paint(10), Fillers(), Painting(48));
        var hotel = Quote("Hotellihuoneiden lattiat, 1. kerros", "Hotel room floors, 1st floor", 3, QuoteStatus.Sent, -10, 20, 2,
            Demolition(40), Vinyl(320), Flooring(96), Delivery(), Design(6));
        hotel.DiscountType = DiscountType.Amount;
        hotel.DiscountValue = 300m;
        hotel.Scenarios = [new QuoteScenario { SortOrder = 0, Name = T("Toimittajan hinnat +8 %", "Supplier prices +8 %"), CostChangePercent = 8m, IsDemo = true }];
        Quote("Pukuhuoneiden valaistus", "Changing room lighting", 6, QuoteStatus.Sent, 0, 30, null, Lights(16), Electrical(10), Design(2));
        Quote("Leikkihuoneen akustiikka", "Playroom acoustics", 7, QuoteStatus.Sent, -5, 45, 0, Panels(18), Installation(8));

        // Sent and expired.
        Quote("Arkistohuoneen valaistus", "Archive room lighting", 1, QuoteStatus.Sent, -33, -3, null, Lights(8), Electrical(6));
        Quote("Aulan maalaus", "Lobby painting", 3, QuoteStatus.Sent, -42, -12, 1, Paint(14), Fillers(), Painting(64));

        // Accepted: one today, the rest earlier.
        var acceptedToday = -Math.Min(2, today.Day - 1);
        Quote("Työpisteiden sähköpöydät", "Height-adjustable desks for the workstations", 4, QuoteStatus.Accepted, acceptedToday, acceptedToday + 30, null,
            Desks(12), Chairs(12), Installation(10), Delivery());
        Quote(ClubRoomFi, ClubRoomEn, 0, QuoteStatus.Accepted, -25, 5, 0, Demolition(8), Vinyl(40), Flooring(16), Paint(6), Painting(24));
        Quote("Kahvilan valaistus", "Café lighting", 2, QuoteStatus.Accepted, -60, -30, null, Lights(10), Electrical(8), Design(3));
        Quote("Odotustilan kalusteet", "Waiting room furniture", 5, QuoteStatus.Accepted, -120, -90, 2, Chairs(10), Panels(6), Installation(4), Delivery());
        Quote("Salin lattia", "Gym hall flooring", 6, QuoteStatus.Accepted, -200, -170, null, Demolition(24), Vinyl(260), Flooring(70), Delivery());

        // Rejected.
        Quote("Ruokasalin lattia", "Dining hall flooring", 7, QuoteStatus.Rejected, -40, -10, 1, Vinyl(110), Flooring(36), Delivery());
        Quote("Toimiston maalaus", "Office painting", 1, QuoteStatus.Rejected, -90, -60, null, Paint(12), Fillers(), Painting(56));

        // Drafts, one below the minimum margin.
        var sauna = Quote("Saunaosaston kunnostus", "Sauna area refurbishment", 3, QuoteStatus.Draft, -1, 29, null,
            Line(LineKind.Material, T("Lauteet, haapa", "Aspen sauna benches"), 2m, T("kpl", "pcs"), 980m, PricingMethod.Markup, 6m),
            Line(LineKind.Labor, T("Asennustyö", "Installation work"), 24m, "h", 34m, PricingMethod.FixedPrice, 38m));
        sauna.DiscountType = DiscountType.Percent;
        sauna.DiscountValue = 3m;
        sauna.InternalNotes = T("Asiakas pyysi isoa alennusta. Kate jää alle minimin, tarkista ennen lähettämistä.",
            "The customer asked for a large discount. The margin is below our minimum: check before sending.");
        Quote("Pihavaraston valaistus", "Yard storage lighting", 0, QuoteStatus.Draft, 0, 30, 2, Lights(6), Electrical(5));
        Quote("Hoitohuoneiden akustiikka", "Treatment room acoustics", 5, QuoteStatus.Draft, -4, 26, null, Panels(24), Ceiling(36), Installation(14));

        foreach (var q in quotes)
        {
            var result = PricingEngine.Calculate(QuoteMapper.ToInput(q));
            q.NetTotal = result.NetTotal;
            q.TotalIncludingVat = result.TotalIncludingVat;
            q.Profit = result.Profit;
            q.MarginPercent = result.MarginPercent is { } m ? Math.Round(m, 4, MidpointRounding.AwayFromZero) : null;
        }

        // Numbers of their own, DEMO-Q-2026-0001 and so on, oldest first: the real numbering neither counts them nor
        // meets them, as a real number never starts with DEMO- followed by the real prefix.
        foreach (var year in quotes.GroupBy(q => q.IssueDate.Year))
        {
            var start = $"{NumberPrefix}{settings.QuoteNumberPrefix}-{year.Key.ToString(CultureInfo.InvariantCulture)}-";
            var next = 1;
            foreach (var q in year.OrderBy(q => q.IssueDate).ThenBy(quotes.IndexOf))
            {
                q.Number = start + (next++).ToString("0000", CultureInfo.InvariantCulture);
            }
        }

        db.Quotations.AddRange(quotes);
        await db.SaveChangesAsync(ct);
    }

    private static QuoteLine Line(LineKind kind, string description, decimal qty, string unit, decimal cost, PricingMethod pricing, decimal value,
        decimal discount = 0m) =>
        new()
        {
            Kind = kind,
            Description = description,
            Quantity = qty,
            Unit = unit,
            UnitCost = cost,
            Pricing = pricing,
            PricingValue = value,
            DiscountPercent = discount,
            VatRatePercent = 25.5m,
            IsDemo = true,
        };

    /// <summary>first.last@demo.invalid, without the Finnish letters.</summary>
    private static string Email(string name) =>
        name.ToLowerInvariant().Replace(' ', '.').Replace('ä', 'a').Replace('ö', 'o').Replace('å', 'a') + "@" + EmailDomain;
}
