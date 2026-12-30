using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;

namespace QuotationCalculator.Web.Services;

/// <summary>Converts stored quotations to the calculation engine's input.</summary>
public static class QuoteMapper
{
    /// <param name="preview">
    /// When true, rows without a description are still calculated, so the editor can show totals while the user is
    /// typing. Saving always validates the description.
    /// </param>
    public static QuoteInput ToInput(Quotation q, bool preview = false)
    {
        ArgumentNullException.ThrowIfNull(q);
        var lines = q.Lines
            .OrderBy(l => l.SortOrder)
            .Select(l => ToLineInput(l, preview))
            .ToList();
        return new QuoteInput(lines, new QuoteDiscount(q.DiscountType, q.DiscountType == DiscountType.None ? 0m : q.DiscountValue), new RoundingOptions(q.CurrencyDecimals));
    }

    public static QuoteLineInput ToLineInput(QuoteLine l, bool preview = false)
    {
        ArgumentNullException.ThrowIfNull(l);
        var description = preview && string.IsNullOrWhiteSpace(l.Description) ? "–" : l.Description;
        return new QuoteLineInput(l.Kind, description, l.Quantity, l.Unit, l.UnitCost, l.Pricing, l.PricingValue, l.DiscountPercent, l.VatRatePercent);
    }

    public static PricingScenario ToScenario(QuoteScenario s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new PricingScenario(s.Name, s.CostChangePercent, s.PriceChangePercent,
            s.OverrideDiscount ? new QuoteDiscount(s.DiscountType, s.DiscountType == DiscountType.None ? 0m : s.DiscountValue) : null);
    }

    /// <summary>Calculates a quotation, or returns null with the validation errors when it cannot be calculated.</summary>
    public static (QuoteResult? Result, IReadOnlyList<ValidationError> Errors) TryCalculate(Quotation q)
    {
        var input = ToInput(q);
        var errors = QuoteValidator.Validate(input);
        return errors.Count > 0 ? (null, errors) : (PricingEngine.Calculate(input), errors);
    }

    public static IReadOnlyList<ScenarioResult> CompareScenarios(Quotation q, string baseName)
    {
        ArgumentNullException.ThrowIfNull(q);
        return ScenarioCalculator.Compare(ToInput(q), baseName, q.Scenarios.OrderBy(s => s.SortOrder).Select(ToScenario));
    }

    /// <summary>Deep copy without database identities, for duplicating and for detached editing.</summary>
    public static Quotation Clone(Quotation q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var copy = CloneShallow(q);
        copy.Customer = q.Customer;
        copy.CreatedBy = null;
        copy.Lines = [.. q.Lines.OrderBy(l => l.SortOrder).Select(l => new QuoteLine
        {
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
            CatalogItemId = l.CatalogItemId,
            CatalogPrice = l.CatalogPrice,
            CatalogVatIncluded = l.CatalogVatIncluded,
            CostSource = l.CostSource,
        })];
        copy.Scenarios = [.. q.Scenarios.OrderBy(s => s.SortOrder).Select(s => new QuoteScenario
        {
            SortOrder = s.SortOrder,
            Name = s.Name,
            CostChangePercent = s.CostChangePercent,
            PriceChangePercent = s.PriceChangePercent,
            OverrideDiscount = s.OverrideDiscount,
            DiscountType = s.DiscountType,
            DiscountValue = s.DiscountValue,
        })];
        return copy;
    }

    private static Quotation CloneShallow(Quotation q) => new Quotation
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
        CreatedById = q.CreatedById,
        CreatedAt = q.CreatedAt,
        UpdatedAt = q.UpdatedAt,
        ConcurrencyStamp = q.ConcurrencyStamp,
    };
}
