using System.Globalization;

namespace QuotationCalculator.Web.Localization;

/// <summary>Formats money, percentages and dates for display. Values are never parsed back from these strings.</summary>
public static class Formatter
{
    private static readonly Dictionary<string, string> Symbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EUR"] = "€",
        ["USD"] = "$",
        ["GBP"] = "£",
    };

    public static string Money(decimal value, string currencyCode, int decimals, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var number = value.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), culture);
        var symbol = Symbols.TryGetValue(currencyCode, out var s) ? s : currencyCode.ToUpperInvariant();

        // Finnish puts the symbol after the amount; English puts a one-character symbol before it.
        if (culture.TwoLetterISOLanguageName == "fi" || symbol.Length > 1)
        {
            return number + "\u00a0" + symbol;
        }

        return value < 0 ? "-" + symbol + number.TrimStart('-') : symbol + number;
    }

    /// <summary>A cost per unit with two to four decimals: 33.3571 → "€33.3571", 12 → "€12.00".</summary>
    public static string UnitCost(decimal value, string currencyCode, CultureInfo? culture = null) =>
        Money(value, currencyCode, Math.Clamp(Core.Pricing.QuoteValidator.Decimals(value), 2, 4), culture);

    public static string Percent(decimal? value, CultureInfo? culture = null, int decimals = 1)
    {
        if (value is null)
        {
            return "–";
        }

        culture ??= CultureInfo.CurrentCulture;
        var number = Math.Round(value.Value, decimals, MidpointRounding.AwayFromZero)
            .ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), culture);
        return culture.TwoLetterISOLanguageName == "fi" ? number + "\u00a0%" : number + "%";
    }

    /// <summary>A rate as entered, without trailing zeros: 25.5 → "25,5 %".</summary>
    public static string Rate(decimal value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var number = (value / 1.0000000000000000000000000000m).ToString(culture);
        return culture.TwoLetterISOLanguageName == "fi" ? number + "\u00a0%" : number + "%";
    }

    public static string Quantity(decimal value, CultureInfo? culture = null) =>
        (value / 1.0000000000000000000000000000m).ToString("#,0.####", culture ?? CultureInfo.CurrentCulture);

    public static string Date(DateOnly date, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return date.ToString(culture.TwoLetterISOLanguageName == "fi" ? "d.M.yyyy" : "d MMM yyyy", culture);
    }

    /// <summary>Invariant representation for form values and attributes.</summary>
    public static string Invariant(decimal value) => (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
}
