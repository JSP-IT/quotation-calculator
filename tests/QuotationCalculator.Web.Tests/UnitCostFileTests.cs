using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace QuotationCalculator.Web.Tests;

/// <summary>Reading the unit cost file of Expense Calculator (docs/unit-cost-file.md).</summary>
public sealed class UnitCostFileTests
{
    /// <summary>The example file, which Expense Calculator has in its tests too.</summary>
    internal static byte[] Example()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuotationCalculator.slnx")))
        {
            dir = dir.Parent;
        }

        return File.ReadAllBytes(Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Repository root not found"), "docs", "unit-costs-v1.json"));
    }

    /// <summary>The example with changes, for example to its amounts.</summary>
    internal static byte[] Changed(Action<JsonNode> change)
    {
        var node = JsonNode.Parse(Example())!;
        change(node);
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    internal static UnitCostFile Read(byte[] bytes)
    {
        var (file, problem, place) = UnitCostFile.Read(bytes);
        Assert.True(file is not null, $"{problem} {place}");
        return file;
    }

    [Fact]
    public void The_example_is_the_one_that_expense_calculator_writes()
    {
        // Expense Calculator tests that it writes exactly these bytes. A change here is a change of the format.
        Assert.Equal("14a8607e14df7a43ef76e5b1943f4b3b2e52bfad202c14c97e2f00f4f68f6cfe", Convert.ToHexStringLower(SHA256.HashData(Example())));

        var file = Read(Example());
        Assert.Equal(("EUR", "Workshop: current", 3), (file.Currency, file.Source.Scenario, file.Costs.Count));
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 9, 15, 0, TimeSpan.Zero), file.ExportedAt);
        var hour = file.Costs[0];
        Assert.Equal(("Installation hour", UnitCostKind.Hour, "h", 33.3571m), (hour.Name, hour.Kind, hour.Unit, hour.UnitCost));
        Assert.Equal((4670m, 140m, (decimal?)null, 4), (hour.Calculation.MonthlyCost, hour.Calculation.UnitsPerMonth, hour.Calculation.ExpectedMonthlyRevenue, hour.Calculation.Expenses.Count));
        Assert.Equal((false, 25.5m), (file.Costs[1].Tax.VatIncluded, file.Costs[1].Tax.VatRatePercent));
        Assert.Equal((UnitCostKind.Unit, 24000m), (file.Costs[2].Kind, file.Costs[2].Calculation.ExpectedMonthlyRevenue));
        Assert.Equal("Packing a 40\" parcel – small", file.Costs[2].Name);
    }

    [Fact]
    public void A_byte_order_mark_and_unknown_fields_are_accepted_as_documented()
    {
        Assert.NotNull(UnitCostFile.Read((byte[])[.. Encoding.UTF8.Preamble, .. Example()]).File);
        Assert.NotNull(UnitCostFile.Read(Changed(n => n["later"] = "x")).File);
    }

    [Theory]
    [InlineData("", "costs.file.notJson")]
    [InlineData("name;amount", "costs.file.notJson")]
    [InlineData("[]", "costs.file.otherFormat")]
    [InlineData("{}", "costs.file.otherFormat")]
    [InlineData("""{"format":"expense-calculator-backup","formatVersion":1}""", "costs.file.otherFormat")]
    [InlineData("""{"format":"expense-calculator-unit-costs","formatVersion":2}""", "costs.file.otherVersion")]
    [InlineData("""{"format":"expense-calculator-unit-costs","formatVersion":"1"}""", "costs.file.otherVersion")]
    public void Another_file_gets_a_reason(string text, string problem)
    {
        Assert.Equal((null, problem), (UnitCostFile.Read(Encoding.UTF8.GetBytes(text)).File, UnitCostFile.Read(Encoding.UTF8.GetBytes(text)).Problem));
    }

    [Fact]
    public void A_cut_and_a_too_large_file_are_refused()
    {
        Assert.Equal("costs.file.notJson", UnitCostFile.Read(Example().AsMemory(0, 500)).Problem);
        Assert.Equal("costs.file.tooLarge", UnitCostFile.Read(new byte[UnitCostFile.MaxBytes + 1]).Problem);
        Assert.Equal("costs.file.notJson", UnitCostFile.Read(Encoding.UTF8.GetBytes(new string('[', 5000))).Problem);
    }

    [Theory]
    [InlineData("source/app", "\"someone-else\"", "source.app")]
    [InlineData("source/scenario", "\" \"", "source.scenario")]
    [InlineData("currency", "\"eur\"", "currency")]
    [InlineData("costs", "[]", "costs")]
    [InlineData("costs", "[null]", "costs")]
    [InlineData("costs/0/id", "\"a b\"", "costs[0].id")]
    [InlineData("costs/0/id", "\"c2a4a1de-7f0b-4b0e-8f43-5b7c1f6f2e22\"", "costs[1].id")]
    [InlineData("costs/0/name", "\"two\\nlines\"", "costs[0].name")]
    [InlineData("costs/1/unit", "\"a unit that is far too long\"", "costs[1].unit")]
    [InlineData("costs/0/unitCost", "\"0\"", "costs[0].unitCost")]
    [InlineData("costs/0/unitCost", "\"-5.00\"", "costs[0].unitCost")]
    [InlineData("costs/0/unitCost", "\"1.23456\"", "costs[0].unitCost")]
    [InlineData("costs/0/unitCost", "\"1000000001\"", "costs[0].unitCost")]
    [InlineData("costs/0/unitCost", "33.3571", "costs[0].unitCost")]
    [InlineData("costs/0/unitCost", "\"33,3571\"", "costs[0].unitCost")]
    [InlineData("costs/0/kind", "\"day\"", "costs[0].kind")]
    [InlineData("costs/1/tax/vatRatePercent", "\"101\"", "costs[1].tax.vatRatePercent")]
    [InlineData("costs/0/calculation/method", "\"other\"", "costs[0].calculation")]
    [InlineData("costs/0/calculation/unitsPerMonth", "\"0\"", "costs[0].calculation")]
    [InlineData("costs/0/calculation/expenses", "[]", "costs[0].calculation")]
    public void A_mistake_refuses_the_whole_file_and_names_the_place(string path, string json, string place)
    {
        var (file, problem, actual) = UnitCostFile.Read(Changed(n =>
        {
            var parts = path.Split('/');
            foreach (var part in parts[..^1])
            {
                n = n is JsonArray ? n[int.Parse(part, CultureInfo.InvariantCulture)]! : n[part]!;
            }

            n[parts[^1]] = JsonNode.Parse(json);
        }));
        Assert.Null(file);
        Assert.Equal("costs.file.invalid", problem);
        Assert.StartsWith(place, actual, StringComparison.Ordinal);
    }

    [Fact]
    public void At_most_one_hundred_costs()
    {
        byte[] With(int count) => Changed(n =>
        {
            var costs = n["costs"]!.AsArray();
            var first = costs[0]!;
            costs.Clear();
            for (var i = 0; i < count; i++)
            {
                var copy = first.DeepClone();
                copy["id"] = "cost-" + i.ToString(CultureInfo.InvariantCulture);
                costs.Add(copy);
            }
        });

        Assert.NotNull(UnitCostFile.Read(With(100)).File);
        Assert.Equal(("costs.file.invalid", "costs"), (UnitCostFile.Read(With(101)).Problem, UnitCostFile.Read(With(101)).Place));
    }

    [Fact]
    public void Vat_is_taken_out_only_when_asked_and_when_the_rate_is_known()
    {
        var cost = Read(Example()).Costs[1];
        Assert.Equal(10.7072m, cost.RowCost(removeVat: true)); // It is without VAT already.
        var included = cost with { UnitCost = 125.5m, Tax = new UnitCostTax(true, 25.5m) };
        Assert.Equal((100m, 125.5m), (included.RowCost(removeVat: true), included.RowCost(removeVat: false)));
        var unknown = cost with { Tax = new UnitCostTax(true, null) };
        Assert.Null(unknown.RowCost(removeVat: true));
        Assert.Equal(10.7072m, unknown.RowCost(removeVat: false));
    }
}
