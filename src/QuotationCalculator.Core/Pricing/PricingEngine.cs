namespace QuotationCalculator.Core.Pricing;

/// <summary>
/// Calculates selling prices, discounts, VAT and profitability of a quotation with <see cref="decimal"/> arithmetic.
/// The rules are documented in docs/calculations.md and are, in order:
/// <list type="number">
/// <item>Unit price from the pricing method, rounded to the currency's minor unit.</item>
/// <item>Row gross amount = unit price × quantity, rounded. Row cost = unit cost × quantity, rounded.</item>
/// <item>Row discount = gross × discount %, rounded. Row net = gross − row discount.</item>
/// <item>Quotation discount: a percentage of the subtotal (sum of row nets), or a fixed amount, rounded, and
/// allocated to rows in proportion to their net amounts with the largest-remainder method so the shares add up
/// exactly.</item>
/// <item>VAT is calculated once per VAT rate on the sum of the taxable amounts of that rate, and rounded.</item>
/// <item>Profit = net total − cost total. Margin % = profit / net total. Markup % = profit / cost total.</item>
/// </list>
/// </summary>
public static class PricingEngine
{
    /// <summary>Calculates a quotation. Throws <see cref="QuoteValidationException"/> when the input is invalid.</summary>
    public static QuoteResult Calculate(QuoteInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = QuoteValidator.Validate(input);
        if (errors.Count > 0)
        {
            throw new QuoteValidationException(errors);
        }

        var r = input.Rounding;
        var count = input.Lines.Count;
        var unitPrices = new decimal[count];
        var costs = new decimal[count];
        var gross = new decimal[count];
        var rowDiscounts = new decimal[count];
        var nets = new decimal[count];

        for (var i = 0; i < count; i++)
        {
            var line = input.Lines[i];
            unitPrices[i] = UnitPrice(line, r);
            costs[i] = r.Round(line.UnitCost * line.Quantity);
            gross[i] = r.Round(unitPrices[i] * line.Quantity);
            rowDiscounts[i] = r.Round(gross[i] * line.DiscountPercent / 100m);
            nets[i] = gross[i] - rowDiscounts[i];
        }

        var subtotal = nets.Sum();
        var quoteDiscount = QuoteDiscountAmount(input.Discount, subtotal, r);
        var shares = Allocate(quoteDiscount, nets, r);

        var lines = new LineResult[count];
        for (var i = 0; i < count; i++)
        {
            var taxable = nets[i] - shares[i];
            var profit = taxable - costs[i];
            lines[i] = new LineResult(
                Index: i,
                UnitPrice: unitPrices[i],
                CostTotal: costs[i],
                GrossAmount: gross[i],
                RowDiscount: rowDiscounts[i],
                NetAmount: nets[i],
                QuoteDiscountShare: shares[i],
                TaxableAmount: taxable,
                VatRatePercent: input.Lines[i].VatRatePercent,
                Profit: profit,
                MarginPercent: Percent(profit, taxable),
                MarkupPercent: Percent(profit, costs[i]));
        }

        var vat = lines
            .GroupBy(l => l.VatRatePercent)
            .OrderByDescending(g => g.Key)
            .Select(g =>
            {
                var taxable = g.Sum(l => l.TaxableAmount);
                var amount = r.Round(taxable * g.Key / 100m);
                return new VatLine(g.Key, taxable, amount, taxable + amount);
            })
            .ToList();

        var costTotal = costs.Sum();
        var netTotal = subtotal - quoteDiscount;
        var vatTotal = vat.Sum(v => v.VatAmount);
        var totalProfit = netTotal - costTotal;

        return new QuoteResult(
            Lines: lines,
            CostTotal: costTotal,
            GrossTotal: gross.Sum(),
            RowDiscountTotal: rowDiscounts.Sum(),
            Subtotal: subtotal,
            QuoteDiscountTotal: quoteDiscount,
            NetTotal: netTotal,
            Vat: vat,
            VatTotal: vatTotal,
            TotalIncludingVat: netTotal + vatTotal,
            Profit: totalProfit,
            MarginPercent: Percent(totalProfit, netTotal),
            MarkupPercent: Percent(totalProfit, costTotal));
    }

    /// <summary>Selling price per unit, excluding VAT and discounts, rounded to the currency's minor unit.</summary>
    public static decimal UnitPrice(QuoteLineInput line, RoundingOptions rounding)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(rounding);
        var price = line.Pricing switch
        {
            PricingMethod.Markup => line.UnitCost * (1m + (line.PricingValue / 100m)),
            PricingMethod.Margin => line.UnitCost / (1m - (line.PricingValue / 100m)),
            PricingMethod.FixedPrice => line.PricingValue,
            _ => throw new ArgumentOutOfRangeException(nameof(line), line.Pricing, "Unknown pricing method"),
        };
        return rounding.Round(price);
    }

    private static decimal QuoteDiscountAmount(QuoteDiscount discount, decimal subtotal, RoundingOptions r) =>
        discount.Type switch
        {
            DiscountType.None => 0m,
            DiscountType.Percent => r.Round(subtotal * discount.Value / 100m),
            DiscountType.Amount => r.Round(discount.Value),
            _ => throw new ArgumentOutOfRangeException(nameof(discount), discount.Type, "Unknown discount type"),
        };

    /// <summary>
    /// Splits <paramref name="total"/> over rows in proportion to <paramref name="weights"/>, in minor units, so that
    /// the shares add up exactly to the total (largest-remainder method; ties go to the earlier row).
    /// </summary>
    public static decimal[] Allocate(decimal total, IReadOnlyList<decimal> weights, RoundingOptions rounding)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(rounding);
        var shares = new decimal[weights.Count];
        var weightSum = weights.Sum();
        if (total == 0m || weightSum == 0m)
        {
            return shares;
        }

        var unit = rounding.MinorUnit;
        var totalUnits = decimal.Round(total / unit);
        var remainders = new (int Index, decimal Remainder)[weights.Count];
        decimal allocatedUnits = 0;
        for (var i = 0; i < weights.Count; i++)
        {
            var exact = totalUnits * weights[i] / weightSum;
            var whole = decimal.Floor(exact);
            shares[i] = whole * unit;
            allocatedUnits += whole;
            remainders[i] = (i, exact - whole);
        }

        var left = (int)(totalUnits - allocatedUnits);
        foreach (var (index, _) in remainders.OrderByDescending(x => x.Remainder).ThenBy(x => x.Index).Take(left))
        {
            shares[index] += unit;
        }

        return shares;
    }

    /// <summary>part / whole × 100, or null when whole is zero.</summary>
    public static decimal? Percent(decimal part, decimal whole) => whole == 0m ? null : part / whole * 100m;
}
