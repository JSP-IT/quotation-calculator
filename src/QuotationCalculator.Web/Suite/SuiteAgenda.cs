using System.Globalization;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>The answer of <c>GET /api/suite/agenda</c> (integration contract 1).</summary>
public sealed record AgendaResponse(int Contract, string App, string From, string To, IReadOnlyList<FeedItem> Items);

/// <summary>
/// The dated things of a range of days for the suite's calendars: the feed's agenda items of every day from
/// <c>from</c> to <c>to</c>, with the feed's ids, so clients can de-duplicate the two.
/// </summary>
public static class SuiteAgenda
{
    public const string Path = "/api/suite/agenda";
    public const int MaxItems = 500;
    public const int MaxDays = 92;

    /// <summary>The <c>scope</c> of the dashboard's "Today". Other values are ignored.</summary>
    public const string AllScope = "all";

    public static void MapSuiteAgenda(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, QuoteService quotes, SettingsService settings,
            TimeProvider clock, string? from, string? to, string? tz, string? scope, CancellationToken ct) =>
        {
            var (user, language, error) = await SuiteSummary.AuthorizeAsync(http, suite, users, settings, ct);
            if (user is null)
            {
                return error;
            }

            if (!TryGetRange(from, to, tz, clock, out var first, out var last, out var zone, out var problem))
            {
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: problem);
            }

            var items = Items(await quotes.ListAsync(status: QuoteStatus.Sent, ct: ct), first, last,
                new FeedView(user.Id, quotes.Today, zone, language, suite.PublicUrl), scope == AllScope);
            return Results.Json(new AgendaResponse(1, SuiteSummary.App, Day(first), Day(last), items));
        }).AllowAnonymous();

    /// <summary>
    /// The agenda items of the range, at most <see cref="MaxItems"/>, sorted by time and id. Every signed-in user sees
    /// every quotation, so both roles get the same items, and <paramref name="all"/> (<c>scope=all</c>) adds none: it only
    /// tells in the title that a quotation has expired.
    /// </summary>
    public static List<FeedItem> Items(IEnumerable<QuoteSummary> quotes, DateOnly from, DateOnly to, FeedView view, bool all) =>
        [.. SuiteFeed.AgendaItems(quotes, from, to, view, all).Take(MaxItems)];

    /// <summary>
    /// Reads the required <c>from</c> and <c>to</c> days (YYYY-MM-DD, <c>to</c> not before <c>from</c>, at most
    /// <see cref="MaxDays"/> days) and the optional <c>tz</c> (an IANA time zone; by default the server's).
    /// </summary>
    public static bool TryGetRange(string? from, string? to, string? tz, TimeProvider clock, out DateOnly first, out DateOnly last,
        out TimeZoneInfo zone, out string problem)
    {
        first = default;
        last = default;
        if (!SuiteFeed.TryGetDay(null, tz, clock, out _, out zone, out problem))
        {
            return false;
        }

        if (!TryParse(from, out first) || !TryParse(to, out last))
        {
            problem = "from and to must be dates in the form YYYY-MM-DD.";
            return false;
        }

        if (last < first)
        {
            problem = "to must not be before from.";
            return false;
        }

        if (last.DayNumber - first.DayNumber + 1 > MaxDays)
        {
            problem = $"The range can be at most {MaxDays.ToString(CultureInfo.InvariantCulture)} days.";
            return false;
        }

        return true;

        static bool TryParse(string? value, out DateOnly day) =>
            DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
