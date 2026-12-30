using System.Text;
using System.Text.Json;
using QuotationCalculator.Core.Pricing;
using QuotationCalculator.Web.Data;

namespace QuotationCalculator.Web.Services;

public sealed record UnitCostFileSource(string App, string AppVersion, string Scenario);

public sealed record UnitCostTax(bool VatIncluded, decimal? VatRatePercent);

public sealed record UnitCostCalculation(string Method, decimal MonthlyCost, decimal UnitsPerMonth, decimal? ExpectedMonthlyRevenue, List<string> Expenses);

public sealed record UnitCostItem(string Id, string Name, UnitCostKind Kind, string Unit, decimal UnitCost, UnitCostTax Tax, UnitCostCalculation Calculation)
{
    /// <summary>The cost for a quotation row, or null when the VAT cannot be taken out because its rate is not known.</summary>
    /// <param name="removeVat">Take out the VAT of a cost that includes it. Costs without VAT are always as in the file.</param>
    public decimal? RowCost(bool removeVat)
    {
        if (!Tax.VatIncluded || !removeVat)
        {
            return UnitCost;
        }

        return Tax.VatRatePercent is { } rate
            ? Math.Round(UnitCost * 100m / (100m + rate), QuoteValidator.MaxDecimals, MidpointRounding.AwayFromZero)
            : null;
    }
}

/// <summary>
/// The unit and hourly costs that a person exports from Expense Calculator. The format and its limits are in
/// docs/unit-cost-file.md. <see cref="Read"/> accepts a file completely or not at all.
/// </summary>
public sealed record UnitCostFile(string Format, int FormatVersion, DateTimeOffset ExportedAt, UnitCostFileSource Source, string Currency, List<UnitCostItem> Costs)
{
    public const string FormatName = "expense-calculator-unit-costs";
    public const int Version = 1;
    public const int MaxBytes = 1024 * 1024;
    public const int MaxCosts = 100;
    private const string Method = "monthlyCostPerUnit";

    private static readonly JsonSerializerOptions Json = new(SuiteExportData.Json) { AllowDuplicateProperties = false, MaxDepth = 8 };

    /// <summary>Reads and checks a file. A problem is a message key with the place in the file as its argument.</summary>
    public static (UnitCostFile? File, string? Problem, string? Place) Read(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length > MaxBytes)
        {
            return (null, "costs.file.tooLarge", null);
        }

        if (bytes.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            // The format and version first, so that another file gets a reason that a person can act on.
            using (var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = Json.MaxDepth }))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != FormatName)
                {
                    return (null, "costs.file.otherFormat", null);
                }

                if (!document.RootElement.TryGetProperty("formatVersion", out var version) || version.ValueKind != JsonValueKind.Number
                    || !version.TryGetInt32(out var number) || number != Version)
                {
                    return (null, "costs.file.otherVersion", null);
                }
            }

            var file = JsonSerializer.Deserialize<UnitCostFile>(bytes.Span, Json)!;
            return file.InvalidPlace() is { } place ? (null, "costs.file.invalid", place) : (file, null, null);
        }
        catch (JsonException e)
        {
            return string.IsNullOrEmpty(e.Path) || e.Path == "$" ? (null, "costs.file.notJson", null) : (null, "costs.file.invalid", Shorten(e.Path));
        }
        catch (InvalidOperationException)
        {
            // Text that is not valid UTF-16, such as half of a surrogate pair.
            return (null, "costs.file.notJson", null);
        }
    }

    /// <summary>The first place that breaks the limits of the format, such as "costs[2].unitCost", or null.</summary>
    private string? InvalidPlace()
    {
        if (Source.App != CostSource.ExpenseCalculator)
        {
            return "source.app";
        }

        if (!CostSource.Text(Source.AppVersion, 40))
        {
            return "source.appVersion";
        }

        if (!CostSource.Text(Source.Scenario, CostSource.MaxName))
        {
            return "source.scenario";
        }

        if (Currency.Length != 3 || !Currency.All(char.IsAsciiLetterUpper))
        {
            return "currency";
        }

        if (Costs.Count is 0 or > MaxCosts)
        {
            return "costs";
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Costs.Count; i++)
        {
            var place = $"costs[{i}]";
            if (Costs[i] is not { } c)
            {
                return place;
            }

            if (!CostSource.Text(c.Id, 80) || !Suite.ContractLinks.ValidRef(c.Id) || !ids.Add(c.Id))
            {
                return place + ".id";
            }

            if (!CostSource.Text(c.Name, CostSource.MaxName))
            {
                return place + ".name";
            }

            if (!CostSource.Text(c.Unit, CostSource.MaxUnit))
            {
                return place + ".unit";
            }

            if (c.UnitCost <= 0m || c.UnitCost > QuoteValidator.MaxAmount || QuoteValidator.Decimals(c.UnitCost) > QuoteValidator.MaxDecimals)
            {
                return place + ".unitCost";
            }

            if (c.Tax.VatRatePercent is < 0m or > 100m)
            {
                return place + ".tax.vatRatePercent";
            }

            // The rest is checked as the source of a row is, so that every accepted cost can also be saved.
            var calculation = c.Calculation;
            if (calculation.Method != Method || !ToSource(c, removeVat: false, ExportedAt).IsValid())
            {
                return place + ".calculation";
            }
        }

        return null;
    }

    /// <summary>What a row remembers of the cost that it was given.</summary>
    public CostSource ToSource(UnitCostItem cost, bool removeVat, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(cost);
        return new CostSource(Source.App, cost.Id, cost.Name, Source.Scenario, cost.Kind, cost.Unit, cost.UnitCost, cost.RowCost(removeVat) ?? cost.UnitCost,
            cost.Tax.VatIncluded, cost.Tax.VatRatePercent, cost.Calculation.MonthlyCost, cost.Calculation.UnitsPerMonth,
            cost.Calculation.ExpectedMonthlyRevenue, cost.Calculation.Expenses, ExportedAt, now);
    }

    private static string Shorten(string path) => path.Length <= 100 ? path.TrimStart('$', '.') : path[..100].TrimStart('$', '.') + "…";
}
