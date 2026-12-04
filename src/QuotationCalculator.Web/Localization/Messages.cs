using System.Globalization;
using System.Text.RegularExpressions;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Localization;

/// <summary>Turns (field, code) errors into readable sentences such as "Row 2, Quantity: must be greater than zero".</summary>
public static partial class Messages
{
    public static string Describe(Localizer l, FieldError error)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(error);
        var message = l["error." + error.Code];
        var field = FieldName(l, error.Field);
        return field is null ? message : $"{field}: {message}";
    }

    public static string? FieldName(Localizer l, string field)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (string.IsNullOrEmpty(field))
        {
            return null;
        }

        var match = Indexed().Match(field);
        if (match.Success)
        {
            var index = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) + 1;
            var owner = match.Groups[1].Value == "Lines" ? l["error.row", index] : l["error.scenario", index];
            return match.Groups[3].Success ? $"{owner}, {l["field." + match.Groups[3].Value]}" : owner;
        }

        // "Discount.Value" → Discount, "Rounding.CurrencyDecimals" → CurrencyDecimals.
        var name = field.StartsWith("Discount", StringComparison.Ordinal) ? "Discount" : field[(field.LastIndexOf('.') + 1)..];
        return l["field." + name];
    }

    [GeneratedRegex(@"^(Lines|Scenarios)\[(\d+)\](?:\.(\w+))?")]
    private static partial Regex Indexed();
}
