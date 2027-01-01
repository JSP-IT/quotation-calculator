using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Data;

/// <summary>A person of the export document, referred to from the data by <see cref="Ref"/>.</summary>
public sealed record ExportUser(string Ref, string Email, string Name, bool Active, Dictionary<string, JsonElement>? Prefs = null);

/// <summary>The company logo: the image as base64 and its content type (image/png or image/jpeg).</summary>
public sealed record ExportLogo(string ContentType, string Data);

/// <summary>The company details, branding and pricing defaults (the single settings row).</summary>
public sealed record ExportSettings(
    string CompanyName,
    string BusinessId,
    string Address,
    string Email,
    string Phone,
    string Website,
    ExportLogo? Logo,
    string AccentColor,
    string CurrencyCode,
    int CurrencyDecimals,
    int ValidityDays,
    string QuoteNumberPrefix,
    decimal TargetMarginPercent,
    decimal MinimumMarginPercent,
    decimal DefaultMarkupPercent,
    string DefaultLanguage,
    string DefaultTerms,
    string PdfFooter);

public sealed record ExportVatRate(int Id, string Name, decimal RatePercent, bool IsDefault, bool IsActive, int SortOrder);

public sealed record ExportCustomer(
    int Id,
    string Name,
    string BusinessId,
    string ContactPerson,
    string Email,
    string Phone,
    string Address,
    string Notes,
    string Language,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    ExportSource? Source = null,
    string BillingAddress = "");

/// <summary>
/// The record in another app of the suite that a customer's details were copied from: the app's id, the record's name
/// and its address, and the record's id when it is known. Optional, so documents of earlier versions import as they are.
/// </summary>
public sealed record ExportSource(string App, string Title, string Url, string? Id = null);

/// <summary>
/// The price list item a row was added from in Price List Builder, with the price it took (as the list gives it) and
/// whether that price includes VAT. Optional, so documents of earlier versions import as they are.
/// </summary>
public sealed record ExportCatalogItem(string Id, decimal Price, bool VatIncluded);

public sealed record ExportLine(
    int Id,
    int SortOrder,
    LineKind Kind,
    string Description,
    decimal Quantity,
    string Unit,
    decimal UnitCost,
    PricingMethod Pricing,
    decimal PricingValue,
    decimal DiscountPercent,
    decimal VatRatePercent,
    ExportCatalogItem? CatalogItem = null,
    CostSource? CostSource = null,
    string? RowRef = null);

public sealed record ExportScenario(
    int Id,
    int SortOrder,
    string Name,
    decimal CostChangePercent,
    decimal PriceChangePercent,
    bool OverrideDiscount,
    DiscountType DiscountType,
    decimal DiscountValue);

public sealed record ExportQuotation(
    int Id,
    string Number,
    string Title,
    int? CustomerId,
    QuoteStatus Status,
    DateOnly IssueDate,
    DateOnly ValidUntil,
    string Language,
    string CurrencyCode,
    int CurrencyDecimals,
    DiscountType DiscountType,
    decimal DiscountValue,
    string Introduction,
    string Terms,
    string InternalNotes,
    decimal NetTotal,
    decimal TotalIncludingVat,
    decimal Profit,
    decimal? MarginPercent,
    string? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? StatusChangedAt,
    List<ExportLine> Lines,
    List<ExportScenario> Scenarios,
    ExportContractLink? ContractLink = null,
    List<ExportRecordLink>? Links = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExportDraftSource? DraftSource = null);

/// <summary>
/// The draft file that a quotation was made from: the app that made the file and the id of the draft. Only when there is
/// one, so documents of earlier versions import as they are.
/// </summary>
public sealed record ExportDraftSource(string App, string Id);

