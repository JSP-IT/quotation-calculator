using Bunit;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Shared;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Tests;

public sealed class ComponentTests : BunitContext
{
    public ComponentTests() => Services.AddSingleton<Localizer>();

    [Theory]
    [InlineData(30, "margin-good", "On target")]
    [InlineData(25, "margin-good", "On target")]
    [InlineData(24.99, "margin-fair", "Below target")]
    [InlineData(9.99, "margin-low", "Below minimum")]
    [InlineData(-5, "margin-negative", "Loss")]
    public void Margin_indicator_shows_the_status_as_text_and_colour(double margin, string cssClass, string text)
    {
        using var _ = new CultureScope("en-GB");
        var cut = Render<MarginIndicator>(p => p.Add(x => x.Margin, (decimal)margin).Add(x => x.Target, 25m).Add(x => x.Minimum, 10m));
        var root = cut.Find(".margin-indicator");
        Assert.Contains(cssClass, root.ClassList);
        Assert.Contains(text, cut.Find(".margin-status").TextContent, StringComparison.Ordinal);
        Assert.Equal("10", cut.Find("meter").GetAttribute("low"));
        Assert.Equal("25", cut.Find("meter").GetAttribute("high"));
    }

    [Fact]
    public void Compact_margin_badge_has_a_screen_reader_status()
    {
        using var _ = new CultureScope("fi-FI");
        var cut = Render<MarginIndicator>(p => p.Add(x => x.Margin, null).Add(x => x.Compact, true));
        Assert.Contains("margin-none", cut.Find(".margin-badge").ClassList);
        Assert.Equal("(Ei myyntiä)", cut.Find(".visually-hidden").TextContent.Trim());
    }

    [Fact]
    public void Number_input_accepts_a_finnish_decimal_comma()
    {
        using var _ = new CultureScope("fi-FI");
        decimal value = 2.5m;
        var cut = Render<NumberInput>(p => p.Add(x => x.Value, value).Add(x => x.ValueChanged, v => value = v));
        Assert.Equal("2,5", cut.Find("input").GetAttribute("value"));

        cut.Find("input").Input("12,75");
        Assert.Equal(12.75m, value);
        Assert.Null(cut.Find("input").GetAttribute("aria-invalid"));
    }

    [Fact]
    public void Number_input_keeps_invalid_text_and_marks_it()
    {
        using var _ = new CultureScope("en-GB");
        decimal value = 3m;
        var cut = Render<NumberInput>(p => p.Add(x => x.Value, value).Add(x => x.ValueChanged, v => value = v));

        cut.Find("input").Input("3x");

        Assert.Equal(3m, value);
        Assert.Equal("true", cut.Find("input").GetAttribute("aria-invalid"));
        Assert.Equal("3x", cut.Find("input").GetAttribute("value"));
    }

    [Fact]
    public void Status_badge_shows_expired_sent_quotations()
    {
        using var _ = new CultureScope("en-GB");
        var cut = Render<StatusBadge>(p => p.Add(x => x.Status, QuoteStatus.Sent).Add(x => x.Expired, true));
        Assert.Equal("Expired", cut.Find("span").TextContent.Trim());
        Assert.Contains("status-expired", cut.Find("span").ClassList);
    }
}
