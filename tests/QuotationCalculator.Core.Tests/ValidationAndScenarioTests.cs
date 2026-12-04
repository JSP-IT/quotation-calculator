namespace QuotationCalculator.Core.Tests;

public class ValidationTests
{
    private static QuoteLineInput Valid() => new(LineKind.Product, "Item", 1m, "pcs", 10m, PricingMethod.Markup, 20m, 0m, 25.5m);

    private static string[] Codes(QuoteLineInput line) =>
        QuoteValidator.ValidateLine(line).Select(e => $"{e.Field.Replace("Line.", string.Empty, StringComparison.Ordinal)}:{e.Code}").ToArray();

    [Fact]
    public void Accepts_a_valid_line() => Assert.Empty(QuoteValidator.ValidateLine(Valid()));

    [Theory]
    [InlineData(0, "Quantity:must_be_positive")]
    [InlineData(-1, "Quantity:must_be_positive")]
    [InlineData(10_000_001, "Quantity:too_large")]
    [InlineData(0.00001, "Quantity:too_many_decimals")]
    public void Rejects_invalid_quantities(double qty, string expected) =>
        Assert.Contains(expected, Codes(Valid() with { Quantity = (decimal)qty }));

    [Theory]
    [InlineData(-0.01, "UnitCost:must_not_be_negative")]
    [InlineData(1_000_000_000.01, "UnitCost:too_large")]
    [InlineData(1.23456, "UnitCost:too_many_decimals")]
    public void Rejects_invalid_costs(double cost, string expected) =>
        Assert.Contains(expected, Codes(Valid() with { UnitCost = (decimal)cost }));

    [Theory]
    [InlineData(-0.5)]
    [InlineData(100.5)]
    public void Rejects_vat_outside_0_to_100(double vat) =>
        Assert.Contains("VatRatePercent:out_of_range", Codes(Valid() with { VatRatePercent = (decimal)vat }));

    [Theory]
    [InlineData(0)]
    [InlineData(25.5)]
    [InlineData(100)]
    public void Accepts_any_configured_vat_rate_between_0_and_100(double vat) =>
        Assert.Empty(QuoteValidator.ValidateVatRate((decimal)vat));

    [Fact]
    public void Rejects_discounts_outside_0_to_100() =>
        Assert.Contains("DiscountPercent:out_of_range", Codes(Valid() with { DiscountPercent = 101m }));

    [Fact]
    public void Rejects_a_100_percent_margin_that_would_need_an_infinite_price() =>
        Assert.Contains("PricingValue:out_of_range", Codes(Valid() with { Pricing = PricingMethod.Margin, PricingValue = 100m }));

    [Fact]
    public void Rejects_markup_below_minus_100_percent() =>
        Assert.Contains("PricingValue:out_of_range", Codes(Valid() with { PricingValue = -101m }));

    [Fact]
    public void Rejects_negative_fixed_prices() =>
        Assert.Contains("PricingValue:must_not_be_negative", Codes(Valid() with { Pricing = PricingMethod.FixedPrice, PricingValue = -1m }));

    [Fact]
    public void Requires_a_description() =>
        Assert.Contains("Description:required", Codes(Valid() with { Description = "  " }));

    [Fact]
    public void Rejects_undefined_enum_values()
    {
        Assert.Contains("Kind:unknown_value", Codes(Valid() with { Kind = (LineKind)99 }));
        Assert.Contains("Pricing:unknown_value", Codes(Valid() with { Pricing = (PricingMethod)99 }));
    }

    [Fact]
    public void Rejects_a_fixed_discount_larger_than_the_subtotal()
    {
        var input = new QuoteInput([Valid()], new QuoteDiscount(DiscountType.Amount, 12.01m), RoundingOptions.Default); // subtotal 12.00
        var error = Assert.Single(QuoteValidator.Validate(input));
        Assert.Equal(("Discount.Value", "exceeds_subtotal"), (error.Field, error.Code));
        Assert.Throws<QuoteValidationException>(() => PricingEngine.Calculate(input));
        Assert.Empty(QuoteValidator.Validate(input with { Discount = new QuoteDiscount(DiscountType.Amount, 12.00m) }));
    }

    [Fact]
    public void Rejects_percentage_discounts_over_100()
    {
        var input = new QuoteInput([Valid()], new QuoteDiscount(DiscountType.Percent, 100.01m), RoundingOptions.Default);
        Assert.Equal("out_of_range", Assert.Single(QuoteValidator.Validate(input)).Code);
    }

    [Fact]
    public void Reports_the_row_index_of_errors()
    {
        var input = new QuoteInput([Valid(), Valid() with { Quantity = 0m }]);
        Assert.Equal("Lines[1].Quantity", Assert.Single(QuoteValidator.Validate(input)).Field);
    }