/// <summary>
/// A project, an invoice or a Timesheet project made from a quotation in another app: the app's id, the record's id there,
/// its name and address, when it was made, which rows were sent, a project's code and, for Timesheet, the project in
/// Project Management that it was opened of. Optional, so documents of earlier versions import as they are.
/// </summary>
public sealed record ExportRecordLink(string App, string Ref, string Title, string Url, DateTimeOffset LinkedAt, List<string>? Rows = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectRef = null);

/// <summary>
/// The contract draft made from a quotation in Contract Reminder: its id there, its address and when it was made.
/// Optional, so documents of earlier versions import as they are.
/// </summary>
public sealed record ExportContractLink(string Ref, string Url, DateTimeOffset LinkedAt);

/// <summary>
/// The highest quotation number given with a prefix in a year, also when that quotation has been deleted. Optional: earlier
/// versions do not read it, and their documents import as they are.
/// </summary>
public sealed record ExportQuoteNumbers(string Prefix, int Year, int Highest);

/// <summary>The app's own content: the <c>data</c> of the export document.</summary>
public sealed record ExportData(ExportSettings Settings, List<ExportVatRate> VatRates, List<ExportCustomer> Customers, List<ExportQuotation> Quotations,
    List<ExportQuoteNumbers>? QuoteNumbers = null);

/// <summary>The export document of <c>GET /api/suite/export</c> (integration contract 1).</summary>
public sealed record ExportDocument(
    int Contract,
    string App,
    string Format,
    int FormatVersion,
    string AppVersion,
    string ExportedAt,
    List<ExportUser> Users,
    ExportData Data,
    Dictionary<string, int> Counts);

/// <summary>What an import added: the records per kind and the people matched to existing users or created.</summary>
public sealed record ImportOutcome(Dictionary<string, int> Imported, int UsersMatched, int UsersCreated);

/// <summary>A document that cannot be imported, with the reason.</summary>
public sealed class InvalidDocumentException(string detail) : Exception(detail);

/// <summary>
/// Moving the organization's data from one Business Suite installation to another: the export document of the
/// app's own content (no demo rows, no passwords, security stamps or single sign-on subjects), and its import into an
/// empty app in one transaction. Records keep their ids; people are referred to by a reference in the document and
/// matched by email address on import.
/// </summary>
public static class SuiteExportData
{
    public const string Format = "quotation-calculator-suite-export";
    public const int FormatVersion = 1;

    /// <summary>
    /// The JSON of the document: camelCase names, enum values as camelCase strings, amounts and percentages as decimal
    /// strings (exact, no floating point in transit), and strict types on reading.
    /// </summary>
    public static readonly JsonSerializerOptions Json = CreateJsonOptions();

