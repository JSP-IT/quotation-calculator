namespace QuotationCalculator.Core.Tests;

/// <summary>The worked examples in docs/calculations.md and the README, so that the documentation stays correct.</summary>
public class DocumentedExampleTests
{
    private static QuoteLineInput Line(decimal qty, decimal cost, PricingMethod pricing, decimal value, decimal discount = 0m, decimal vat = 25.5m) =>
        new(LineKind.Product, "Item", qty, "pcs", cost, pricing, value, discount, vat);

    private static QuoteResult Calc(QuoteDiscount discount, params QuoteLineInput[] lines) =>
        PricingEngine.Calculate(new QuoteInput(lines, discount, RoundingOptions.Default));

    [Fact]
    public void Meeting_room_renovation()
    {
        var r = Calc(
            new QuoteDiscount(DiscountType.Percent, 5m),
            Line(24m, 38.90m, PricingMethod.Markup, 35m),
            Line(1m, 1180m, PricingMethod.Margin, 22m),
            Line(10m, 142.50m, PricingMethod.Markup, 30m, discount: 10m),
            Line(14m, 34m, PricingMethod.FixedPrice, 62m),
            Line(1m, 180m, PricingMethod.FixedPrice, 240m));

        Assert.Equal([52.52m, 1512.82m, 185.25m, 62.00m, 240.00m], r.Lines.Select(l => l.UnitPrice));
        Assert.Equal([1260.48m, 1512.82m, 1667.25m, 868.00m, 240.00m], r.Lines.Select(l => l.NetAmount));
        Assert.Equal(185.25m, r.Lines[2].RowDiscount);
        Assert.Equal(5548.55m, r.Subtotal);
        Assert.Equal(277.43m, r.QuoteDiscountTotal);
        Assert.Equal(5271.12m, r.NetTotal);
        var vat = Assert.Single(r.Vat);
        Assert.Equal(1344.14m, vat.VatAmount);
        Assert.Equal(6615.26m, r.TotalIncludingVat);
        Assert.Equal(4194.60m, r.CostTotal);
        Assert.Equal(1076.52m, r.Profit);
        Assert.Equal(20.4m, Math.Round(r.MarginPercent!.Value, 1));
        Assert.Equal(25.7m, Math.Round(r.MarkupPercent!.Value, 1));
    }

    [Fact]
    public void Discount_allocation()
    {
        var shares = PricingEngine.Allocate(10.00m, [10.00m, 10.00m, 10.00m], RoundingOptions.Default);
        Assert.Equal([3.34m, 3.33m, 3.33m], shares);
    }

    [Fact]
    public void Mixed_vat_rates()
    {
        var r = Calc(
            new QuoteDiscount(DiscountType.Percent, 10m),
            Line(1m, 100m, PricingMethod.FixedPrice, 100m, vat: 25.5m),
            Line(1m, 50m, PricingMethod.FixedPrice, 50m, vat: 14m));

        Assert.Equal([10.00m, 5.00m], r.Lines.Select(l => l.QuoteDiscountShare));
        Assert.Equal([(25.5m, 90.00m, 22.95m), (14m, 45.00m, 6.30m)], r.Vat.Select(v => (v.RatePercent, v.TaxableAmount, v.VatAmount)));
        Assert.Equal(29.25m, r.VatTotal);
        Assert.Equal(164.25m, r.TotalIncludingVat);
    }

    [Fact]
    public void Negative_margin()
    {
        var r = Calc(QuoteDiscount.None, Line(1m, 100m, PricingMethod.FixedPrice, 90m));
        Assert.Equal(-10.00m, r.Profit);
        Assert.Equal(-11.1m, Math.Round(r.MarginPercent!.Value, 1));
        Assert.True(r.HasNegativeMargin);
    }

    [Fact]
    public void A_25_percent_markup_is_a_20_percent_margin()
    {
        var markup = Calc(QuoteDiscount.None, Line(1m, 80m, PricingMethod.Markup, 25m));
        var margin = Calc(QuoteDiscount.None, Line(1m, 80m, PricingMethod.Margin, 20m));
        Assert.Equal(100.00m, markup.Lines[0].UnitPrice);
        Assert.Equal(markup.Lines[0].UnitPrice, margin.Lines[0].UnitPrice);
        Assert.Equal(20m, markup.MarginPercent);
    }
}
