namespace QuotationCalculator.Core.Tests;

public class PricingEngineTests
{
    private static QuoteLineInput Line(
        decimal qty,
        decimal cost,
        PricingMethod pricing = PricingMethod.Markup,
        decimal value = 0m,
        decimal discount = 0m,
        decimal vat = 25.5m,
        LineKind kind = LineKind.Product) =>
        new(kind, "Item", qty, "pcs", cost, pricing, value, discount, vat);

    private static QuoteResult Calc(QuoteDiscount? discount = null, RoundingOptions? rounding = null, params QuoteLineInput[] lines) =>
        PricingEngine.Calculate(new QuoteInput(lines, discount ?? QuoteDiscount.None, rounding ?? RoundingOptions.Default));

    // ---- Unit prices -------------------------------------------------------------------------------------------

    [Fact]
    public void Markup_adds_the_percentage_to_the_cost()
    {
        var r = Calc(lines: Line(3, 10m, PricingMethod.Markup, 25m));
        var l = r.Lines[0];
        Assert.Equal(12.50m, l.UnitPrice);
        Assert.Equal(37.50m, l.GrossAmount);
        Assert.Equal(30.00m, l.CostTotal);
        Assert.Equal(7.50m, l.Profit);
        Assert.Equal(25m, l.MarkupPercent);
        Assert.Equal(20m, l.MarginPercent);
    }

    [Fact]
    public void Margin_pricing_reaches_the_target_margin_on_the_price()
    {
        var r = Calc(lines: Line(1, 80m, PricingMethod.Margin, 20m));
        Assert.Equal(100.00m, r.Lines[0].UnitPrice);
        Assert.Equal(20m, r.MarginPercent);
        Assert.Equal(25m, r.MarkupPercent);
    }

    [Fact]
    public void Margin_pricing_rounds_the_unit_price_to_cents()
    {
        // 10 / 0.7 = 14.285714…
        Assert.Equal(14.29m, PricingEngine.UnitPrice(Line(1, 10m, PricingMethod.Margin, 30m), RoundingOptions.Default));
    }

    [Fact]
    public void Fixed_price_ignores_the_cost_for_the_price()
    {
        var r = Calc(lines: Line(2, 30m, PricingMethod.FixedPrice, 49.90m));
        Assert.Equal(99.80m, r.NetTotal);
        Assert.Equal(60.00m, r.CostTotal);
        Assert.Equal(39.80m, r.Profit);
    }

    [Theory]
    [InlineData(MidpointRounding.AwayFromZero, 0.13)]
    [InlineData(MidpointRounding.ToEven, 0.12)]
    public void Midpoints_follow_the_configured_rounding_mode(MidpointRounding mode, double expected)
    {
        var price = PricingEngine.UnitPrice(Line(1, 0.125m), new RoundingOptions(2, mode));
        Assert.Equal((decimal)expected, price);
    }

    [Fact]
    public void Unit_price_is_rounded_before_multiplying_by_quantity()
    {
        // 1.005 → 1.01 (half away from zero); 1.01 × 3 = 3.03, not round(3.015) = 3.02.
        var r = Calc(lines: Line(3, 1.005m));
        Assert.Equal(1.01m, r.Lines[0].UnitPrice);
        Assert.Equal(3.03m, r.Lines[0].GrossAmount);
    }

    [Fact]
    public void Fractional_quantities_are_supported()
    {
        // 2.5 h × 64.00 = 160.00; 0.333 m × 12.00 = 3.996 → 4.00
        var r = Calc(lines: [Line(2.5m, 40m, PricingMethod.FixedPrice, 64m, kind: LineKind.Labor), Line(0.333m, 10m, PricingMethod.FixedPrice, 12m)]);
        Assert.Equal(160.00m, r.Lines[0].NetAmount);
        Assert.Equal(4.00m, r.Lines[1].NetAmount);
        Assert.Equal(3.33m, r.Lines[1].CostTotal);
    }

    [Fact]
    public void Zero_decimal_currencies_round_to_whole_units()
    {
        var r = Calc(rounding: new RoundingOptions(0), lines: Line(1, 333m, PricingMethod.Markup, 10m, vat: 10m));
        Assert.Equal(366m, r.Lines[0].UnitPrice); // 366.3
        Assert.Equal(37m, r.VatTotal); // 36.6
        Assert.Equal(403m, r.TotalIncludingVat);
    }

    // ---- Discounts ----------------------------------------------------------------------------------------------

    [Fact]
    public void Row_discount_is_rounded_and_subtracted()
    {
        // 99.99 × 10 % = 9.999 → 10.00
        var r = Calc(lines: Line(1, 50m, PricingMethod.FixedPrice, 99.99m, discount: 10m));
        Assert.Equal(10.00m, r.Lines[0].RowDiscount);
        Assert.Equal(89.99m, r.Lines[0].NetAmount);
        Assert.Equal(10.00m, r.RowDiscountTotal);
        Assert.Equal(89.99m, r.Subtotal);
    }

