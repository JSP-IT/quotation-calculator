using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using QuotationCalculator.Web.Components.Shared;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Tests;

public sealed partial class LocalizationTests
{
    internal static IReadOnlyDictionary<string, string> Table(string name) =>
        (IReadOnlyDictionary<string, string>)typeof(Localizer).Assembly.GetType("QuotationCalculator.Web.Localization.Strings")!
            .GetField(name, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    private static string SourceDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuotationCalculator.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Repository root not found"), "src", "QuotationCalculator.Web");
    }

    [Fact]
    public void Finnish_and_English_have_the_same_keys_and_no_empty_texts()
    {
        var en = Table("En");
        var fi = Table("Fi");
        Assert.Empty(en.Keys.Except(fi.Keys));
        Assert.Empty(fi.Keys.Except(en.Keys));
        Assert.All(en.Concat(fi), kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
    }

    [Fact]
    public void Every_key_used_in_the_source_exists()
    {
        var en = Table("En");
        var used = Directory.EnumerateFiles(SourceDirectory(), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .SelectMany(f => UsedKey().Matches(File.ReadAllText(f)).Select(m => m.Groups["key"].Value))
            .Distinct()
            .ToList();

        Assert.NotEmpty(used);
        var missing = used.Where(k => !en.ContainsKey(k)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_counted_text_has_a_form_for_one()
    {
        var en = Table("En");
        var counted = Directory.EnumerateFiles(SourceDirectory(), "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => CountedKey().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).Distinct().ToList();
        Assert.Contains("invoice.make", counted);
        Assert.Empty(counted.SelectMany(k => new[] { k, k + ".one" }).Where(k => !en.ContainsKey(k)));
        Assert.Equal(counted.Order(), en.Keys.Where(k => k.EndsWith(".one", StringComparison.Ordinal)).Select(k => k[..^4]).Order());
    }

    [Theory]
    [InlineData("en-GB", 0, "Make a draft of 0 rows", "Harbor has 0 quotations and cannot be deleted.")]
    [InlineData("en-GB", 1, "Make a draft of 1 row", "Harbor has 1 quotation and cannot be deleted.")]
    [InlineData("en-GB", 2, "Make a draft of 2 rows", "Harbor has 2 quotations and cannot be deleted.")]
    [InlineData("fi-FI", 1, "Tee luonnos 1 rivistä", "Asiakkaalla Harbor on 1 tarjous, joten sitä ei voi poistaa.")]
    [InlineData("fi-FI", 2, "Tee luonnos 2 rivistä", "Asiakkaalla Harbor on 2 tarjousta, joten sitä ei voi poistaa.")]
    public void One_is_told_apart_from_many(string culture, int count, string rows, string inUse)
    {
        using var _ = new CultureScope(culture);
        var l = new Localizer();
        Assert.Equal((rows, inUse), (l.Count("invoice.make", count), l.Count("customers.inUse", count, "Harbor")));
    }

    [Fact]
    public void Every_enum_value_and_error_code_has_a_text()
    {
        var en = Table("En");
        var keys = Enum.GetNames<QuoteStatus>().Select(n => "status." + n)
            .Concat(Enum.GetNames<LineKind>().Select(n => "kind." + n))
            .Concat(Enum.GetNames<PricingMethod>().SelectMany(n => new[] { "pricing." + n, "pricingValue." + n }))
            .Concat(Enum.GetNames<DiscountType>().Select(n => "discount." + n))
            .Concat(Enum.GetNames<UserRole>().Select(n => "role." + n))
            .Concat(new[] { "none", "negative", "low", "fair", "good" }.Select(n => "margin." + n))
            .Concat(Localizer.Languages.Select(l => "language." + l))
            .Concat(Constants(typeof(ErrorCodes)).Concat(Constants(typeof(QuoteValidator.Codes))).Select(c => "error." + c));
        var missing = keys.Where(k => !en.ContainsKey(k)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_validated_field_has_a_name()
    {
        var en = Table("En");
        var fields = typeof(Quotation).GetProperties().Select(p => p.Name)
            .Concat(typeof(QuoteLine).GetProperties().Select(p => p.Name))
            .Concat(typeof(QuoteScenario).GetProperties().Select(p => p.Name))
            .Concat(typeof(Customer).GetProperties().Select(p => p.Name))
            .Concat(typeof(CompanySettings).GetProperties().Select(p => p.Name))
            .Concat(typeof(VatRate).GetProperties().Select(p => p.Name))
            .Except(["Id", "QuotationId", "SortOrder", "CreatedAt", "UpdatedAt", "ConcurrencyStamp", "Quotations", "CreatedBy", "CreatedById",
                "NetTotal", "TotalIncludingVat", "Profit", "MarginPercent", "Lines", "Scenarios", "LogoContentType", "OverrideDiscount",
                "DiscountType", "DiscountValue", "CurrencyDecimals", "CurrencyCode", "Number", "StatusChangedAt", "IsDemo", "LastImportId",
                "ContractRef", "ContractUrl", "ContractLinkedAt", "CatalogPrice", "CatalogVatIncluded", "SourceApp", "SourceRef", "SourceTitle",
                "RowRef", "Links"]);
        var missing = fields.Distinct().Where(f => !en.ContainsKey("field." + f)).ToList();
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("Lines[2].Quantity", "Row 3, Quantity")]
    [InlineData("Scenarios[0].CostChangePercent", "Scenario 1, Cost change %")]
    [InlineData("Scenarios[1].Discount.Value", "Scenario 2, Quotation discount")]
    [InlineData("Discount.Value", "Quotation discount")]
    [InlineData("Rounding.CurrencyDecimals", "Decimals")]
    [InlineData("Title", "Title")]
    public void Field_names_are_readable(string field, string expected)
    {
        using var _ = new CultureScope("en-GB");
        Assert.Equal(expected, Messages.FieldName(new Localizer(), field));
    }

    [Fact]
    public void Messages_combine_field_and_error()
    {
        using var _ = new CultureScope("fi-FI");
        Assert.Equal("Rivi 2, Määrä: on oltava suurempi kuin nolla", Messages.Describe(new Localizer(), new FieldError("Lines[1].Quantity", "must_be_positive")));
    }

    [Fact]
    public void The_language_follows_the_ui_culture()
    {
        using (new CultureScope("fi-FI"))
        {
            Assert.Equal("Tallenna", new Localizer()["action.save"]);
        }

        using (new CultureScope("en-GB"))
        {
            Assert.Equal("Save", new Localizer()["action.save"]);
            Assert.Equal("Row 7", new Localizer()["error.row", 7]);
        }
    }

    private static IEnumerable<string> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!);

    [GeneratedRegex("""(?:\bL\[|\bt\(|\bT\(|Localizer\.(?:Get|Format)\([^,]+,\s*)"(?<key>[a-zA-Z]+\.[A-Za-z0-9_.]*[A-Za-z0-9_])"(?!\s*\+)""")]
    private static partial Regex UsedKey();

    [GeneratedRegex("""\bL\.Count\("([a-zA-Z.]+)""")]
    private static partial Regex CountedKey();
}

public sealed class FormatterTests
{
    private static readonly CultureInfo Fi = CultureInfo.GetCultureInfo("fi-FI");
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    [Fact]
    public void Formats_money_by_language()
    {
        Assert.Equal("1\u00a0234,50\u00a0€", Formatter.Money(1234.5m, "EUR", 2, Fi));
        Assert.Equal("€1,234.50", Formatter.Money(1234.5m, "EUR", 2, En));
        Assert.Equal("-€150.00", Formatter.Money(-150m, "EUR", 2, En));
        Assert.Equal("1,235\u00a0JPY", Formatter.Money(1234.5m, "JPY", 0, En));
        Assert.Equal("12,00\u00a0SEK", Formatter.Money(12m, "SEK", 2, Fi));
    }

    [Fact]
    public void Formats_percentages_and_rates()
    {
        Assert.Equal("21,1\u00a0%", Formatter.Percent(21.147m, Fi));
        Assert.Equal("21.1%", Formatter.Percent(21.147m, En));
        Assert.Equal("–", Formatter.Percent(null, En));
        Assert.Equal("25,5\u00a0%", Formatter.Rate(25.50m, Fi));
        Assert.Equal("24%", Formatter.Rate(24.0000m, En));
        Assert.Equal("1.5", Formatter.Quantity(1.5000m, En));
    }

    [Fact]
    public void Formats_dates()
    {
        Assert.Equal("5.3.2026", Formatter.Date(new DateOnly(2026, 3, 5), Fi));
        Assert.Equal("5 Mar 2026", Formatter.Date(new DateOnly(2026, 3, 5), En));
    }

    [Theory]
    [InlineData("1,5", 1.5)]
    [InlineData("1.5", 1.5)]
    [InlineData(" 1 234,50 ", 1234.5)]
    [InlineData("-3", -3)]
    [InlineData("\u22123", -3)]
    [InlineData("0", 0)]
    public void Number_input_accepts_comma_and_dot(string text, double expected)
    {
        Assert.True(NumberInput.TryParse(text, out var value));
        Assert.Equal((decimal)expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1e5")]
    [InlineData("1,2,3")]
    public void Number_input_rejects_other_text(string text) => Assert.False(NumberInput.TryParse(text, out _));
}

/// <summary>Sets the current culture for the duration of a test.</summary>
public sealed class CultureScope : IDisposable
{
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo uiCulture = CultureInfo.CurrentUICulture;

    public CultureScope(string name)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = uiCulture;
    }
}