    /// <summary>The app's version without the build metadata, e.g. 0.6.0.</summary>
    public static string AppVersion { get; } =
        (typeof(SuiteExportData).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>The whole export document of the database. The same data gives the same document apart from <c>exportedAt</c>.</summary>
    public static async Task<ExportDocument> ExportAsync(AppDbContext db, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        // Every real user, in a stable order; demo users are left out like everything else of the demo data.
        var users = await db.Users.AsNoTracking().Where(u => !u.IsDemo).Select(u => new { u.Id, u.Email, u.DisplayName, u.IsActive }).ToListAsync(ct);
        users = [.. users.OrderBy(u => u.Email, StringComparer.Ordinal).ThenBy(u => u.Id)];
        var refs = users.Select((u, i) => (u.Id, Ref: "u" + (i + 1).ToString(CultureInfo.InvariantCulture))).ToDictionary(p => p.Id, p => p.Ref);
        var exportUsers = users.Select(u => new ExportUser(refs[u.Id], u.Email.ToLowerInvariant(), u.DisplayName, u.IsActive, new Dictionary<string, JsonElement>())).ToList();

        var s = await db.Settings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new CompanySettings();
        var settings = new ExportSettings(s.CompanyName, s.BusinessId, s.Address, s.Email, s.Phone, s.Website,
            s.Logo is { } logo && s.LogoContentType is { } type ? new ExportLogo(type, Convert.ToBase64String(logo)) : null,
            s.AccentColor, s.CurrencyCode, s.CurrencyDecimals, s.ValidityDays, s.QuoteNumberPrefix, s.TargetMarginPercent, s.MinimumMarginPercent,
            s.DefaultMarkupPercent, s.DefaultLanguage, s.DefaultTerms, s.PdfFooter);

        var vatRates = (await db.VatRates.AsNoTracking().ToListAsync(ct)).OrderBy(v => v.Id)
            .Select(v => new ExportVatRate(v.Id, v.Name, v.RatePercent, v.IsDefault, v.IsActive, v.SortOrder)).ToList();

        var customers = (await db.Customers.AsNoTracking().Where(c => !c.IsDemo).ToListAsync(ct)).OrderBy(c => c.Id)
            .Select(c => new ExportCustomer(c.Id, c.Name, c.BusinessId, c.ContactPerson, c.Email, c.Phone, c.Address, c.Notes, c.Language, c.CreatedAt,
                c.UpdatedAt,
                c.SourceApp is { } app && c.SourceTitle is { } title && c.SourceUrl is { } url ? new ExportSource(app, title, url, c.SourceRef) : null,
                c.BillingAddress))
            .ToList();
        var customerIds = customers.Select(c => c.Id).ToHashSet();

        // The rows and scenarios of the real quotations, without demo rows (removed with the demo data).
        var quotes = await db.Quotations.AsNoTracking().Where(q => !q.IsDemo).ToListAsync(ct);
        var lines = (await db.QuoteLines.AsNoTracking().Where(l => !l.IsDemo && db.Quotations.Any(q => q.Id == l.QuotationId && !q.IsDemo)).ToListAsync(ct))
            .ToLookup(l => l.QuotationId);
        var scenarios = (await db.QuoteScenarios.AsNoTracking().Where(x => !x.IsDemo && db.Quotations.Any(q => q.Id == x.QuotationId && !q.IsDemo))
            .ToListAsync(ct)).ToLookup(x => x.QuotationId);

        var links = (await db.QuoteLinks.AsNoTracking().Where(x => db.Quotations.Any(q => q.Id == x.QuotationId && !q.IsDemo)).ToListAsync(ct))
            .ToLookup(x => x.QuotationId);

        // A reference to a demo customer or a demo user is left out, as when the demo data is removed.
        var quotations = quotes.OrderBy(q => q.Id).Select(q => new ExportQuotation(q.Id, q.Number, q.Title,
            q.CustomerId is { } customerId && customerIds.Contains(customerId) ? customerId : null,
            q.Status, q.IssueDate, q.ValidUntil, q.Language, q.CurrencyCode, q.CurrencyDecimals, q.DiscountType, q.DiscountValue, q.Introduction, q.Terms,
            q.InternalNotes, q.NetTotal, q.TotalIncludingVat, q.Profit, q.MarginPercent,
            q.CreatedById is { } userId && refs.TryGetValue(userId, out var userRef) ? userRef : null,
            q.CreatedAt, q.UpdatedAt, q.StatusChangedAt,
            [.. lines[q.Id].OrderBy(l => l.Id).Select(l => new ExportLine(l.Id, l.SortOrder, l.Kind, l.Description, l.Quantity, l.Unit, l.UnitCost,
                l.Pricing, l.PricingValue, l.DiscountPercent, l.VatRatePercent,
                l.CatalogItemId is { } itemId && l.CatalogPrice is { } price && l.CatalogVatIncluded is { } included
                    ? new ExportCatalogItem(itemId, price, included)
                    : null,
                l.CostSource, l.RowRef))],
            [.. scenarios[q.Id].OrderBy(x => x.Id).Select(x => new ExportScenario(x.Id, x.SortOrder, x.Name, x.CostChangePercent, x.PriceChangePercent,
                x.OverrideDiscount, x.DiscountType, x.DiscountValue))],
            q.ContractRef is { } contractRef && q.ContractUrl is { } contractUrl
                ? new ExportContractLink(contractRef, contractUrl, q.ContractLinkedAt ?? q.UpdatedAt)
                : null,
            [.. links[q.Id].OrderBy(x => x.Id).Select(x => new ExportRecordLink(x.App, x.Ref, x.Title, x.Url, x.LinkedAt, x.Rows, x.Code, x.ProjectRef))],
            q.SourceApp is { } sourceApp && q.SourceRef is { } sourceRef ? new ExportDraftSource(sourceApp, sourceRef) : null))
            .ToList();

        var numbers = (await db.QuoteNumbers.AsNoTracking().ToListAsync(ct)).OrderBy(n => n.Prefix, StringComparer.Ordinal).ThenBy(n => n.Year)
            .Select(n => new ExportQuoteNumbers(n.Prefix, n.Year, n.Highest)).ToList();

        var data = new ExportData(settings, vatRates, customers, quotations, numbers);
        return new ExportDocument(1, Suite.SuiteSummary.App, Format, FormatVersion, AppVersion,
            now.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), exportUsers, data, Counts(data));
    }

