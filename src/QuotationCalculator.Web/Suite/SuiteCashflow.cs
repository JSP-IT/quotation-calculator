using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>
/// One expected payment for the suite's cash flow forecast (integration contract 1). Amounts are decimal strings with
/// two decimals; <c>Vat</c> is the VAT included in <c>Amount</c>.
/// </summary>
public sealed record CashflowItem(
    string Id,
    string Source,
    string Direction,
    string Date,
    string Amount,
    string? Vat,
    string Title,
    string Counterparty,
    string Status,
    int? Probability,
    string Url);

/// <summary>The answer of <c>GET /api/suite/cashflow</c> (integration contract 1).</summary>
public sealed record CashflowResponse(int Contract, string App, string Currency, IReadOnlyList<CashflowItem> Items);

/// <summary>
/// A sent or accepted quotation as the cash flow needs it, with its total including VAT and the VAT in it calculated
/// from its rows. <c>HasContractDraft</c>: a contract draft was made from it in Contract Reminder (the quotation
/// stores the draft's link).
/// </summary>
public sealed record CashflowQuote(
    int Id,
    string Number,
    string Title,
    string? CustomerName,
    QuoteStatus Status,
    DateOnly IssueDate,
    DateOnly ValidUntil,
    DateTimeOffset? StatusChangedAt,
    string CurrencyCode,
    string Terms,
    decimal TotalIncludingVat,
    decimal VatTotal,
    bool HasContractDraft = false);

/// <summary>
/// The income that the quotations are expected to bring, for Cashflow Planner's forecast: every sent quotation that has
/// not expired and every accepted one, as one payment in on its expected payment date (see
/// <see cref="ExpectedDate"/>). Drafts, rejected and expired quotations are left out, and so are quotations from which
/// a contract draft was made in Contract Reminder: from then on the contract there carries the payments in Contract
/// Reminder's own answer, and counting the quotation too would count the income twice. Every signed-in user of the
/// quotation tool sees every quotation with its amounts, so both roles get the same items.
/// </summary>
public static partial class SuiteCashflow
{
    public const string Path = "/api/suite/cashflow";
    public const int MaxItems = 2000;
    public const int MaxDaysApart = 731;
    public const int MaxTitle = 160;
    public const int MaxCounterparty = 160;

    /// <summary>The payment term when the quotation's terms do not state one, in days from the acceptance.</summary>
    public const int DefaultPaymentTermDays = 14;

    /// <summary>The longest payment term read from the terms; a longer number is taken as something else.</summary>
    public const int MaxPaymentTermDays = 365;

    public const string RangeProblem = "from and to must be days in the form YYYY-MM-DD, with to not before from and at most 731 days after it.";

