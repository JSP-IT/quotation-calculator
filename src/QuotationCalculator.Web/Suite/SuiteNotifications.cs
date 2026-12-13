using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>A kind of notification that the app can send to the person, with its translated name.</summary>
public sealed record NotificationKind(string Id, string Label);

/// <summary>One notification for the bell and the notification panel of the JSP-IT Business Suite dashboard.</summary>
public sealed record NotificationItem(
    string Id,
    string Kind,
    string Severity,
    string Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail,
    string Time,
    string Url);

/// <summary>The answer of <c>GET /api/suite/notifications</c> (integration contract 1).</summary>
public sealed record NotificationsResponse(int Contract, string App, IReadOnlyList<NotificationKind> Kinds, IReadOnlyList<NotificationItem> Items);

/// <summary>A sent quotation as the notifications need it: who made it and when it was sent.</summary>
public sealed record SentQuote(int Id, string Number, string Title, string? CustomerName, DateOnly ValidUntil, DateTimeOffset? SentAt);

/// <summary>
/// What the person should know, from the data the app already has: the sent quotations the person made whose validity
/// is about to end, so they can contact the customer in time. The dashboard keeps the read and dismissed marks; the app
/// only answers what is true now.
/// </summary>
public static partial class SuiteNotifications
{
    public const string Path = "/api/suite/notifications";
    public const int MaxItems = 100;

    public const string QuoteExpiring = "quote_expiring";

    /// <summary>Every kind. Both roles can receive each of them.</summary>
    public static readonly IReadOnlyList<string> Kinds = [QuoteExpiring];

    /// <summary>Without <c>since</c> the notifications of the last 30 days.</summary>
    public static readonly TimeSpan DefaultRange = TimeSpan.FromDays(30);

    /// <summary>The answer to a <c>since</c> parameter that is not an RFC 3339 time.</summary>
    public const string SinceProblem = "since must be an RFC 3339 date and time with an offset, such as 2026-11-12T08:00:00Z.";

    public static void MapSuiteNotifications(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, SettingsService settings,
            IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, string? since, CancellationToken ct) =>
        {
            var (user, language, error) = await SuiteSummary.AuthorizeAsync(http, suite, users, settings, ct);
            if (user is null)
            {
                return error;
            }

            var now = clock.GetUtcNow();
            if (!TryGetSince(since, now, out var from))
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "validation", SinceProblem);
            }

            var quotes = await SentQuotesAsync(dbFactory, user.Id, ct);
            var items = Items(quotes, from, now, clock.LocalTimeZone, language, suite.PublicUrl);
            return Results.Json(new NotificationsResponse(1, SuiteSummary.App, KindList(language), items));
        }).AllowAnonymous();

    /// <summary>The kinds with their labels in the language.</summary>
    public static List<NotificationKind> KindList(string language) =>
        [.. Kinds.Select(k => new NotificationKind(k, Localizer.Get(language, "suite.kind." + k)))];

    /// <summary>
    /// Reads <c>since</c>: an RFC 3339 date and time with <c>Z</c> or an offset. Without it, 30 days before now.
    /// </summary>
    public static bool TryGetSince(string? since, DateTimeOffset now, out DateTimeOffset from)
    {
        from = now - DefaultRange;
        if (string.IsNullOrEmpty(since))
        {
            return true;
        }

        if (since.Length > 40 || !Rfc3339().IsMatch(since)
            || !DateTimeOffset.TryParse(since.ToUpperInvariant(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        from = parsed;
        return true;
    }

    /// <summary>The sent quotations that the user made.</summary>
    public static async Task<List<SentQuote>> SentQuotesAsync(IDbContextFactory<AppDbContext> dbFactory, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dbFactory);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Quotations.AsNoTracking()
            .Where(q => q.Status == QuoteStatus.Sent && q.CreatedById == userId)
            .Select(q => new SentQuote(q.Id, q.Number, q.Title, q.Customer != null ? q.Customer.Name : null, q.ValidUntil, q.StatusChangedAt))
            .ToListAsync(ct);
    }

    /// <summary>
    /// The notifications whose time is from <paramref name="since"/> up to <paramref name="now"/>, newest first, at most
    /// <see cref="MaxItems"/>: a sent quotation whose validity ends within <see cref="QuoteService.ExpiringSoonDays"/>
    /// days (the "Expiring within 7 days" view), from the start of the first day of that window in the app's time zone,
    /// or from when it was sent if that was later. Once the validity has ended the notification is gone.
    /// </summary>
    public static List<NotificationItem> Items(IEnumerable<SentQuote> quotes, DateTimeOffset since, DateTimeOffset now, TimeZoneInfo zone,
        string language, string publicUrl)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        ArgumentNullException.ThrowIfNull(zone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var culture = Localizer.CultureFor(language);
        var result = new List<(DateTimeOffset At, NotificationItem Item)>();
        foreach (var q in quotes)
        {
            if (q.ValidUntil < today || q.ValidUntil > today.AddDays(QuoteService.ExpiringSoonDays))
            {
                continue;
            }

            var at = SuiteFeed.StartOfDay(q.ValidUntil.AddDays(-QuoteService.ExpiringSoonDays), zone);
            if (q.SentAt is { } sent && sent > at)
            {
                at = sent;
            }

            if (at < since || at > now)
            {
                continue;
            }

            var id = q.Id.ToString(CultureInfo.InvariantCulture);
            result.Add((at, new NotificationItem(
                $"quote:{id}:expiring",
                QuoteExpiring,
                "warning",
                SuiteFeed.Limit(Localizer.Format(language, "suite.notify.expiring", Formatter.Date(q.ValidUntil, culture), q.Number, q.Title), SuiteFeed.MaxTitle),
                string.IsNullOrWhiteSpace(q.CustomerName) ? null : SuiteFeed.Limit(q.CustomerName, SuiteFeed.MaxDetail),
                SuiteFeed.Rfc3339(TimeZoneInfo.ConvertTime(at, zone)),
                $"{publicUrl}/quotes/{id}")));
        }

        return [.. result.OrderByDescending(r => r.At).ThenBy(r => r.Item.Id, StringComparer.Ordinal).Take(MaxItems).Select(r => r.Item)];
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}[Tt]\d{2}:\d{2}:\d{2}(\.\d{1,9})?([Zz]|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Rfc3339();
}