    [Fact]
    public void Full_row_discount_gives_the_row_for_free()
    {
        var r = Calc(lines: Line(1, 20m, PricingMethod.FixedPrice, 30m, discount: 100m));
        Assert.Equal(0m, r.NetTotal);
        Assert.Equal(-20m, r.Profit);
        Assert.Null(r.MarginPercent);
        Assert.Equal(-100m, r.MarkupPercent);
    }

    [Fact]
    public void Percentage_quote_discount_applies_to_the_subtotal_after_row_discounts()
    {
        var r = Calc(
            new QuoteDiscount(DiscountType.Percent, 5m),
            lines: [Line(1, 0m, PricingMethod.FixedPrice, 600m), Line(1, 0m, PricingMethod.FixedPrice, 500m, discount: 20m)]);
        Assert.Equal(1000.00m, r.Subtotal);
        Assert.Equal(50.00m, r.QuoteDiscountTotal);
        Assert.Equal(950.00m, r.NetTotal);
        Assert.Equal(30.00m, r.Lines[0].QuoteDiscountShare);
        Assert.Equal(20.00m, r.Lines[1].QuoteDiscountShare);
    }

    [Fact]
    public void Fixed_quote_discount_is_allocated_exactly_with_largest_remainders()
    {
        var r = Calc(
            new QuoteDiscount(DiscountType.Amount, 10m),
            lines: [Line(1, 0m, PricingMethod.FixedPrice, 10m), Line(1, 0m, PricingMethod.FixedPrice, 10m), Line(1, 0m, PricingMethod.FixedPrice, 10m)]);
        Assert.Equal([3.34m, 3.33m, 3.33m], r.Lines.Select(l => l.QuoteDiscountShare));
        Assert.Equal(10m, r.Lines.Sum(l => l.QuoteDiscountShare));
        Assert.Equal(20.00m, r.NetTotal);
    }

    [Fact]
    public void Quote_discount_reduces_the_vat_base()
    {
        var r = Calc(new QuoteDiscount(DiscountType.Percent, 10m), lines: Line(1, 500m, PricingMethod.FixedPrice, 1000m, vat: 24m));
        Assert.Equal(900m, r.NetTotal);
        Assert.Equal(216.00m, r.VatTotal);
        Assert.Equal(1116.00m, r.TotalIncludingVat);
    }

    [Fact]
    public void Quote_discount_split_over_vat_rates_keeps_each_rate_consistent()
    {
        var r = Calc(
            new QuoteDiscount(DiscountType.Amount, 30m),
            lines: [Line(1, 0m, PricingMethod.FixedPrice, 200m, vat: 25.5m), Line(1, 0m, PricingMethod.FixedPrice, 100m, vat: 14m)]);
        var high = r.Vat.Single(v => v.RatePercent == 25.5m);
        var low = r.Vat.Single(v => v.RatePercent == 14m);
        Assert.Equal(180.00m, high.TaxableAmount);
        Assert.Equal(90.00m, low.TaxableAmount);
        Assert.Equal(45.90m, high.VatAmount);
        Assert.Equal(12.60m, low.VatAmount);
        Assert.Equal(r.NetTotal, r.Vat.Sum(v => v.TaxableAmount));
    }

    [Fact]
    public void Discount_turning_profit_negative_is_reported()
    {
        var r = Calc(new QuoteDiscount(DiscountType.Percent, 30m), lines: Line(1, 80m, PricingMethod.Markup, 25m));
        Assert.Equal(70.00m, r.NetTotal);
        Assert.Equal(-10.00m, r.Profit);
        Assert.True(r.HasNegativeMargin);
        Assert.Equal(-10m / 70m * 100m, r.MarginPercent);
    }

    // ---- VAT ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Vat_is_calculated_per_rate_and_listed_highest_first()
    {
        var r = Calc(lines: [Line(1, 0m, PricingMethod.FixedPrice, 200m, vat: 14m), Line(1, 0m, PricingMethod.FixedPrice, 100m, vat: 25.5m), Line(1, 0m, PricingMethod.FixedPrice, 50m, vat: 0m)]);
        Assert.Equal([25.5m, 14m, 0m], r.Vat.Select(v => v.RatePercent));
        Assert.Equal(25.50m, r.Vat[0].VatAmount);
        Assert.Equal(28.00m, r.Vat[1].VatAmount);
        Assert.Equal(0m, r.Vat[2].VatAmount);
        Assert.Equal(53.50m, r.VatTotal);
        Assert.Equal(403.50m, r.TotalIncludingVat);
    }

    [Fact]
    public void Vat_is_rounded_once_per_rate_not_per_row()
    {
        // Per row: 0.10 × 25.5 % = 0.0255 → 0.03, three rows = 0.09. Per rate: 0.30 × 25.5 % = 0.0765 → 0.08.
        var r = Calc(lines: [Line(1, 0m, PricingMethod.FixedPrice, 0.10m), Line(1, 0m, PricingMethod.FixedPrice, 0.10m), Line(1, 0m, PricingMethod.FixedPrice, 0.10m)]);
        Assert.Single(r.Vat);
        Assert.Equal(0.08m, r.VatTotal);
    }