    [Fact]
    public void Rejects_unsupported_currency_decimals()
    {
        var input = new QuoteInput([Valid()], QuoteDiscount.None, new RoundingOptions(5));
        Assert.Contains(QuoteValidator.Validate(input), e => e.Field == "Rounding.CurrencyDecimals");
    }

    [Theory]
    [InlineData("1", 0)]
    [InlineData("1.50", 1)]
    [InlineData("0.0001", 4)]
    [InlineData("12.34500", 3)]
    public void Counts_significant_decimals(string value, int expected) =>
        Assert.Equal(expected, QuoteValidator.Decimals(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));
}

public class ScenarioTests
{
    private static readonly QuoteInput Quote = new(
    [
        new QuoteLineInput(LineKind.Material, "Boards", 10m, "pcs", 20m, PricingMethod.Markup, 25m, 0m, 25.5m),
        new QuoteLineInput(LineKind.Labor, "Installation", 8m, "h", 35m, PricingMethod.FixedPrice, 60m, 0m, 25.5m),
    ]);

    [Fact]
    public void Base_scenario_equals_the_quotation()
    {
        var results = ScenarioCalculator.Compare(Quote, "Base", []);
        var only = Assert.Single(results);
        Assert.True(only.IsBase);
        Assert.Equal(PricingEngine.Calculate(Quote).NetTotal, only.Result!.NetTotal);
    }

    [Fact]
    public void Cost_increase_keeps_markup_rows_profitable_but_squeezes_fixed_prices()
    {
        var s = ScenarioCalculator.Apply(Quote, new PricingScenario("Supplier +10 %", 10m, 0m, null));
        var r = PricingEngine.Calculate(s);
        Assert.Equal(22m, s.Lines[0].UnitCost);
        Assert.Equal(27.50m, r.Lines[0].UnitPrice); // markup follows the cost
        Assert.Equal(25m, r.Lines[0].MarkupPercent);
        Assert.Equal(60m, r.Lines[1].UnitPrice); // fixed price does not
        Assert.Equal(38.5m, s.Lines[1].UnitCost);
        Assert.True(r.Lines[1].MarginPercent < PricingEngine.Calculate(Quote).Lines[1].MarginPercent);
    }

    [Fact]
    public void Price_change_applies_to_every_row()
    {
        var r = PricingEngine.Calculate(ScenarioCalculator.Apply(Quote, new PricingScenario("Prices −5 %", 0m, -5m, null)));
        Assert.Equal(23.75m, r.Lines[0].UnitPrice); // 25.00 × 0.95
        Assert.Equal(57.00m, r.Lines[1].UnitPrice); // 60.00 × 0.95
    }

    [Fact]
    public void Scenario_discount_replaces_the_quotation_discount()
    {
        var withDiscount = Quote with { Discount = new QuoteDiscount(DiscountType.Percent, 10m) };
        var r = PricingEngine.Calculate(ScenarioCalculator.Apply(withDiscount, new PricingScenario("No discount", 0m, 0m, QuoteDiscount.None)));
        Assert.Equal(0m, r.QuoteDiscountTotal);
        var kept = PricingEngine.Calculate(ScenarioCalculator.Apply(withDiscount, new PricingScenario("Same", 0m, 0m, null)));
        Assert.Equal(73.00m, kept.QuoteDiscountTotal); // 10 % of 730.00
    }

    [Fact]
    public void Compare_returns_errors_for_invalid_scenarios_without_failing_the_others()
    {
        var results = ScenarioCalculator.Compare(Quote, "Base",
        [
            new PricingScenario("Bad", -150m, 0m, null),
            new PricingScenario("Too much discount", 0m, 0m, new QuoteDiscount(DiscountType.Amount, 100_000m)),
            new PricingScenario("Good", 5m, 0m, null),
        ]);
        Assert.Equal(4, results.Count);
        Assert.Null(results[1].Result);
        Assert.Contains(results[1].Errors, e => e.Field == "CostChangePercent");
        Assert.Null(results[2].Result);
        Assert.Contains(results[2].Errors, e => e.Code == "exceeds_subtotal");
        Assert.NotNull(results[3].Result);
    }

    [Fact]
    public void Scenarios_do_not_modify_the_original_input()
    {
        _ = ScenarioCalculator.Apply(Quote, new PricingScenario("x", 50m, 50m, null));
        Assert.Equal(20m, Quote.Lines[0].UnitCost);
        Assert.Equal(PricingMethod.Markup, Quote.Lines[0].Pricing);
    }
}
