namespace QuotationCalculator.Core.Pricing;

/// <summary>What a quotation row represents. Used for grouping and reporting only; all kinds are priced the same way.</summary>
public enum LineKind
{
    Product = 0,
    Material = 1,
    Service = 2,
    Labor = 3,
}

/// <summary>How the selling price of a row is determined from its purchase cost.</summary>
public enum PricingMethod
{
    /// <summary>Unit price = unit cost × (1 + markup % / 100).</summary>
    Markup = 0,

    /// <summary>Unit price = unit cost / (1 − margin % / 100), so that the row reaches the given margin on its price.</summary>
    Margin = 1,

    /// <summary>The unit price is entered directly.</summary>
    FixedPrice = 2,
}

public enum DiscountType
{
    None = 0,

    /// <summary>A percentage of the subtotal after row discounts.</summary>
    Percent = 1,

    /// <summary>A fixed amount, excluding VAT, deducted from the subtotal after row discounts.</summary>
    Amount = 2,
}

/// <summary>One row of a quotation. All monetary values exclude VAT.</summary>
/// <param name="Quantity">Quantity in <paramref name="Unit"/>; must be greater than zero.</param>
/// <param name="UnitCost">Purchase cost per unit.</param>
/// <param name="PricingValue">Markup %, margin % or unit price, depending on <paramref name="Pricing"/>.</param>
/// <param name="DiscountPercent">Row discount, 0–100 %.</param>
/// <param name="VatRatePercent">VAT rate of the row, 0–100 %. Rates are configured by the user, never assumed.</param>
public sealed record QuoteLineInput(
    LineKind Kind,
    string Description,
    decimal Quantity,
    string Unit,
    decimal UnitCost,
    PricingMethod Pricing,
    decimal PricingValue,
    decimal DiscountPercent,
    decimal VatRatePercent);

public sealed record QuoteDiscount(DiscountType Type, decimal Value)
{
    public static QuoteDiscount None { get; } = new(DiscountType.None, 0m);
}

/// <summary>Rounding settings. See docs/calculations.md for the full rules.</summary>
/// <param name="CurrencyDecimals">Decimals of the currency's minor unit (2 for EUR and USD, 0 for JPY), 0–4.</param>
/// <param name="Mode">Midpoint rounding. Defaults to commercial rounding (half away from zero).</param>
public sealed record RoundingOptions(int CurrencyDecimals = 2, MidpointRounding Mode = MidpointRounding.AwayFromZero)
{
    public static RoundingOptions Default { get; } = new();

    public decimal Round(decimal value) => Math.Round(value, CurrencyDecimals, Mode);

    /// <summary>The smallest currency unit, e.g. 0.01.</summary>
    public decimal MinorUnit => CurrencyDecimals switch
    {
        0 => 1m,
        1 => 0.1m,
        2 => 0.01m,
        3 => 0.001m,
        _ => 0.0001m,
    };
}

public sealed record QuoteInput(IReadOnlyList<QuoteLineInput> Lines, QuoteDiscount Discount, RoundingOptions Rounding)
{
    public QuoteInput(IReadOnlyList<QuoteLineInput> lines)
        : this(lines, QuoteDiscount.None, RoundingOptions.Default)
    {
    }
}

/// <summary>Calculated figures of one row. Amounts are rounded to the currency's minor unit.</summary>
/// <param name="UnitPrice">Selling price per unit, excluding VAT, before discounts.</param>
/// <param name="CostTotal">Unit cost × quantity.</param>
/// <param name="GrossAmount">Unit price × quantity, before discounts.</param>
/// <param name="RowDiscount">Discount given on this row.</param>
/// <param name="NetAmount">Row amount after the row discount (shown on the quotation).</param>
/// <param name="QuoteDiscountShare">This row's share of the quotation-level discount.</param>
/// <param name="TaxableAmount">Net amount after all discounts; the base for VAT.</param>
/// <param name="Profit">Taxable amount − cost.</param>
/// <param name="MarginPercent">Profit / taxable amount × 100, or null when the taxable amount is zero.</param>
/// <param name="MarkupPercent">Profit / cost × 100, or null when the cost is zero.</param>
public sealed record LineResult(
    int Index,
    decimal UnitPrice,
    decimal CostTotal,
    decimal GrossAmount,
    decimal RowDiscount,
    decimal NetAmount,
    decimal QuoteDiscountShare,
    decimal TaxableAmount,
    decimal VatRatePercent,
    decimal Profit,
    decimal? MarginPercent,
    decimal? MarkupPercent);

public sealed record VatLine(decimal RatePercent, decimal TaxableAmount, decimal VatAmount, decimal TotalAmount);

public sealed record QuoteResult(
    IReadOnlyList<LineResult> Lines,
    decimal CostTotal,
    decimal GrossTotal,
    decimal RowDiscountTotal,
    decimal Subtotal,
    decimal QuoteDiscountTotal,
    decimal NetTotal,
    IReadOnlyList<VatLine> Vat,
    decimal VatTotal,
    decimal TotalIncludingVat,
    decimal Profit,
    decimal? MarginPercent,
    decimal? MarkupPercent)
{
    public bool HasNegativeMargin => Profit < 0m;
}
