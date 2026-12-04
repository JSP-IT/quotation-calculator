namespace QuotationCalculator.Core.Pricing;

/// <summary>A validation problem. <see cref="Field"/> is e.g. "Lines[2].Quantity" or "Discount.Value".</summary>
public sealed record ValidationError(string Field, string Code);

public sealed class QuoteValidationException(IReadOnlyList<ValidationError> errors)
    : Exception($"Invalid quotation: {string.Join(", ", errors.Select(e => $"{e.Field} {e.Code}"))}")
{
    public IReadOnlyList<ValidationError> Errors { get; } = errors;
}

/// <summary>Validation rules for monetary values, quantities, percentages and tax rates.</summary>
public static class QuoteValidator
{
    /// <summary>Largest accepted monetary value (unit cost, unit price, fixed discount).</summary>
    public const decimal MaxAmount = 1_000_000_000m;

    /// <summary>Largest accepted quantity.</summary>
    public const decimal MaxQuantity = 10_000_000m;

    /// <summary>Largest accepted markup %.</summary>
    public const decimal MaxMarkupPercent = 100_000m;

    /// <summary>Most decimals accepted in amounts and quantities.</summary>
    public const int MaxDecimals = 4;

    public const int MaxLines = 500;

    public static class Codes
    {
        public const string Required = "required";
        public const string MustBePositive = "must_be_positive";
        public const string MustNotBeNegative = "must_not_be_negative";
        public const string TooLarge = "too_large";
        public const string TooManyDecimals = "too_many_decimals";
        public const string OutOfRange = "out_of_range";
        public const string ExceedsSubtotal = "exceeds_subtotal";
        public const string TooManyLines = "too_many_lines";
        public const string Unknown = "unknown_value";
    }

    public static IReadOnlyList<ValidationError> Validate(QuoteInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new List<ValidationError>();

        if (input.Rounding.CurrencyDecimals is < 0 or > 4)
        {
            errors.Add(new("Rounding.CurrencyDecimals", Codes.OutOfRange));
        }

        if (input.Lines.Count > MaxLines)
        {
            errors.Add(new("Lines", Codes.TooManyLines));
        }

        for (var i = 0; i < input.Lines.Count; i++)
        {
            errors.AddRange(ValidateLine(input.Lines[i], $"Lines[{i}]"));
        }

        var d = input.Discount;
        if (!Enum.IsDefined(d.Type))
        {
            errors.Add(new("Discount.Type", Codes.Unknown));
        }
        else if (d.Type == DiscountType.Percent)
        {
            CheckPercent(errors, "Discount.Value", d.Value, 0m, 100m);
        }
        else if (d.Type == DiscountType.Amount)
        {
            CheckAmount(errors, "Discount.Value", d.Value);
            if (errors.Count == 0 && input.Rounding.CurrencyDecimals is >= 0 and <= 4)
            {
                // A fixed discount may not exceed what the rows add up to.
                var subtotal = SubtotalForValidation(input);
                if (d.Value > subtotal)
                {
                    errors.Add(new("Discount.Value", Codes.ExceedsSubtotal));
                }
            }
        }

        return errors;
    }

    public static IReadOnlyList<ValidationError> ValidateLine(QuoteLineInput line, string prefix = "Line")
    {
        ArgumentNullException.ThrowIfNull(line);
        var errors = new List<ValidationError>();
        if (!Enum.IsDefined(line.Kind))
        {
            errors.Add(new($"{prefix}.Kind", Codes.Unknown));
        }

        if (string.IsNullOrWhiteSpace(line.Description))
        {
            errors.Add(new($"{prefix}.Description", Codes.Required));
        }

        if (line.Quantity <= 0m)
        {
            errors.Add(new($"{prefix}.Quantity", Codes.MustBePositive));
        }
        else if (line.Quantity > MaxQuantity)
        {
            errors.Add(new($"{prefix}.Quantity", Codes.TooLarge));
        }
        else if (Decimals(line.Quantity) > MaxDecimals)
        {
            errors.Add(new($"{prefix}.Quantity", Codes.TooManyDecimals));
        }

        CheckAmount(errors, $"{prefix}.UnitCost", line.UnitCost);

        switch (line.Pricing)
        {
            case PricingMethod.Markup:
                // A negative markup down to −100 % (free of charge) is allowed: it shows up as a negative margin.
                CheckPercent(errors, $"{prefix}.PricingValue", line.PricingValue, -100m, MaxMarkupPercent);
                break;
            case PricingMethod.Margin:
                // 100 % margin would need an infinite price.
                CheckPercent(errors, $"{prefix}.PricingValue", line.PricingValue, -1000m, 99.99m);
                break;
            case PricingMethod.FixedPrice:
                CheckAmount(errors, $"{prefix}.PricingValue", line.PricingValue);
                break;
            default:
                errors.Add(new($"{prefix}.Pricing", Codes.Unknown));
                break;
        }

        CheckPercent(errors, $"{prefix}.DiscountPercent", line.DiscountPercent, 0m, 100m);
        CheckVatRate(errors, $"{prefix}.VatRatePercent", line.VatRatePercent);
        return errors;
    }

    /// <summary>Checks a configured VAT rate: 0–100 % with at most 4 decimals.</summary>
    public static IReadOnlyList<ValidationError> ValidateVatRate(decimal rate, string field = "RatePercent")
    {
        var errors = new List<ValidationError>();
        CheckVatRate(errors, field, rate);
        return errors;
    }

    private static void CheckVatRate(List<ValidationError> errors, string field, decimal rate) =>
        CheckPercent(errors, field, rate, 0m, 100m);

    private static void CheckAmount(List<ValidationError> errors, string field, decimal value)
    {
        if (value < 0m)
        {
            errors.Add(new(field, Codes.MustNotBeNegative));
        }
        else if (value > MaxAmount)
        {
            errors.Add(new(field, Codes.TooLarge));
        }
        else if (Decimals(value) > MaxDecimals)
        {
            errors.Add(new(field, Codes.TooManyDecimals));
        }
    }

    private static void CheckPercent(List<ValidationError> errors, string field, decimal value, decimal min, decimal max)
    {
        if (value < min || value > max)
        {
            errors.Add(new(field, Codes.OutOfRange));
        }
        else if (Decimals(value) > MaxDecimals)
        {
            errors.Add(new(field, Codes.TooManyDecimals));
        }
    }

    /// <summary>Number of significant decimals, ignoring trailing zeros (1.2300 → 2).</summary>
    public static int Decimals(decimal value)
    {
        var normalized = value / 1.0000000000000000000000000000m;
        return (decimal.GetBits(normalized)[3] >> 16) & 0xFF;
    }

    private static decimal SubtotalForValidation(QuoteInput input)
    {
        var r = input.Rounding;
        decimal subtotal = 0;
        foreach (var line in input.Lines)
        {
            var gross = r.Round(PricingEngine.UnitPrice(line, r) * line.Quantity);
            subtotal += gross - r.Round(gross * line.DiscountPercent / 100m);
        }

        return subtotal;
    }
}
