using System.Globalization;
using System.Text.Json.Serialization;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>One item of the JSP-IT Business Suite dashboard's "Today" feed.</summary>
public sealed record FeedItem(
    string Id,
    string Kind,
    string Time,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? End,
    bool AllDay,
    string Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail,
    string Tone,
    string Url,
    bool Mine);

/// <summary>
/// For whom the feed and the agenda are made: the person, today by the application's own clock (as in its lists and
/// numbers), and the time zone, language and public address of the answer.
/// </summary>
public sealed record FeedView(int UserId, DateOnly Today, TimeZoneInfo Zone, string Language, string PublicUrl);

/// <summary>The answer of <c>GET /api/suite/feed</c> (integration contract 1).</summary>
public sealed record FeedResponse(int Contract, string App, string Date, IReadOnlyList<FeedItem> Items);

public static class SuiteFeed
{
    public const string Path = "/api/suite/feed";
    public const int MaxItems = 50;
    public const int MaxTitle = 160;
    public const int MaxDetail = 200;

    public static void MapSuiteFeed(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, QuoteService quotes, SettingsService settings,
            TimeProvider clock, string? date, string? tz, CancellationToken ct) =>
        {
            var (user, language, error) = await SuiteSummary.AuthorizeAsync(http, suite, users, settings, ct);
            if (user is null)
            {
                return error;
            }

            if (!TryGetDay(date, tz, clock, out var day, out var zone, out var problem))
            {
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: problem);
            }

