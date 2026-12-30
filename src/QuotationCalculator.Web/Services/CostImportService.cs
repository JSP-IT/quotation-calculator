using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;

namespace QuotationCalculator.Web.Services;

/// <summary>How a cost of the file relates to the row of the quotation that already has it.</summary>
public enum CostMatch
{
    /// <summary>No row has the cost.</summary>
    New,

    /// <summary>A row has it, and the file has a new cost.</summary>
    Changed,

    /// <summary>A row has the same cost already.</summary>
    Same,

    /// <summary>The file has the cost that was imported, but the row's cost was changed by hand after that.</summary>
    ChangedByHand,

    /// <summary>The row got its cost from a newer file.</summary>
    Newer,
}

/// <summary>What to do with one cost of the file. A cost without a choice is left out.</summary>
/// <param name="LineId">The row whose cost is replaced, or null to add a new row.</param>
/// <param name="AllowSecondRow">The person wants the cost on this row too, although another row of the quotation has it.</param>
public sealed record CostChoice(string CostId, int? LineId, bool AllowSecondRow = false);

/// <summary>
/// Imports unit costs into the rows of a draft quotation. The file gives costs only; selling prices come from the
/// row's own pricing. Every rule is checked here, on the server, whatever the page showed.
/// </summary>
public sealed class CostImportService(IDbContextFactory<AppDbContext> dbFactory, QuoteService quotes, SettingsService settings, TimeProvider clock)
{
    /// <summary>The first row that has the cost, and how the file's cost relates to it.</summary>
    public static (CostMatch Match, QuoteLine? Line) Match(Quotation quote, UnitCostFile file, UnitCostItem cost, bool removeVat)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(cost);
        if (quote.Lines.FirstOrDefault(l => l.CostSource?.Id == cost.Id) is not { CostSource: { } source } line)
        {
            return (CostMatch.New, null);
        }

        if (source.ExportedAt > file.ExportedAt)
        {
            return (CostMatch.Newer, line);
        }

        var rowCost = cost.RowCost(removeVat);
        if (line.UnitCost == rowCost)
        {
            return (CostMatch.Same, line);
        }

        return (source.ImportedCost == rowCost ? CostMatch.ChangedByHand : CostMatch.Changed, line);
    }

    /// <summary>
    /// A new row for the cost: its name, unit and cost, quantity 1, and the company's default markup and VAT rate, as
    /// on any new row. The price is therefore never the bare cost by accident.
    /// </summary>
    public static QuoteLine NewLine(UnitCostFile file, UnitCostItem cost, bool removeVat, CompanySettings company, decimal defaultVatRate, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(cost);
        ArgumentNullException.ThrowIfNull(company);
        var source = file.ToSource(cost, removeVat, now);
        return new QuoteLine
        {
            Kind = cost.Kind == UnitCostKind.Hour ? LineKind.Labor : LineKind.Product,
            Description = cost.Name,
            Quantity = 1m,
            Unit = cost.Unit,
            UnitCost = source.ImportedCost,
            Pricing = PricingMethod.Markup,
            PricingValue = company.DefaultMarkupPercent,
            VatRatePercent = defaultVatRate,
            CostSource = source,
        };
    }

    /// <summary>
    /// Saves the chosen costs to a draft quotation, all or none. Returns the number of rows added or updated.
    /// </summary>
    /// <param name="concurrencyStamp">The stamp of the quotation that the person saw in the preview.</param>
    /// <param name="removeVat">Take the VAT out of costs that include it. Null is refused when a chosen cost includes VAT.</param>
    public async Task<ServiceResult<int>> ImportAsync(int quoteId, string concurrencyStamp, UnitCostFile file, IReadOnlyList<CostChoice> choices, bool? removeVat,
        int? userId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(choices);
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            if (userId is null || !await db.Users.AnyAsync(u => u.Id == userId && u.IsActive, ct))
            {
                return Fail(ErrorCodes.NotAllowed);
            }
        }

        // Saving compares the stamp again, so the status cannot change between this check and the save.
        var quote = await quotes.GetAsync(quoteId, ct);
        if (quote is null)
        {
            return Fail(ErrorCodes.NotFound);
        }

        if (quote.ConcurrencyStamp != concurrencyStamp)
        {
            return Fail(ErrorCodes.Concurrency);
        }

        if (quote.Status != QuoteStatus.Draft)
        {
            return Fail(ErrorCodes.NotDraft);
        }

        if (!string.Equals(file.Currency, quote.CurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return Fail(ErrorCodes.OtherCurrency);
        }

        if (choices.Count == 0)
        {
            return Fail(ErrorCodes.NothingChosen);
        }

        if (choices.Select(c => c.CostId).Distinct(StringComparer.Ordinal).Count() != choices.Count
            || choices.Where(c => c.LineId is not null).GroupBy(c => c.LineId).Any(g => g.Count() > 1))
        {
            return Fail(ErrorCodes.RowChosenTwice);
        }

        var now = clock.GetUtcNow();
        var company = await settings.GetAsync(ct);
        var rates = await settings.GetVatRatesAsync(activeOnly: true, ct);
        var defaultRate = (rates.FirstOrDefault(r => r.IsDefault) ?? rates.FirstOrDefault())?.RatePercent ?? 0m;
        var linked = quote.Lines.Select(l => l.CostSource?.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var choice in choices)
        {
            if (file.Costs.FirstOrDefault(c => c.Id == choice.CostId) is not { } cost)
            {
                return Fail(ErrorCodes.NotFound);
            }

            if (cost.Tax.VatIncluded && (removeVat is null || cost.RowCost(removeVat.Value) is null))
            {
                return Fail(removeVat is null ? ErrorCodes.VatNotChosen : ErrorCodes.VatRateUnknown);
            }

            if (choice.LineId is { } lineId)
            {
                if (quote.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line)
                {
                    return Fail(ErrorCodes.NotFound);
                }

                if (linked.Contains(cost.Id) && line.CostSource?.Id != cost.Id && !choice.AllowSecondRow)
                {
                    return Fail(ErrorCodes.AlreadyImported);
                }

                line.CostSource = file.ToSource(cost, removeVat ?? false, now);
                line.UnitCost = line.CostSource.ImportedCost;
            }
            else
            {
                if (linked.Contains(cost.Id) && !choice.AllowSecondRow)
                {
                    return Fail(ErrorCodes.AlreadyImported);
                }

                quote.Lines.Add(NewLine(file, cost, removeVat ?? false, company, defaultRate, now));
            }
        }

        for (var i = 0; i < quote.Lines.Count; i++)
        {
            quote.Lines[i].SortOrder = i;
        }

        try
        {
            var saved = await quotes.SaveAsync(quote, userId, ct);
            return saved.Succeeded ? ServiceResult<int>.Success(choices.Count) : ServiceResult<int>.Fail(saved.Errors);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Fail(ErrorCodes.Concurrency);
        }
    }

    private static ServiceResult<int> Fail(string code) => ServiceResult<int>.Fail(string.Empty, code);
}
