namespace QuotationCalculator.Core.Pricing;

/// <summary>
/// An alternative pricing scenario: what if purchase costs change, prices are adjusted or a different discount is
/// given? Applied to a copy of the quotation, never to the quotation itself.
/// </summary>
/// <param name="CostChangePercent">Change of every unit cost, e.g. 5 for a 5 % supplier price increase.</param>
/// <param name="PriceChangePercent">
/// Change of every selling price: markups and margins move with the cost as usual, and this adjustment is applied on
/// top of the resulting unit price (fixed prices included).
/// </param>
/// <param name="Discount">Quotation discount to use instead of the quotation's own, or null to keep it.</param>
public sealed record PricingScenario(string Name, decimal CostChangePercent, decimal PriceChangePercent, QuoteDiscount? Discount);

public sealed record ScenarioResult(string Name, bool IsBase, QuoteResult? Result, IReadOnlyList<ValidationError> Errors);

public static class ScenarioCalculator
{
    public const decimal MinChangePercent = -99m;
    public const decimal MaxChangePercent = 1000m;

    /// <summary>Applies a scenario to the quotation input. Unit prices of non-fixed rows are recalculated from the changed cost.</summary>
    public static QuoteInput Apply(QuoteInput input, PricingScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(scenario);
        var costFactor = 1m + (scenario.CostChangePercent / 100m);
        var priceFactor = 1m + (scenario.PriceChangePercent / 100m);
        var r = input.Rounding;

        var lines = input.Lines.Select(line =>
        {
            var cost = Round4(line.UnitCost * costFactor);
            if (scenario.PriceChangePercent == 0m)
            {
                return line with { UnitCost = cost };
            }

            // Express the adjusted price as a fixed price so that the adjustment applies to every pricing method.
            var basePrice = PricingEngine.UnitPrice(line with { UnitCost = cost }, r);
            return line with { UnitCost = cost, Pricing = PricingMethod.FixedPrice, PricingValue = r.Round(basePrice * priceFactor) };
        }).ToList();

        return input with { Lines = lines, Discount = scenario.Discount ?? input.Discount };
    }

    /// <summary>Calculates the base quotation and each scenario. Invalid scenarios are returned with their errors.</summary>
    public static IReadOnlyList<ScenarioResult> Compare(QuoteInput input, string baseName, IEnumerable<PricingScenario> scenarios)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        var results = new List<ScenarioResult> { Run(baseName, true, input) };
        foreach (var s in scenarios)
        {
            var errors = ValidateScenario(s);
            results.Add(errors.Count > 0 ? new ScenarioResult(s.Name, false, null, errors) : Run(s.Name, false, Apply(input, s)));
        }

        return results;
    }

    public static IReadOnlyList<ValidationError> ValidateScenario(PricingScenario s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var errors = new List<ValidationError>();
        if (string.IsNullOrWhiteSpace(s.Name))
        {
            errors.Add(new("Name", QuoteValidator.Codes.Required));
        }

        foreach (var (field, value) in new[] { ("CostChangePercent", s.CostChangePercent), ("PriceChangePercent", s.PriceChangePercent) })
        {
            if (value < MinChangePercent || value > MaxChangePercent)
            {
                errors.Add(new(field, QuoteValidator.Codes.OutOfRange));
            }
            else if (QuoteValidator.Decimals(value) > QuoteValidator.MaxDecimals)
            {
                errors.Add(new(field, QuoteValidator.Codes.TooManyDecimals));
            }
        }

        return errors;
    }

    private static ScenarioResult Run(string name, bool isBase, QuoteInput input)
    {
        var errors = QuoteValidator.Validate(input);
        return errors.Count > 0
            ? new ScenarioResult(name, isBase, null, errors)
            : new ScenarioResult(name, isBase, PricingEngine.Calculate(input), []);
    }

    private static decimal Round4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}