    public static void MapSuiteCashflow(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, SettingsService settings,
            IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, string? from, string? to, CancellationToken ct) =>
        {
            var (user, language, error) = await SuiteSummary.AuthorizeAsync(http, suite, users, settings, ct);
            if (user is null)
            {
                return error;
            }

            if (!TryGetRange(from, to, out var first, out var last))
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "invalid_range", RangeProblem);
            }

            var currency = (await settings.GetAsync(ct)).CurrencyCode;
            var zone = clock.LocalTimeZone;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
            var quotes = await QuotesAsync(dbFactory, first, last, today, zone, currency, ct);
            return Results.Json(new CashflowResponse(1, SuiteSummary.App, currency, Items(quotes, first, last, today, zone, currency, language, suite.PublicUrl)));
        }).AllowAnonymous();

    /// <summary>
    /// Reads the required <c>from</c> and <c>to</c> days (YYYY-MM-DD, both included), <c>to</c> not before <c>from</c>
    /// and at most <see cref="MaxDaysApart"/> days after it.
    /// </summary>
    public static bool TryGetRange(string? from, string? to, out DateOnly first, out DateOnly last)
    {
        last = default;
        return TryParse(from, out first) && TryParse(to, out last) && last >= first && last.DayNumber - first.DayNumber <= MaxDaysApart;

        static bool TryParse(string? value, out DateOnly day) =>
            DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    /// <summary>
    /// The quotations that may have a payment in the range, in the app's currency and without a contract draft (see
    /// <see cref="Counts"/>), with their totals calculated from their rows. The rows are read only for the quotations
    /// whose expected payment date is in the range.
    /// </summary>
    public static async Task<List<CashflowQuote>> QuotesAsync(IDbContextFactory<AppDbContext> dbFactory, DateOnly from, DateOnly to, DateOnly today,
        TimeZoneInfo zone, string currency, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dbFactory);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var candidates = (await db.Quotations.AsNoTracking()
                .Where(q => (q.Status == QuoteStatus.Sent || q.Status == QuoteStatus.Accepted) && q.CurrencyCode == currency)
                .Select(q => new CashflowQuote(q.Id, q.Number, q.Title, q.Customer != null ? q.Customer.Name : null, q.Status, q.IssueDate, q.ValidUntil,
                    q.StatusChangedAt, q.CurrencyCode, q.Terms, 0m, 0m, q.ContractUrl != null))
                .ToListAsync(ct))
            .Where(q => Counts(q, today, currency) && ExpectedDate(q, zone) is { } date && date >= from && date <= to)
            .ToList();
        if (candidates.Count == 0)
        {
            return candidates;
        }

        var ids = candidates.Select(q => q.Id).ToList();
        var full = await db.Quotations.AsNoTracking().Include(q => q.Lines).AsSplitQuery()
            .Where(q => ids.Contains(q.Id))
            .ToDictionaryAsync(q => q.Id, ct);
        var result = new List<CashflowQuote>(candidates.Count);
        foreach (var q in candidates)
        {
            // A quotation deleted between the two reads is left out.
            if (full.TryGetValue(q.Id, out var quote))
            {
                var (total, vat) = Totals(quote);
                result.Add(q with { TotalIncludingVat = total, VatTotal = vat });
            }
        }

        return result;
    }

    /// <summary>
    /// The total including VAT and the VAT in it, calculated from the quotation's rows as the editor and the PDF do.
    /// A saved quotation always calculates; should it not, the totals stored when it was saved are used.
    /// </summary>
    public static (decimal Total, decimal Vat) Totals(Quotation quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        var (result, _) = QuoteMapper.TryCalculate(quote);
        return result is null
            ? (quote.TotalIncludingVat, quote.TotalIncludingVat - quote.NetTotal)
            : (result.TotalIncludingVat, result.VatTotal);
    }

    /// <summary>
    /// The items of the range, at most <see cref="MaxItems"/>, sorted by date and quotation, the nearest kept: the sent
    /// quotations that have not expired and the accepted ones, in the app's currency, without a contract draft, with a
    /// total above zero.
    /// </summary>
    public static List<CashflowItem> Items(IEnumerable<CashflowQuote> quotes, DateOnly from, DateOnly to, DateOnly today, TimeZoneInfo zone,
        string currency, string language, string publicUrl)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        return
        [
            .. quotes
                .Where(q => Counts(q, today, currency))
                .Select(q => (Quote: q, Date: ExpectedDate(q, zone), Amount: Round(q.TotalIncludingVat)))
                .Where(x => x.Date is { } date && date >= from && date <= to && x.Amount > 0m)
                .OrderBy(x => x.Date)
                .ThenBy(x => x.Quote.Id)
                .Take(MaxItems)
                .Select(x => Item(x.Quote, x.Date!.Value, x.Amount, language, publicUrl)),
        ];
    }

    /// <summary>
    /// A sent quotation that has not expired, or an accepted one, in the currency, from which no contract draft was
    /// made in Contract Reminder. A quotation with a draft is left out whatever its status: the draft, and the contract
    /// once it is active, are Contract Reminder's income from then on.
    /// </summary>
    public static bool Counts(CashflowQuote quote, DateOnly today, string currency)
    {
        ArgumentNullException.ThrowIfNull(quote);
        return quote.CurrencyCode == currency
            && !quote.HasContractDraft
            && (quote.Status == QuoteStatus.Accepted || (quote.Status == QuoteStatus.Sent && quote.ValidUntil >= today));
    }

    /// <summary>
    /// When the customer is expected to pay: the payment term (<see cref="PaymentTermDays"/>, otherwise
    /// <see cref="DefaultPaymentTermDays"/> days) counted from the acceptance. An accepted quotation counts from the day it
    /// was accepted in the app's time zone (its issue date when it was accepted before version 0.4.0, which did not
    /// store the time); a sent one from the last day the customer can accept it, its validity's end. Null only for a
    /// date beyond the calendar.
    /// </summary>
    public static DateOnly? ExpectedDate(CashflowQuote quote, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(zone);
        var basis = quote.Status == QuoteStatus.Accepted
            ? quote.StatusChangedAt is { } accepted ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(accepted, zone).DateTime) : quote.IssueDate
            : quote.ValidUntil;
        var days = PaymentTermDays(quote.Terms) ?? DefaultPaymentTermDays;
        return basis.DayNumber > DateOnly.MaxValue.DayNumber - days ? null : basis.AddDays(days);
    }

    /// <summary>
    /// The payment term that the quotation's terms state, in days, or null when they state none: the first of
    /// "14 days net", "net 30", "payment term 14 days", "terms of payment: 30 days", "14 päivää netto", "14 pv netto",
    /// "netto 14 pv", "maksuehto 14 päivää" and "maksuaika 21 pv", in any case. A number above
    /// <see cref="MaxPaymentTermDays"/> is not taken as a payment term.
    /// </summary>
    public static int? PaymentTermDays(string? terms)
    {
        if (string.IsNullOrWhiteSpace(terms))
        {
            return null;
        }

        try
        {
            foreach (Match match in PaymentTerm().Matches(terms))
            {
                if (int.TryParse(match.Groups["days"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days <= MaxPaymentTermDays)
                {
                    return days;
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Unusual text: the default term applies.
        }

        return null;
    }

    private static CashflowItem Item(CashflowQuote q, DateOnly date, decimal amount, string language, string publicUrl)
    {
        var id = "quote:" + q.Id.ToString(CultureInfo.InvariantCulture);
        var accepted = q.Status == QuoteStatus.Accepted;
        return new CashflowItem(
            id,
            id,
            "in",
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Money(amount),
            Money(Round(q.VatTotal)),
            SuiteFeed.Limit(Localizer.Format(language, "suite.cashflow.title", q.Number, q.Title).Trim(), MaxTitle),
            SuiteFeed.Limit(q.CustomerName?.Trim() ?? string.Empty, MaxCounterparty),
            accepted ? "accepted" : "sent",
            // The customer has accepted: the payment is certain as far as the app knows. The win probability of a sent
            // quotation is set in Cashflow Planner.
            accepted ? 100 : null,
            $"{publicUrl}/quotes/{q.Id.ToString(CultureInfo.InvariantCulture)}");
    }

    /// <summary>An amount to the cent, halves away from zero (also for a currency with more decimals).</summary>
    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"(?:\b(?<days>\d{1,3})\s*(?:days?|d|päivää|päivä|pv|vrk)\.?\s+net(?:to)?\b)|(?:\bnet(?:to)?\s+(?<days>\d{1,3})\b)|(?:\b(?:payment\s+terms?|terms\s+of\s+payment|maksuehto|maksuaika)\s*:?\s*(?<days>\d{1,3})\s*(?:days?|d|päivää|päivä|pv|vrk)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PaymentTerm();
}
