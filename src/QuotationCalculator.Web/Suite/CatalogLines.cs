using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Suite;

/// <summary>
/// Turns an item of Price List Builder into an ordinary quotation row, in the quotation's conventions: the row's unit
/// price excludes VAT, so a price that includes VAT is divided by 1 + VAT rate and rounded like any amount of the
/// quotation (to the currency's minor unit, halves away from zero), with decimal arithmetic.
/// </summary>
public static class CatalogLines
{
    private const int MaxDescription = 500;
    private const int MaxUnit = 20;

    /// <summary>
    /// Why the item cannot be added to the quotation, as a message key with its arguments, or null when it can.
    /// </summary>
    public static (string Key, object[] Args)? Problem(CatalogItem item, Quotation quote)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(quote);
        if (!string.Equals(item.Currency, quote.CurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return ("catalog.otherCurrency", [item.Currency, quote.CurrencyCode]);
        }

        if (item.VatIncluded && item.VatRate is null)
        {
            return ("catalog.noVatRate", []);
        }

        var net = NetUnitPrice(item, quote.CurrencyDecimals);
        return net is < 0m or > QuoteValidator.MaxAmount ? ("catalog.priceOutOfRange", []) : null;
    }

    /// <summary>The unit price excluding VAT. A price without VAT is taken as it is; it has at most 4 decimals.</summary>
    public static decimal NetUnitPrice(CatalogItem item, int currencyDecimals)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.VatIncluded && item.VatRate is { } rate
            ? new RoundingOptions(currencyDecimals).Round(item.Price * 100m / (100m + rate))
            : item.Price;
    }

    /// <summary>
    /// A new row for the item: name (with the description when both fit), unit, quantity 1, the unit price excluding
    /// VAT as a fixed price and the item's VAT rate, or <paramref name="defaultVatRate"/> when the price list has none.
    /// The purchase cost is not in the price list, so it starts at zero like on any new fixed-price row.
    /// </summary>
    public static QuoteLine ToLine(CatalogItem item, Quotation quote, decimal defaultVatRate)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(quote);
        var description = item.Description.Length > 0 && item.Name.Length + 3 + item.Description.Length <= MaxDescription
            ? $"{item.Name} – {item.Description}"
            : Shorten(item.Name, MaxDescription);
        var unit = item.Unit.Length > 0 ? Shorten(item.Unit, MaxUnit) : quote.Language == Localizer.Finnish ? "kpl" : "pcs";
        return new QuoteLine
        {
            Kind = LineKind.Product,
            Description = description,
            Quantity = 1m,
            Unit = unit,
            UnitCost = 0m,
            Pricing = PricingMethod.FixedPrice,
            PricingValue = NetUnitPrice(item, quote.CurrencyDecimals),
            DiscountPercent = 0m,
            VatRatePercent = item.VatRate ?? defaultVatRate,
        };
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