    [Fact]
    public void Vat_rates_with_decimals_are_exact()
    {
        var r = Calc(lines: Line(1, 0m, PricingMethod.FixedPrice, 123.45m, vat: 25.5m));
        Assert.Equal(31.48m, r.VatTotal); // 31.47975
        Assert.Equal(154.93m, r.TotalIncludingVat);
    }

    // ---- Profitability -----------------------------------------------------------------------------------------

    [Fact]
    public void Selling_below_cost_gives_a_negative_margin()
    {
        var r = Calc(lines: Line(10, 15m, PricingMethod.FixedPrice, 12m));
        Assert.Equal(-30m, r.Profit);
        Assert.Equal(-25m, r.MarginPercent);
        Assert.Equal(-20m, r.MarkupPercent);
        Assert.True(r.HasNegativeMargin);
    }

    [Fact]
    public void Negative_markup_is_allowed_down_to_minus_100_percent()
    {
        var r = Calc(lines: Line(1, 100m, PricingMethod.Markup, -10m));
        Assert.Equal(90m, r.NetTotal);
        Assert.Equal(-10m, r.MarkupPercent);
    }

    [Fact]
    public void Zero_cost_has_no_markup_but_full_margin()
    {
        var r = Calc(lines: Line(1, 0m, PricingMethod.FixedPrice, 150m, kind: LineKind.Service));
        Assert.Null(r.MarkupPercent);
        Assert.Equal(100m, r.MarginPercent);
    }

    [Fact]
    public void Empty_quote_is_all_zeros()
    {
        var r = Calc();
        Assert.Equal(0m, r.TotalIncludingVat);
        Assert.Empty(r.Vat);
        Assert.Null(r.MarginPercent);
        Assert.Null(r.MarkupPercent);
        Assert.False(r.HasNegativeMargin);
    }

    [Fact]
    public void Totals_are_the_sum_of_rows_for_a_mixed_quote()
    {
        var r = Calc(
            new QuoteDiscount(DiscountType.Amount, 25m),
            lines:
            [
                Line(4, 120m, PricingMethod.Markup, 35m, kind: LineKind.Product),
                Line(12.5m, 8.40m, PricingMethod.Margin, 40m, discount: 5m, kind: LineKind.Material),
                Line(6, 38m, PricingMethod.FixedPrice, 62m, vat: 25.5m, kind: LineKind.Labor),
                Line(1, 0m, PricingMethod.FixedPrice, 89m, vat: 14m, kind: LineKind.Service),
            ]);
        Assert.Equal(r.Lines.Sum(l => l.CostTotal), r.CostTotal);
        Assert.Equal(r.Lines.Sum(l => l.TaxableAmount), r.NetTotal);
        Assert.Equal(r.Lines.Sum(l => l.Profit), r.Profit);
        Assert.Equal(r.Subtotal - r.QuoteDiscountTotal, r.NetTotal);
        Assert.Equal(r.GrossTotal - r.RowDiscountTotal, r.Subtotal);
        Assert.Equal(r.NetTotal + r.VatTotal, r.TotalIncludingVat);
        // 4 × 162.00 = 648.00; 12.5 × 14.00 = 175.00 − 8.75 = 166.25; 6 × 62 = 372.00; 89.00
        Assert.Equal(1275.25m, r.Subtotal);
        Assert.Equal(1250.25m, r.NetTotal);
    }

    [Fact]
    public void Very_large_values_do_not_overflow()
    {
        var r = Calc(lines: Line(QuoteValidator.MaxQuantity, QuoteValidator.MaxAmount, PricingMethod.Markup, 100m, vat: 25.5m));
        Assert.Equal(20_000_000_000_000_000m, r.NetTotal);
        Assert.Equal(5_100_000_000_000_000m, r.VatTotal);
    }

    // ---- Allocation --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(10.00, new[] { 10.0, 10.0, 10.0 })]
    [InlineData(0.01, new[] { 5.0, 5.0 })]
    [InlineData(99.99, new[] { 0.01, 1000.0, 333.33, 0.0 })]
    [InlineData(7.77, new[] { 30.0 })]
    public void Allocation_always_adds_up_to_the_total_and_never_exceeds_a_row(double total, double[] weights)
    {
        var w = weights.Select(x => (decimal)x).ToArray();
        var shares = PricingEngine.Allocate((decimal)total, w, RoundingOptions.Default);
        Assert.Equal((decimal)total, shares.Sum());
        for (var i = 0; i < w.Length; i++)
        {
            Assert.InRange(shares[i], 0m, Math.Max(w[i], 0.01m));
        }
    }

    [Fact]
    public void Allocation_gives_zero_weight_rows_nothing()
    {
        Assert.Equal([0m, 5m], PricingEngine.Allocate(5m, [0m, 20m], RoundingOptions.Default));
    }
}
