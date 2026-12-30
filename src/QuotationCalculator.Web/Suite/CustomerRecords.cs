using System.Globalization;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>One quotation of a customer, without amounts: the person sees them in this app, by its rules.</summary>
public sealed record CustomerRecord(string Id, string Kind, string Title, string Status, string StatusText, string Date, string Url);

/// <summary>The answer of <c>GET /api/suite/customer-records</c> (integration contract 1).</summary>
public sealed record CustomerRecordsResponse(int Contract, string App, string Name, int Total, IReadOnlyList<CustomerRecord> Items);

/// <summary>A quotation as the endpoint needs it, with its customer's identifiers.</summary>
public sealed record CustomerQuote(int Id, string Number, string Title, QuoteStatus Status, DateOnly IssueDate, string? SourceApp, string? SourceRef, string BusinessId);

/// <summary>
/// The quotations of a customer of Customer Management, which shows them on the customer's page. A quotation belongs to the
/// customer when its customer was copied from there with this id, or has the same business ID; a name alone is never
/// enough. Read only; every signed-in user of the quotation tool sees every quotation.
/// </summary>
public static class CustomerRecords
{
    public const string Path = "/api/suite/customer-records";
    public const string CustomerApp = "customer-management";
    public const int MaxBusinessId = 50;

    public static void MapCustomerRecords(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, SettingsService settings, IDbContextFactory<AppDbContext> dbFactory,
            string? customer, string? businessId, string? limit, CancellationToken ct) =>
        {
            var (user, language, error) = await SuiteSummary.AuthorizeAsync(http, suite, users, settings, ct);
            if (user is null)
            {
                return error;
            }

            if (!ContractLinks.ValidRef(customer))
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "validation", "customer must be the id of a customer in Customer Management.");
            }

            if (businessId?.Length > MaxBusinessId)
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "validation", $"businessId must be at most {MaxBusinessId} characters.");
            }

            if (!SuiteDirectory.TryGetLimit(limit, SuiteDirectory.DefaultLimit, out var count))
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "validation", SuiteDirectory.LimitProblem);
            }

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var quotes = await db.Quotations.AsNoTracking().Where(q => q.Customer != null)
                .Select(q => new CustomerQuote(q.Id, q.Number, q.Title, q.Status, q.IssueDate, q.Customer!.SourceApp, q.Customer.SourceRef, q.Customer.BusinessId))
                .ToListAsync(ct);
            var found = Find(quotes, customer!, businessId);
            return Results.Json(new CustomerRecordsResponse(1, SuiteSummary.App, Localizer.Get(language, "app.name"), found.Count,
                [.. found.Take(count).Select(q => Item(q, language, suite.PublicUrl))]));
        }).AllowAnonymous();

    /// <summary>The quotations of the customer, newest first.</summary>
    public static List<CustomerQuote> Find(IEnumerable<CustomerQuote> quotes, string customer, string? businessId)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        var key = Key(businessId);
        return
        [
            .. quotes
                .Where(q => (q.SourceApp == CustomerApp && q.SourceRef == customer) || (key.Length > 0 && Key(q.BusinessId) == key))
                .OrderByDescending(q => q.IssueDate)
                .ThenByDescending(q => q.Id),
        ];
    }

    /// <summary>A business ID for comparing: without spaces and case.</summary>
    private static string Key(string? businessId) => string.Concat((businessId ?? string.Empty).Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    private static CustomerRecord Item(CustomerQuote q, string language, string publicUrl)
    {
        var id = q.Id.ToString(CultureInfo.InvariantCulture);
        return new CustomerRecord($"quote:{id}", "quotation", SuiteFeed.Limit($"{q.Number} {q.Title}", 200), q.Status.ToString().ToLowerInvariant(),
            Localizer.Get(language, "status." + q.Status), q.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), $"{publicUrl}/quotes/{id}");
    }
}
