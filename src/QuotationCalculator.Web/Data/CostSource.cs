using System.Text.Json;
using System.Text.Json.Serialization;
using QuotationCalculator.Core.Pricing;

namespace QuotationCalculator.Web.Data;

/// <summary>What a unit cost is counted for: a working hour, or another unit such as a piece or a delivery.</summary>
public enum UnitCostKind
{
    Hour = 0,
    Unit = 1,
}

/// <summary>
/// Where the cost of a quotation row was imported from and how it was calculated there: the cost of a unit cost file
/// (docs/unit-cost-file.md) as it was. It is about the cost only, never the selling price.
/// </summary>
/// <param name="Id">The stable identifier of the cost in the application it came from.</param>
/// <param name="UnitCost">The cost as in the file.</param>
/// <param name="ImportedCost">The cost that the row got: without VAT when the VAT was taken out.</param>
/// <param name="Expenses">The names of the expenses that the cost was counted from.</param>
public sealed record CostSource(
    string App,
    string Id,
    string Name,
    string Scenario,
    UnitCostKind Kind,
    string Unit,
    decimal UnitCost,
    decimal ImportedCost,
    bool VatIncluded,
    decimal? VatRatePercent,
    decimal MonthlyCost,
    decimal UnitsPerMonth,
    decimal? ExpectedMonthlyRevenue,
    List<string> Expenses,
    DateTimeOffset ExportedAt,
    DateTimeOffset ImportedAt)
{
    /// <summary>The only application that makes the file.</summary>
    public const string ExpenseCalculator = "expense-calculator";

    public const int MaxExpenses = 100;
    public const int MaxName = 120;
    public const int MaxUnit = 20;

    /// <summary>Whether the VAT of the file's cost was taken out when it was imported.</summary>
    [JsonIgnore]
    public bool VatRemoved => ImportedCost != UnitCost;

    /// <summary>Whether every value is within the limits of the format. Checked when a quotation is saved.</summary>
    public bool IsValid() =>
        App == ExpenseCalculator && Text(Id, 80) && Suite.ContractLinks.ValidRef(Id) && Text(Name, MaxName) && Text(Scenario, MaxName) && Text(Unit, MaxUnit)
        && Enum.IsDefined(Kind)
        && UnitCost > 0m && UnitCost <= QuoteValidator.MaxAmount && QuoteValidator.Decimals(UnitCost) <= QuoteValidator.MaxDecimals
        && ImportedCost >= 0m && ImportedCost <= UnitCost && QuoteValidator.Decimals(ImportedCost) <= QuoteValidator.MaxDecimals
        && VatRatePercent is null or >= 0m and <= 100m
        && MonthlyCost >= 0m && UnitsPerMonth > 0m && UnitsPerMonth <= QuoteValidator.MaxQuantity
        && ExpectedMonthlyRevenue is null or >= 0m
        && Expenses.Count is >= 1 and <= MaxExpenses && Expenses.All(e => Text(e, MaxName));

    /// <summary>A text of the format: not blank, short enough and without control characters.</summary>
    public static bool Text(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !value.Any(char.IsControl);

    /// <summary>How the source is kept in the database: one JSON text per row, amounts as decimal strings.</summary>
    public static string ToJson(CostSource source) => JsonSerializer.Serialize(source, SuiteExportData.Json);

    public static CostSource FromJson(string json) => JsonSerializer.Deserialize<CostSource>(json, SuiteExportData.Json)!;
}