    /// <summary>The number of records per main kind, for the suite dashboard.</summary>
    public static Dictionary<string, int> Counts(ExportData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new() { ["customers"] = data.Customers.Count, ["quotations"] = data.Quotations.Count };
    }

    /// <summary>
    /// The app's own content per kind, leaving out demo data, settings and users; only kinds that have some. An import
    /// needs this to be empty.
    /// </summary>
    public static async Task<Dictionary<string, int>> BlockingAsync(AppDbContext db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var counts = new Dictionary<string, int>
        {
            ["customers"] = await db.Customers.CountAsync(c => !c.IsDemo, ct),
            ["quotations"] = await db.Quotations.CountAsync(q => !q.IsDemo, ct),
        };
        return counts.Where(c => c.Value > 0).ToDictionary();
    }

    /// <summary>
    /// Checks the users and data of a document as the app's own forms and services would, and turns them into
    /// records. Throws <see cref="InvalidDocumentException"/> with the first problem; nothing is written.
    /// </summary>
    public static ImportPlan Validate(List<ExportUser> users, ExportData data, IReadOnlyList<UrlRewrite>? urlRewrites = null)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(data);

        // People: a unique reference and a unique, valid address each.
        var people = new Dictionary<string, ExportUser>(StringComparer.Ordinal);
        var emails = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (user, i) in users.Select((u, i) => (u, i)))
        {
            var where = $"users[{i}]";
            if (string.IsNullOrWhiteSpace(user.Ref) || user.Ref.Length > 100)
            {
                Fail($"{where}: ref must be 1 to 100 characters");
            }

            if (!people.TryAdd(user.Ref, user))
            {
                Fail($"{where}: duplicate ref {user.Ref}");
            }

            var errors = new List<FieldError>();
            Check.Email(errors, "email", user.Email, required: true);
            Check.Required(errors, "name", user.Name, 100);
            Report(where, errors);
            if (!emails.Add(UserService.Normalize(user.Email)))
            {
                Fail($"{where}: duplicate email {user.Email}");
            }
        }

        string? Person(string? reference, string where) =>
            reference is null || people.ContainsKey(reference) ? reference : throw new InvalidDocumentException($"{where}: unknown user ref {reference}");

        var s = data.Settings;
        var settings = new CompanySettings
        {
            CompanyName = s.CompanyName,
            BusinessId = s.BusinessId,
            Address = s.Address,
            Email = s.Email,
            Phone = s.Phone,
            Website = s.Website,
            AccentColor = s.AccentColor,
            CurrencyCode = s.CurrencyCode,
            CurrencyDecimals = s.CurrencyDecimals,
            ValidityDays = s.ValidityDays,
            QuoteNumberPrefix = s.QuoteNumberPrefix,
            TargetMarginPercent = s.TargetMarginPercent,
            MinimumMarginPercent = s.MinimumMarginPercent,
            DefaultMarkupPercent = s.DefaultMarkupPercent,
            DefaultLanguage = s.DefaultLanguage,
            DefaultTerms = s.DefaultTerms,
            PdfFooter = s.PdfFooter,
        };
        // A new installation has no company name until the settings are first saved, and its export must still import.
        Report("settings", SettingsService.Validate(settings)
            .Where(e => !(e.Field == nameof(CompanySettings.CompanyName) && e.Code == ErrorCodes.Required && settings.CompanyName.Length == 0)));
        if (s.Logo is { } logo)
        {
            var bytes = new byte[(logo.Data.Length / 4 * 3) + 3];
            if (!Convert.TryFromBase64String(logo.Data, bytes, out var length))
            {
                Fail("settings.logo: data is not base64");
            }

            if (length > SettingsService.MaxLogoBytes)
            {
                Fail($"settings.logo: larger than {SettingsService.MaxLogoBytes} bytes");
            }

            settings.Logo = bytes[..length];
            settings.LogoContentType = SettingsService.DetectImageType(settings.Logo);
            if (settings.LogoContentType is null || settings.LogoContentType != logo.ContentType)
            {
                Fail("settings.logo: not a PNG or JPEG image of the given content type");
            }
        }

        var vatRates = new List<VatRate>();
        foreach (var (v, i) in data.VatRates.Select((v, i) => (v, i)))
        {
            var where = $"vatRates[{i}]";
            var errors = new List<FieldError>();
            Check.Required(errors, "name", v.Name, 60);
            errors.AddRange(QuoteValidator.ValidateVatRate(v.RatePercent, "ratePercent").Select(e => new FieldError(e.Field, e.Code)));
            Report(where, errors);
            vatRates.Add(new VatRate { Id = v.Id, Name = v.Name, RatePercent = v.RatePercent, IsDefault = v.IsDefault, IsActive = v.IsActive, SortOrder = v.SortOrder });
        }

        UniqueIds("vatRates", vatRates.Select(v => v.Id));
        if (vatRates.Count(v => v.IsDefault) > 1)
        {
            Fail("vatRates: more than one default rate");
        }

        var customers = new List<Customer>();
        foreach (var (c, i) in data.Customers.Select((c, i) => (c, i)))
        {
            var customer = new Customer
            {
                Id = c.Id,
                Name = c.Name,
                BusinessId = c.BusinessId,
                ContactPerson = c.ContactPerson,
                Email = c.Email,
                Phone = c.Phone,
                Address = c.Address,
                BillingAddress = c.BillingAddress,
                Notes = c.Notes,
                Language = c.Language,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt,
            };
            if (c.Source is { } source)
            {
                if (!CustomerService.ValidSource(source.App, source.Title, source.Url, source.Id))
                {
                    Fail($"customers[{i}]: source needs an app id of 1 to 40 lowercase letters, digits and -, a title of 1 to 200 characters, an http or https url of at most 500 characters and, when it is given, an id of 1 to 80 letters, digits and _ . : -");
                }

                customer.SourceApp = source.App;
                customer.SourceRef = source.Id;
                customer.SourceTitle = source.Title;
                customer.SourceUrl = RewriteUrl(source.Url, urlRewrites ?? []);
            }

            Report($"customers[{i}]", CustomerService.Validate(customer));
            customers.Add(customer);
        }

        UniqueIds("customers", customers.Select(c => c.Id));
        var customerIds = customers.Select(c => c.Id).ToHashSet();

        var quotations = new List<(Quotation Quote, string? CreatedBy)>();
        var numbers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (q, i) in data.Quotations.Select((q, i) => (q, i)))
        {
            var where = $"quotations[{i}]";
            if (string.IsNullOrWhiteSpace(q.Number) || q.Number.Length > 40)
            {
                Fail($"{where}: number must be 1 to 40 characters");
            }

            if (!numbers.Add(q.Number))
            {
                Fail($"{where}: duplicate number {q.Number}");
            }

            if (q.CustomerId is { } customerId && !customerIds.Contains(customerId))
            {
                Fail($"{where}: unknown customerId {customerId}");
            }

            var quote = new Quotation
            {
                Id = q.Id,
                Number = q.Number,
                Title = q.Title,
                CustomerId = q.CustomerId,
                Status = q.Status,
                IssueDate = q.IssueDate,
                ValidUntil = q.ValidUntil,
                Language = q.Language,
                CurrencyCode = q.CurrencyCode,
                CurrencyDecimals = q.CurrencyDecimals,
                DiscountType = q.DiscountType,
                DiscountValue = q.DiscountValue,
                Introduction = q.Introduction,
                Terms = q.Terms,
                InternalNotes = q.InternalNotes,
                NetTotal = q.NetTotal,
                TotalIncludingVat = q.TotalIncludingVat,
                Profit = q.Profit,
                MarginPercent = q.MarginPercent,
                CreatedAt = q.CreatedAt,
                UpdatedAt = q.UpdatedAt,
                StatusChangedAt = q.StatusChangedAt,
                SourceApp = q.DraftSource?.App,
                SourceRef = q.DraftSource?.Id,
                Lines = [.. q.Lines.Select(l => new QuoteLine
                {
                    Id = l.Id,
                    QuotationId = q.Id,
                    // As the migration does: a row of an earlier version keeps the id it had there.
                    RowRef = l.RowRef ?? l.Id.ToString(CultureInfo.InvariantCulture),
                    SortOrder = l.SortOrder,
                    Kind = l.Kind,
                    Description = l.Description,
                    Quantity = l.Quantity,
                    Unit = l.Unit,
                    UnitCost = l.UnitCost,
                    Pricing = l.Pricing,
                    PricingValue = l.PricingValue,
                    DiscountPercent = l.DiscountPercent,
                    VatRatePercent = l.VatRatePercent,
                    CatalogItemId = l.CatalogItem?.Id,
                    CatalogPrice = l.CatalogItem?.Price,
                    CatalogVatIncluded = l.CatalogItem?.VatIncluded,
                    CostSource = l.CostSource,
                })],
                Scenarios = [.. q.Scenarios.Select(x => new QuoteScenario
                {
                    Id = x.Id,
                    QuotationId = q.Id,
                    SortOrder = x.SortOrder,
                    Name = x.Name,
                    CostChangePercent = x.CostChangePercent,
                    PriceChangePercent = x.PriceChangePercent,
                    OverrideDiscount = x.OverrideDiscount,
                    DiscountType = x.DiscountType,
                    DiscountValue = x.DiscountValue,
                })],
            };

            if (q.ContractLink is { } link)
            {
                if (!Suite.ContractLinks.ValidRef(link.Ref) || !Suite.ContractLinks.ValidUrl(link.Url))
                {
                    Fail($"{where}: contractLink needs a ref of 1 to 80 letters, digits and _ . : - and an http or https url of at most 500 characters");
                }

                quote.ContractRef = link.Ref;
                quote.ContractUrl = RewriteUrl(link.Url, urlRewrites ?? []);
                quote.ContractLinkedAt = link.LinkedAt;
            }

            if (!quote.Lines.All(l => Suite.QuoteLinks.ValidRow(l.RowRef)) || quote.Lines.DistinctBy(l => l.RowRef).Count() != quote.Lines.Count)
            {
                Fail($"{where}: rowRef of a line must be 1 to 40 letters, digits and _ - and used once in the quotation");
            }

            if (q.Links is { } links)
            {
                if (links.Count > Suite.QuoteLinks.Max || !links.All(Suite.QuoteLinks.Valid))
                {
                    Fail($"{where}: at most {Suite.QuoteLinks.Max} links, each with an app id, a ref of 1 to 80 letters, digits and _ . : -, a title of 1 to 200 characters, an http or https url of at most 500 characters, the rowRefs that were sent, a code of 1 to 30 characters and a projectRef like a ref");
                }

                quote.Links = [.. links.Select(x => new QuoteLink
                {
                    App = x.App,
                    Ref = x.Ref,
                    Title = x.Title,
                    Url = RewriteUrl(x.Url, urlRewrites ?? []),
                    LinkedAt = x.LinkedAt,
                    Rows = x.Rows ?? [],
                    Code = x.Code,
                    ProjectRef = x.ProjectRef,
                })];
            }

            Report(where, QuoteService.Validate(quote));
            quotations.Add((quote, Person(q.CreatedBy, where)));
        }

        UniqueIds("quotations", quotations.Select(q => q.Quote.Id));
        UniqueIds("quotations[].lines", quotations.SelectMany(q => q.Quote.Lines).Select(l => l.Id));
        UniqueIds("quotations[].scenarios", quotations.SelectMany(q => q.Quote.Scenarios).Select(x => x.Id));

        var given = data.QuoteNumbers ?? [];
        if (!given.All(n => n is { Prefix.Length: >= 1 and <= 40, Year: >= 1 and <= 9999, Highest: >= 1 and <= QuoteNumbers.Max }))
        {
            Fail($"quoteNumbers: each needs a prefix of 1 to 40 characters, a year and a highest number of 1 to {QuoteNumbers.Max}");
        }

        return new ImportPlan(users, settings, vatRates, customers, quotations,
            [.. given.Select(n => new QuoteNumberSeries { Prefix = n.Prefix, Year = n.Year, Highest = n.Highest })]);
    }

    /// <summary>
    /// Writes a validated document into the app, in the caller's transaction: removes the demo data, replaces the
    /// settings and VAT rates, matches or creates the people and adds the customers and quotations with their ids.
    /// </summary>
    public static async Task<ImportOutcome> ImportAsync(AppDbContext db, ImportPlan plan, string exportId, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(plan);
        await SuiteDemoData.RemoveRowsAsync(db, ct);

        // People: the local user with the address, or a new one without a password or a single sign-on account, with
        // the lowest role, linked at their first single sign-on.
        var local = await db.Users.ToDictionaryAsync(u => u.Email, StringComparer.Ordinal, ct);
        var ids = new Dictionary<string, AppUser>(StringComparer.Ordinal);
        int matched = 0, created = 0;
        foreach (var person in plan.Users)
        {
            var email = UserService.Normalize(person.Email);
            if (local.TryGetValue(email, out var user))
            {
                matched++;
            }
            else
            {
                user = new AppUser { Email = email, DisplayName = person.Name, Role = UserRole.User, IsActive = person.Active, CreatedAt = now };
                db.Users.Add(user);
                local[email] = user;
                created++;
            }

            ids[person.Ref] = user;
        }

        await db.SaveChangesAsync(ct);

        // Shared settings are replaced; the last import is remembered.
        var settings = await db.Settings.SingleOrDefaultAsync(ct);
        if (settings is null)
        {
            settings = new CompanySettings();
            db.Settings.Add(settings);
        }

        var s = plan.Settings;
        settings.CompanyName = s.CompanyName;
        settings.BusinessId = s.BusinessId;
        settings.Address = s.Address;
        settings.Email = s.Email;
        settings.Phone = s.Phone;
        settings.Website = s.Website;
        settings.Logo = s.Logo;
        settings.LogoContentType = s.LogoContentType;
        settings.AccentColor = s.AccentColor;
        settings.CurrencyCode = s.CurrencyCode;
        settings.CurrencyDecimals = s.CurrencyDecimals;
        settings.ValidityDays = s.ValidityDays;
        settings.QuoteNumberPrefix = s.QuoteNumberPrefix;
        settings.TargetMarginPercent = s.TargetMarginPercent;
        settings.MinimumMarginPercent = s.MinimumMarginPercent;
        settings.DefaultMarkupPercent = s.DefaultMarkupPercent;
        settings.DefaultLanguage = s.DefaultLanguage;
        settings.DefaultTerms = s.DefaultTerms;
        settings.PdfFooter = s.PdfFooter;
        settings.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        settings.LastImportId = exportId;

        await db.VatRates.ExecuteDeleteAsync(ct);
        db.VatRates.AddRange(plan.VatRates);

        // Records keep their ids; SQLite's AUTOINCREMENT then continues after the largest one.
        db.Customers.AddRange(plan.Customers);
        foreach (var (quote, createdBy) in plan.Quotations)
        {
            quote.CreatedById = createdBy is null ? null : ids[createdBy].Id;
            db.Quotations.Add(quote);
        }

        // The numbering goes on after the imported quotations and after the numbers that were given before the move.
        await QuoteNumbers.RecordAsync(db, plan.QuoteNumbers.Concat(QuoteNumbers.Of(plan.Quotations.Select(q => q.Quote))), ct);
        await db.SaveChangesAsync(ct);
        return new ImportOutcome(
            new() { ["customers"] = plan.Customers.Count, ["quotations"] = plan.Quotations.Count }, matched, created);
    }

    /// <summary>
    /// An address with a leading <c>from</c> of the URL rewrites replaced by its <c>to</c>: the longest <c>from</c> that
    /// is the address itself or is followed by "/", "?" or "#" in it. Other addresses stay as they are.
    /// </summary>
    public static string RewriteUrl(string url, IReadOnlyList<UrlRewrite> rewrites)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(rewrites);
        foreach (var rewrite in rewrites.OrderByDescending(r => r.From.Length))
        {
            if (url.StartsWith(rewrite.From, StringComparison.Ordinal)
                && (url.Length == rewrite.From.Length || url[rewrite.From.Length] is '/' or '?' or '#' || rewrite.From.EndsWith('/')))
            {
                var result = rewrite.To + url[rewrite.From.Length..];
                return Suite.ContractLinks.ValidUrl(result) ? result : url;
            }
        }

        return url;
    }

    private static void UniqueIds(string kind, IEnumerable<int> ids)
    {
        var seen = new HashSet<int>();
        foreach (var id in ids)
        {
            if (id <= 0)
            {
                Fail($"{kind}: id {id} is not a positive number");
            }

            if (!seen.Add(id))
            {
                Fail($"{kind}: duplicate id {id}");
            }
        }
    }

    private static void Report(string where, IEnumerable<FieldError> errors)
    {
        var list = errors.ToList();
        if (list.Count > 0)
        {
            Fail($"{where}: " + string.Join(", ", list.Select(e => $"{e.Field} {e.Code}")));
        }
    }

    private static void Fail(string detail) => throw new InvalidDocumentException(detail);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            NumberHandling = JsonNumberHandling.Strict,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new DecimalString());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    /// <summary>A decimal as a string with a dot, e.g. "12.50", so that no amount passes through floating point.</summary>
    private sealed class DecimalString : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String
            && decimal.TryParse(reader.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw new JsonException("A decimal string such as \"12.50\" is expected.");

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
    }
}

/// <summary>One of the import's <c>urlRewrites</c>: addresses that start with <paramref name="From"/> move to <paramref name="To"/>.</summary>
public sealed record UrlRewrite(string From, string To);

/// <summary>A validated document, ready to be written.</summary>
public sealed record ImportPlan(
    List<ExportUser> Users,
    CompanySettings Settings,
    List<VatRate> VatRates,
    List<Customer> Customers,
    List<(Quotation Quote, string? CreatedBy)> Quotations,
    List<QuoteNumberSeries> QuoteNumbers);