            var items = Items(await quotes.ListAsync(ct: ct), day, new FeedView(user.Id, quotes.Today, zone, language, suite.PublicUrl),
                clock.GetUtcNow());
            return Results.Json(new FeedResponse(1, SuiteSummary.App, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), items));
        }).AllowAnonymous();

    /// <summary>
    /// The items of the day. Every signed-in user of the quotation tool sees every quotation, so both roles get the same
    /// items, and only <c>mine</c> tells whose they are: the sent quotations whose validity ends on the day (agenda) and the quotations sent, accepted or rejected
    /// during the day until now (activity).
    /// </summary>
    public static List<FeedItem> Items(IEnumerable<QuoteSummary> quotes, DateOnly day, FeedView view, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        ArgumentNullException.ThrowIfNull(view);
        var list = quotes as IReadOnlyCollection<QuoteSummary> ?? [.. quotes];
        return
        [
            .. AgendaItems(list, day, day, view, all: true)
                .Concat(now is { } time ? ActivityItems(list, day, view, time) : [])
                .OrderBy(i => i.Time, StringComparer.Ordinal)
                .ThenBy(i => i.Title, StringComparer.Ordinal)
                .Take(MaxItems),
        ];
    }

    /// <summary>
    /// The agenda items of the days from <paramref name="from"/> to <paramref name="to"/>, sorted by time and id: the sent
    /// quotations whose validity ends on the day, all-day. The feed and the agenda endpoint share them, so a quotation has
    /// the same id in both. One without an answer stays on its day after it has expired. The tones follow the views of the
    /// quotation list and the numbers: <c>danger</c> is <see cref="QuoteView.Expired"/> and <c>warning</c> is
    /// <see cref="QuoteView.ExpiringSoon"/>. With <paramref name="all"/> (<c>scope=all</c>) the title of an expired one
    /// says so; a calendar keeps the title that it already has.
    /// </summary>
    public static IEnumerable<FeedItem> AgendaItems(IEnumerable<QuoteSummary> quotes, DateOnly from, DateOnly to, FeedView view, bool all)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        ArgumentNullException.ThrowIfNull(view);
        return quotes
            .Where(q => q.Status == QuoteStatus.Sent && q.ValidUntil >= from && q.ValidUntil <= to)
            .Select(q => new FeedItem(
                $"quote:{q.Id.ToString(CultureInfo.InvariantCulture)}:valid_until",
                "agenda",
                Rfc3339(StartOfDay(q.ValidUntil, view.Zone)),
                null,
                true,
                Limit(Localizer.Format(view.Language, all && q.IsExpired(view.Today) ? "suite.feed.expired" : "suite.feed.validUntil", q.Number, q.Title),
                    MaxTitle),
                Detail(q),
                QuoteService.InView(q, QuoteView.Expired, view.Today) ? "danger"
                    : QuoteService.InView(q, QuoteView.ExpiringSoon, view.Today) ? "warning" : "neutral",
                QuoteUrl(view.PublicUrl, q),
                IsMine(q, view)))
            .OrderBy(i => i.Time, StringComparer.Ordinal)
            .ThenBy(i => i.Id, StringComparer.Ordinal);
    }

    /// <summary>
    /// The quotations sent, accepted or rejected during the day, at the stored time of the status change and at most
    /// <paramref name="now"/>. Quotations saved before the time was stored have none and are left out.
    /// </summary>
    public static IEnumerable<FeedItem> ActivityItems(IEnumerable<QuoteSummary> quotes, DateOnly day, FeedView view, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        ArgumentNullException.ThrowIfNull(view);
        var start = StartOfDay(day, view.Zone);
        var end = StartOfDay(day.AddDays(1), view.Zone);
        return quotes
            .Where(q => q.StatusChangedAt is { } changed && changed >= start && changed < end && changed <= now
                && q.Status is QuoteStatus.Sent or QuoteStatus.Accepted or QuoteStatus.Rejected)
            .Select(q =>
            {
                var status = q.Status switch
                {
                    QuoteStatus.Sent => "sent",
                    QuoteStatus.Accepted => "accepted",
                    _ => "rejected",
                };
                return new FeedItem(
                    $"quote:{q.Id.ToString(CultureInfo.InvariantCulture)}:{status}",
                    "activity",
                    Rfc3339(TimeZoneInfo.ConvertTime(q.StatusChangedAt!.Value, view.Zone)),
                    null,
                    false,
                    Limit(Localizer.Format(view.Language, "suite.feed." + status, q.Number, q.Title), MaxTitle),
                    Detail(q),
                    q.Status == QuoteStatus.Accepted ? "good" : "neutral",
                    QuoteUrl(view.PublicUrl, q),
                    IsMine(q, view));
            });
    }

    /// <summary>A quotation is the person's own when they made it, as in the notifications.</summary>
    private static bool IsMine(QuoteSummary q, FeedView view) => q.CreatedById == view.UserId;

    private static string? Detail(QuoteSummary q) => string.IsNullOrWhiteSpace(q.CustomerName) ? null : Limit(q.CustomerName, MaxDetail);

    private static string QuoteUrl(string publicUrl, QuoteSummary q) => $"{publicUrl}/quotes/{q.Id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Reads the <c>date</c> (YYYY-MM-DD) and <c>tz</c> (an IANA time zone) parameters. Without them the day is today
    /// in the time zone of the server, which the application uses for its dates.
    /// </summary>
    public static bool TryGetDay(string? date, string? tz, TimeProvider clock, out DateOnly day, out TimeZoneInfo zone, out string problem)
    {
        ArgumentNullException.ThrowIfNull(clock);
        day = default;
        problem = string.Empty;
        zone = clock.LocalTimeZone;
        if (!string.IsNullOrEmpty(tz))
        {
            if (FindZone(tz) is not { } found)
            {
                problem = "tz must be an IANA time zone, such as Europe/Helsinki.";
                return false;
            }

            zone = found;
        }

        if (string.IsNullOrEmpty(date))
        {
            day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
            return true;
        }

        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
        {
            problem = "date must be a date in the form YYYY-MM-DD.";
            return false;
        }

        return true;
    }

    /// <summary>An IANA time zone of the system by its id, or null.</summary>
    public static TimeZoneInfo? FindZone(string id) =>
        id.Length <= 64 && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) && zone.HasIanaId ? zone : null;

    /// <summary>The first moment of the day in the time zone (later than midnight on a day that starts with a clock change).</summary>
    public static DateTimeOffset StartOfDay(DateOnly day, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(15);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    /// <summary>RFC 3339 with the offset, to the second: <c>2026-12-07T10:00:00+02:00</c>.</summary>
    public static string Rfc3339(DateTimeOffset time) => time.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>The text cut to at most the given number of characters, with an ellipsis when cut.</summary>
    public static string Limit(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= max)
        {
            return text;
        }

        var cut = max - 1;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut].TrimEnd() + "…";
    }
}
