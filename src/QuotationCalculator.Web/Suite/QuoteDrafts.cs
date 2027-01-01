using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>Checks of the links from a quotation to the projects, invoices and Timesheet projects made of it.</summary>
public static partial class QuoteLinks
{
    /// <summary>The most links of one quotation in an import document.</summary>
    public const int Max = 200;

    /// <summary>The most rows on an invoice draft.</summary>
    public const int MaxRows = 200;

    /// <summary>A row's own id (<see cref="QuoteLine.RowRef"/>).</summary>
    public static bool ValidRow(string? value) => value is not null && RowPattern().IsMatch(value);

    /// <summary>A project's own code, such as "P-2027-005": at most 30 characters, without control characters.</summary>
    public static bool ValidCode(string? value) => value is { Length: > 0 and <= 30 } && !value.Any(char.IsControl);

    public static bool Valid(ExportRecordLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return ContractLinks.ValidApp(link.App) && ContractLinks.ValidRef(link.Ref) && link.Title is { Length: > 0 and <= 200 }
            && ContractLinks.ValidUrl(link.Url) && (link.Rows is null || (link.Rows.Count <= MaxRows && link.Rows.All(ValidRow)))
            && (link.Code is null || ValidCode(link.Code)) && (link.ProjectRef is null || ContractLinks.ValidRef(link.ProjectRef));
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,40}\z")]
    private static partial Regex RowPattern();
}

/// <summary>What the person chose for a project: the name, the days and the rows that become its tasks.</summary>
public sealed record ProjectChoice(string Name, DateOnly? Start, DateOnly? End, IReadOnlyCollection<string> Rows);

/// <summary>One row of an invoice draft, exactly as it is sent. Amounts are without VAT.</summary>
public sealed record InvoiceDraftRow(string Id, string Name, string? Description, decimal Quantity, string Unit, decimal UnitPrice, decimal DiscountPercent, decimal VatRate);

/// <summary>An invoice draft of chosen rows, for checking it before it is sent and for sending it.</summary>
public sealed record InvoicePlan(IReadOnlyList<InvoiceDraftRow> Rows, decimal Net, decimal Vat)
{
    public decimal Total => Net + Vat;
}

