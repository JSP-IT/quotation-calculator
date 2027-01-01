using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;

namespace QuotationCalculator.Web.Services;

/// <summary>Quotation numbers, PREFIX-YYYY-NNNN. A number is given once: see <see cref="QuoteNumberSeries"/>.</summary>
public static partial class QuoteNumbers
{
    /// <summary>The largest running number that is followed.</summary>
    public const int Max = 999_999_999;

    /// <summary>
    /// The next number of the year, remembered as given when the caller saves. The caller has a transaction, so that two
    /// people who save at the same moment do not get the same one.
    /// </summary>
    public static async Task<string> NextAsync(AppDbContext db, string prefix, int year, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var start = $"{prefix}-{year.ToString(CultureInfo.InvariantCulture)}-";
        // Demo quotations have numbers of their own and never move the real numbering.
        var numbers = await db.Quotations.AsNoTracking().Where(q => !q.IsDemo && q.Number.StartsWith(start)).Select(q => q.Number).ToListAsync(ct);
        var given = await db.QuoteNumbers.FindAsync([prefix, year], ct);
        var next = numbers.Select(n => Parse(n)?.Highest ?? 0).Append(given?.Highest ?? 0).Max() + 1;
        await RecordAsync(db, [new QuoteNumberSeries { Prefix = prefix, Year = year, Highest = next }], ct);
        return start + next.ToString("0000", CultureInfo.InvariantCulture);
    }

    /// <summary>Remembers numbers that have been given, when the caller saves. A lower number than the known one changes nothing.</summary>
    public static async Task RecordAsync(AppDbContext db, IEnumerable<QuoteNumberSeries> given, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(given);
        foreach (var number in given)
        {
            if (await db.QuoteNumbers.FindAsync([number.Prefix, number.Year], ct) is { } known)
            {
                known.Highest = Math.Max(known.Highest, number.Highest);
            }
            else
            {
                db.QuoteNumbers.Add(number);
            }
        }
    }

    /// <summary>The series of each quotation's number; numbers of another form are left out.</summary>
    public static IEnumerable<QuoteNumberSeries> Of(IEnumerable<Quotation> quotations) =>
        quotations.Select(q => Parse(q.Number)).OfType<QuoteNumberSeries>();

    private static QuoteNumberSeries? Parse(string number) =>
        Form().Match(number) is { Success: true, Groups: var parts }
            ? new QuoteNumberSeries
            {
                Prefix = parts[1].Value,
                Year = int.Parse(parts[2].ValueSpan, CultureInfo.InvariantCulture),
                Highest = int.Parse(parts[3].ValueSpan, CultureInfo.InvariantCulture),
            }
            : null;

    [GeneratedRegex(@"^(.+)-([0-9]{1,4})-([0-9]{1,9})\z")]
    private static partial Regex Form();
}
