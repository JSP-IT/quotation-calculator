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
    /// Whether the price list's price of the item differs from the one the row took when it was added (or when it last
    /// took the new price): the price as the list gives it, or whether it includes VAT.
    /// </summary>
    public static bool PriceChanged(QuoteLine line, CatalogItem item)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(item);
        return line.CatalogPrice != item.Price || line.CatalogVatIncluded != item.VatIncluded;
    }

    /// <summary>
    /// Gives the row the item's current price, as adding the item anew would: the unit price excluding VAT as a fixed
    /// price and the item's VAT rate (the row's own rate stays when the list has none). The rest of the row stays.
    /// Call only when <see cref="Problem"/> has nothing against the item.
    /// </summary>
    public static void TakePrice(QuoteLine line, CatalogItem item, Quotation quote)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(quote);
        line.Pricing = PricingMethod.FixedPrice;
        line.PricingValue = NetUnitPrice(item, quote.CurrencyDecimals);
        line.VatRatePercent = item.VatRate ?? line.VatRatePercent;
        line.CatalogPrice = item.Price;
        line.CatalogVatIncluded = item.VatIncluded;
    }

    /// <summary>
    /// A new row for the item: name (with the description when both fit), unit, quantity 1, the unit price excluding
    /// VAT as a fixed price and the item's VAT rate, or <paramref name="defaultVatRate"/> when the price list has none.
    /// The purchase cost is not in the price list, so it starts at zero like on any new fixed-price row. The row
    /// remembers the item and its price, so that the editor can tell when the price list's price has changed since.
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
            CatalogItemId = item.Id,
            CatalogPrice = item.Price,
            CatalogVatIncluded = item.VatIncluded,
        };
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}

/// <summary>What a row added from a price list has to say about the price list now.</summary>
public enum CatalogHintKind
{
    /// <summary>The price list's price has changed since the row took it.</summary>
    PriceChanged,

    /// <summary>The item is no longer in the price lists the person can see.</summary>
    Removed,
}

/// <param name="Item">The item as it is now; null when it was removed.</param>
public sealed record CatalogHint(CatalogHintKind Kind, CatalogItem? Item);

/// <summary>
/// The result of checking a quotation's rows against Price List Builder's catalog: the items asked about and those
/// that came back. Only an item that was asked about and did not come back counts as removed.
/// </summary>
public sealed class CatalogCheck
{
    private readonly HashSet<string> asked;
    private readonly Dictionary<string, CatalogItem> items;

    public CatalogCheck(IEnumerable<string> asked, IEnumerable<CatalogItem> items)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(items);
        this.asked = [.. asked];
        this.items = [];
        foreach (var item in items)
        {
            this.items[item.Id] = item;
        }
    }

    /// <summary>A row added from the price list after the check: its price is the current one.</summary>
    public void Add(CatalogItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        asked.Add(item.Id);
        items[item.Id] = item;
    }

    /// <summary>The hint for a row, or null when the row has nothing to say.</summary>
    public CatalogHint? Hint(QuoteLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.CatalogItemId is not { } id || !asked.Contains(id))
        {
            return null;
        }

        if (!items.TryGetValue(id, out var item))
        {
            return new CatalogHint(CatalogHintKind.Removed, null);
        }

        return CatalogLines.PriceChanged(line, item) ? new CatalogHint(CatalogHintKind.PriceChanged, item) : null;
    }
}