/// <summary>
/// Makes a project in Project Management (<c>POST /api/suite/project-drafts</c>) and invoice drafts in Invoicing
/// (<c>POST /api/suite/invoice-drafts</c>) of an accepted quotation, as the signed-in person, and links the quotation to
/// them. A project that was made can be opened in Timesheet too (<c>POST /api/suite/time-projects</c>). The other app gets what the customer sees on the quotation: never the costs, the margins or the internal notes.
/// </summary>
public sealed class QuoteDrafts(SuiteSettings suite, SuiteDraftSender sender, QuoteService quotes, IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    /// <summary>Project Management's app id, which is also its client id at the provider.</summary>
    public const string Projects = "project-management";

    /// <summary>Invoicing's app id, which is also its client id at the provider.</summary>
    public const string Invoices = "invoicing";

    /// <summary>
    /// Timesheet's app id, which is also its client id at the provider. Its links are beside those of the projects and
    /// tell which project they are of (<see cref="QuoteLink.ProjectRef"/>).
    /// </summary>
    public const string Timesheet = "timesheet";

    public const string TimeProjectPath = "/api/suite/time-projects";
    public const string ProjectPath = "/api/suite/project-drafts";
    public const string InvoicePath = "/api/suite/invoice-drafts";
    public const int MaxTasks = 100;
    private const decimal MaxHours = 100_000m;

    public bool ProjectsEnabled => suite.ProjectsEnabled;

    public bool TimeProjectsEnabled => suite.TimeProjectsEnabled;

    public bool InvoicesEnabled => suite.InvoicesEnabled;

    /// <param name="stamp">The quotation's concurrency stamp when the person checked what is sent.</param>
    /// <param name="repeat">The person knows that there is a project of this quotation and wants another.</param>
    public async Task<DraftResult> MakeProjectAsync(ClaimsPrincipal user, int quoteId, string stamp, ProjectChoice choice, bool repeat, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (!ProjectsEnabled)
        {
            return DraftResult.Of(DraftState.Unsupported);
        }

        var (quote, problem) = await ReadAsync(quoteId, stamp, ct);
        if (quote is null)
        {
            return DraftResult.Of(problem);
        }

        var name = PriceListCatalog.Clean(choice.Name);
        if (name.Length is 0 or > 200 || choice.Rows.Count > MaxTasks || !ValidDay(choice.Start) || !ValidDay(choice.End)
            || (choice.Start is { } start && choice.End is { } end && end < start))
        {
            return DraftResult.Of(DraftState.Invalid);
        }

        return await SendAsync(user, quote, Projects, new Uri(suite.ProjectDraftUrl + ProjectPath), ProjectBody(quote, choice with { Name = name }, repeat, suite.PublicUrl), [], ct);
    }

    /// <param name="rows">The <see cref="QuoteLine.RowRef"/>s of the rows to invoice.</param>
    /// <inheritdoc cref="MakeProjectAsync"/>
    public async Task<DraftResult> MakeInvoiceAsync(ClaimsPrincipal user, int quoteId, string stamp, IReadOnlyCollection<string> rows, bool repeat, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (!InvoicesEnabled)
        {
            return DraftResult.Of(DraftState.Unsupported);
        }

        var (quote, problem) = await ReadAsync(quoteId, stamp, ct);
        if (quote is null)
        {
            return DraftResult.Of(problem);
        }

        if (string.IsNullOrWhiteSpace(quote.Customer?.Name) || Plan(quote, rows) is not { Rows.Count: > 0 and <= QuoteLinks.MaxRows } plan)
        {
            return DraftResult.Of(DraftState.Invalid);
        }

        return await SendAsync(user, quote, Invoices, new Uri(suite.InvoiceDraftUrl + InvoicePath), InvoiceBody(quote, plan, repeat, suite.PublicUrl), rows, ct);
    }

    /// <summary>
    /// Opens a project that the quotation is linked to in Timesheet, so that hours can be recorded on it. Trying again is
    /// safe: Timesheet answers with the project that it has already. Whatever comes of it, the project and its link stay.
    /// </summary>
    /// <param name="projectRef">The project's id in Project Management, such as "project:5".</param>
    public async Task<DraftResult> OpenInTimesheetAsync(ClaimsPrincipal user, int quoteId, string projectRef, CancellationToken ct)
    {
        if (!TimeProjectsEnabled)
        {
            return DraftResult.Of(DraftState.Unsupported);
        }

        var (quote, problem) = await ReadAsync(quoteId, null, ct);
        if (quote is null)
        {
            return DraftResult.Of(problem);
        }

        if (quote.Links.LastOrDefault(l => l.App == Projects && l.Ref == projectRef) is not { } project)
        {
            return DraftResult.Of(DraftState.Changed);
        }

        var result = await sender.PostAsync(user, Timesheet, new Uri(suite.TimeProjectUrl + TimeProjectPath), TimeProjectBody(quote, project), null, ct, "project");
        if (result is { State: DraftState.Made, Draft: { } made })
        {
            await LinkAsync(quoteId, Timesheet, made, [], ct, project.Ref);
        }

        // Timesheet gives the project that it has already as a success, so a conflict is only a refusal.
        return result.State == DraftState.AlreadyThere ? DraftResult.Of(DraftState.Refused) : result;
    }

    /// <summary>The project in Timesheet that was opened of a project in Project Management, or null.</summary>
    public static QuoteLink? TimeLink(Quotation quote, QuoteLink project)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(project);
        return quote.Links.LastOrDefault(l => l.App == Timesheet && l.ProjectRef == project.Ref);
    }

    /// <summary>Links the quotation to a record that the other app told it has already.</summary>
    /// <param name="projectRef">For a project in Timesheet: the project in Project Management that it was opened of.</param>
    public async Task LinkAsync(int quoteId, string app, DraftRecord record, IReadOnlyCollection<string> rows, CancellationToken ct, string? projectRef = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var quote = await db.Quotations.AsNoTracking().Where(q => q.Id == quoteId).Select(q => new { q.Title }).SingleOrDefaultAsync(ct);
        if (quote is null || await db.QuoteLinks.AnyAsync(l => l.QuotationId == quoteId && l.App == app && l.Ref == record.Ref && l.ProjectRef == projectRef, ct))
        {
            return;
        }

        db.QuoteLinks.Add(new QuoteLink
        {
            QuotationId = quoteId,
            App = app,
            Ref = record.Ref,
            Title = record.Title.Length > 0 ? record.Title : quote.Title,
            Url = record.Url,
            LinkedAt = clock.GetUtcNow(),
            Rows = [.. rows],
            Code = record.Code,
            ProjectRef = projectRef,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The saved quotation, or why it cannot be sent. Without a stamp it may have been saved in the meantime.</summary>
    private async Task<(Quotation? Quote, DraftState Problem)> ReadAsync(int quoteId, string? stamp, CancellationToken ct)
    {
        var quote = await quotes.GetAsync(quoteId, ct);
        return quote is not { Status: QuoteStatus.Accepted } ? (null, DraftState.NotAccepted)
            : stamp is not null && quote.ConcurrencyStamp != stamp ? (null, DraftState.Changed)
            : (quote, DraftState.Made);
    }

    private async Task<DraftResult> SendAsync(ClaimsPrincipal user, Quotation quote, string app, Uri address, JsonObject body, IReadOnlyCollection<string> rows, CancellationToken ct)
    {
        var result = await sender.PostAsync(user, app, address, body, IdempotencyKey(quote, app, body), ct);
        if (result is { State: DraftState.Made, Draft: { } draft })
        {
            await LinkAsync(quote.Id, app, draft, rows, ct);
        }

        return result;
    }

    /// <summary>
    /// The same for every try of the same request, so that trying again after a failure never makes a second record: the
    /// quotation, which one of its records this is, and a hash of the request, as another choice is another request.
    /// </summary>
    public static string IdempotencyKey(Quotation quote, string app, JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(body);
        var kind = app == Projects ? "project" : "invoice";
        var number = quote.Links.Count(l => l.App == app) + 1;
        return string.Create(CultureInfo.InvariantCulture, $"{SuiteSettings.DefaultClientId}:quote:{quote.Id}:{kind}:{number}:{Hash(body.ToJsonString())}");
    }

    /// <summary>
    /// The body of a project draft: the customer, the days, the net total as the budget and the chosen rows as tasks.
    /// The hours are estimated from a row that is sold by the hour.
    /// </summary>
    public static JsonObject ProjectBody(Quotation quote, ProjectChoice choice, bool repeat, string publicUrl)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(choice);
        var body = new JsonObject { ["name"] = choice.Name };
        if (CustomerDetails(quote.Customer, billing: false) is { } customer)
        {
            body["customer"] = customer;
        }

        body["startDate"] = Day(choice.Start);
        body["endDate"] = Day(choice.End);
        body["budget"] = new JsonObject
        {
            ["amount"] = Math.Round(quote.NetTotal, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture),
            ["currency"] = quote.CurrencyCode,
        };
        body["tasks"] = new JsonArray([.. Chosen(quote, choice.Rows).Select(l => (JsonNode)new JsonObject
        {
            ["title"] = SuiteFeed.Limit(PriceListCatalog.Clean(l.Description), 200),
            ["estimatedHours"] = Hours(l)?.ToString("0.00", CultureInfo.InvariantCulture),
        })]);
        body["notes"] = null;
        body["source"] = Source(quote, publicUrl);
        if (repeat)
        {
            body["repeat"] = true;
        }

        return body;
    }

    /// <summary>
    /// The body for opening a project in Timesheet: the project as Project Management knows it, and the customer without
    /// contact details, both with the address of their own page. The hours are billable when there is a customer, as in Project Management.
    /// </summary>
    public static JsonObject TimeProjectBody(Quotation quote, QuoteLink project)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(project);
        var opened = new JsonObject { ["app"] = Projects, ["id"] = project.Ref };
        ContractReminderDrafts.AddText(opened, "code", project.Code, 30);
        opened["name"] = project.Title;
        opened["url"] = project.Url;
        var body = new JsonObject { ["project"] = opened };
        if (quote.Customer is { } c && !string.IsNullOrWhiteSpace(c.Name))
        {
            var customer = ContractReminderDrafts.Reference(c);
            customer["name"] = ContractReminderDrafts.Limit(PriceListCatalog.Clean(c.Name), 200);
            ContractReminderDrafts.AddText(customer, "businessId", c.BusinessId, 50);
            if (c is { SourceRef: not null, SourceUrl: { } url })
            {
                customer["url"] = url;
            }

            body["customer"] = customer;
        }

        body["billable"] = body.ContainsKey("customer");
        return body;
    }

    /// <summary>The hours of a row that is sold by the hour, or null.</summary>
    public static decimal? Hours(QuoteLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Unit.Trim().TrimEnd('.').ToLowerInvariant() is "h" or "hr" or "hrs" or "hour" or "hours" or "tunti" or "tuntia" && line.Quantity <= MaxHours
            ? Math.Round(line.Quantity, 2, MidpointRounding.AwayFromZero)
            : null;
    }

    /// <summary>
    /// The chosen rows with their selling prices, and the rows' share of a discount of the whole quotation as a row of its
    /// own per VAT rate, so that the VAT stays right. Null when the quotation cannot be calculated.
    /// </summary>
    public static InvoicePlan? Plan(Quotation quote, IReadOnlyCollection<string> rows)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(rows);
        var (result, _) = QuoteMapper.TryCalculate(quote);
        if (result is null)
        {
            return null;
        }

        // The result has the rows in the order of the quotation.
        var chosen = quote.Lines.OrderBy(l => l.SortOrder).Zip(result.Lines).Where(x => rows.Contains(x.First.RowRef)).ToList();
        var plan = chosen.Select(x => Row(x.First, x.Second)).ToList();
        var hash = Hash(string.Join('\n', chosen.Select(x => x.First.RowRef).Order(StringComparer.Ordinal)));
        decimal net = 0m, vat = 0m;
        foreach (var rate in chosen.GroupBy(x => x.Second.VatRatePercent).OrderByDescending(g => g.Key))
        {
            var discount = rate.Sum(x => x.Second.QuoteDiscountShare);
            if (discount != 0m)
            {
                plan.Add(new InvoiceDraftRow($"discount:{Formatter.Invariant(rate.Key)}:{hash}", Localizer.Get(quote.Language, "pdf.quoteDiscount"), null, 1m, string.Empty, -discount, 0m, rate.Key));
            }

            var taxable = rate.Sum(x => x.Second.TaxableAmount);
            net += taxable;
            vat += Math.Round(taxable * rate.Key / 100m, quote.CurrencyDecimals, MidpointRounding.AwayFromZero);
        }

        return new InvoicePlan(plan, net, vat);
    }

    private static InvoiceDraftRow Row(QuoteLine line, LineResult result)
    {
        var text = PriceListCatalog.Clean(line.Description);
        return new InvoiceDraftRow("row:" + line.RowRef, SuiteFeed.Limit(text, 200), text.Length > 200 ? text : null, line.Quantity, PriceListCatalog.Clean(line.Unit),
            result.UnitPrice, line.DiscountPercent, line.VatRatePercent);
    }

    /// <summary>The body of an invoice draft: the customer, the rows with their selling prices, the project and the quotation.</summary>
    public static JsonObject InvoiceBody(Quotation quote, InvoicePlan plan, bool repeat, string publicUrl)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(plan);
        var body = new JsonObject
        {
            ["title"] = SuiteFeed.Limit(PriceListCatalog.Clean(quote.Title), 200),
            ["reference"] = ContractReminderDrafts.Limit(quote.Number, 100),
            ["customer"] = CustomerDetails(quote.Customer, billing: true),
            ["currency"] = quote.CurrencyCode,
            ["pricesIncludeVat"] = false,
            ["rows"] = new JsonArray([.. plan.Rows.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.Id,
                ["name"] = r.Name,
                ["description"] = r.Description ?? string.Empty,
                ["quantity"] = Formatter.Invariant(r.Quantity),
                ["unit"] = r.Unit,
                ["unitPrice"] = Formatter.Invariant(r.UnitPrice),
                ["discountPercent"] = Formatter.Invariant(r.DiscountPercent),
                ["vatRate"] = Formatter.Invariant(r.VatRate),
            })]),
        };
        if (quote.Links.LastOrDefault(l => l.App == Projects) is { } project)
        {
            body["project"] = new JsonObject { ["app"] = project.App, ["id"] = project.Ref, ["title"] = project.Title, ["url"] = project.Url };
        }

        body["source"] = Source(quote, publicUrl);
        if (repeat)
        {
            body["repeat"] = true;
        }

        return body;
    }

    private static IEnumerable<QuoteLine> Chosen(Quotation quote, IReadOnlyCollection<string> rows) =>
        quote.Lines.OrderBy(l => l.SortOrder).Where(l => rows.Contains(l.RowRef));

    /// <summary>The customer's details, with the reference to the record they were copied from, or to the customer here.</summary>
    private static JsonObject? CustomerDetails(Customer? c, bool billing)
    {
        if (c is null || string.IsNullOrWhiteSpace(c.Name))
        {
            return null;
        }

        var customer = ContractReminderDrafts.Reference(c);
        customer["name"] = ContractReminderDrafts.Limit(PriceListCatalog.Clean(c.Name), 200);
        ContractReminderDrafts.AddText(customer, "businessId", c.BusinessId, 50);
        ContractReminderDrafts.AddText(customer, "contactPerson", c.ContactPerson, 150);
        ContractReminderDrafts.AddText(customer, "email", c.Email, 255);
        ContractReminderDrafts.AddText(customer, "phone", c.Phone, 50);
        ContractReminderDrafts.AddText(customer, "address", c.Address, 500);
        if (billing)
        {
            ContractReminderDrafts.AddText(customer, "billingAddress", c.BillingAddress, 500);
        }

        return customer;
    }

    private static JsonObject Source(Quotation quote, string publicUrl)
    {
        var id = quote.Id.ToString(CultureInfo.InvariantCulture);
        return new JsonObject
        {
            ["app"] = SuiteSettings.DefaultClientId,
            ["id"] = $"quote:{id}",
            ["title"] = SuiteFeed.Limit(PriceListCatalog.Clean($"{quote.Number} {quote.Title}"), 200),
            ["url"] = $"{publicUrl}/quotes/{id}",
        };
    }

    private static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static bool ValidDay(DateOnly? day) => day is null or { Year: >= 1900 and <= 2199 };

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
}
