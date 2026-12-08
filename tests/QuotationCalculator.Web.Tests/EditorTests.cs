using System.Security.Claims;
using Bunit;
using TestContext = Xunit.TestContext;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages.Quotes;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Tests;

/// <summary>Drives the interactive quotation editor against a real database.</summary>
public sealed class EditorTests : BunitContext
{
    private readonly TestServices s = new();
    private readonly CultureScope culture = new("en-GB");

    public EditorTests()
    {
        Services.AddSingleton<Localizer>();
        Services.AddSingleton(s.Settings);
        Services.AddSingleton(s.Customers);
        Services.AddSingleton(s.Quotes);
        Services.AddSingleton(new QuotationCalculator.Web.Suite.SuiteSettings());
        JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = AddAuthorization();
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"));
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private static string Summary(IRenderedComponent<QuoteEditor> cut, string label) =>
        cut.FindAll(".totals > div").Single(d => d.QuerySelector("dt")!.TextContent.StartsWith(label, StringComparison.Ordinal)).QuerySelector("dd")!.TextContent;

    [Fact]
    public async Task Calculates_while_typing_and_saves_a_new_quotation()
    {
        await s.Users.CreateAsync(new UserInput("aino@example.com", "Aino", UserRole.Admin, "long enough password"), TestContext.Current.CancellationToken);
        await s.Settings.SaveVatRateAsync(new VatRate { Name = "Standard", RatePercent = 24m, IsDefault = true }, TestContext.Current.CancellationToken);
        var cut = Render<QuoteEditor>();
        cut.WaitForElement("#l0-desc");

        cut.Find("#l0-desc").Input("Standing desk");
        cut.Find("#l0-qty").Input("2");
        cut.Find("#l0-cost").Input("400");

        // Default markup 25 %: 500.00 per unit, 1 000.00 net, VAT 24 % 240.00.
        Assert.Equal("€1,000.00", Summary(cut, "Total excl. VAT"));
        Assert.Equal("€240.00", Summary(cut, "VAT 24%"));
        Assert.Equal("€1,240.00", Summary(cut, "Total incl. VAT"));
        Assert.Equal("20.0%", cut.Find(".margin-value").TextContent);
        Assert.Contains("margin-fair", cut.Find(".margin-indicator").ClassList);
        Assert.Contains("Unsaved changes", cut.Markup, StringComparison.Ordinal);

        // A quotation discount that makes the price lower than the cost shows a loss.
        cut.Find("#qdisc-type").Change(nameof(DiscountType.Percent));
        cut.Find("#qdisc-value").Input("25");
        Assert.Equal("-€50.00", Summary(cut, "Profit"));
        Assert.Contains("margin-negative", cut.Find(".margin-indicator").ClassList);
        Assert.Contains("priced below cost", cut.Markup, StringComparison.Ordinal);
        cut.Find("#qdisc-value").Input("5");

        // Saving without a title is refused with a readable message.
        cut.FindAll("button").Single(b => b.TextContent == "Save").Click();
        cut.WaitForAssertion(() => Assert.Contains("Title: is required", cut.Find("[role=alert]").TextContent, StringComparison.Ordinal));

        cut.Find("#title").Input("Office furniture");
        cut.FindAll("button").Single(b => b.TextContent == "Save").Click();
        cut.WaitForAssertion(() => Assert.EndsWith("/quotes/1", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal));

        var saved = await s.Quotes.GetAsync(1, TestContext.Current.CancellationToken);
        Assert.Equal("Q-2026-0001", saved!.Number);
        Assert.Equal(950.00m, saved.NetTotal);
        Assert.Equal(24m, Assert.Single(saved.Lines).VatRatePercent);
    }

    [Fact]
    public void Without_the_price_list_setting_there_is_no_price_list_button()
    {
        var cut = Render<QuoteEditor>();
        cut.WaitForElement("#l0-desc");
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Contains("price list", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Invalid_values_are_flagged_without_losing_the_totals_of_other_rows()
    {
        var cut = Render<QuoteEditor>();
        cut.WaitForElement("#l0-qty");

        cut.Find("#l0-qty").Input("0");

        Assert.Equal("true", cut.Find("#l0-qty").GetAttribute("aria-invalid"));
        Assert.Contains("Row 1, Quantity: must be greater than zero", cut.Find(".line-errors").TextContent, StringComparison.Ordinal);
        Assert.Contains("Correct the highlighted values", cut.Find(".summary-card").TextContent, StringComparison.Ordinal);

        cut.Find("#l0-qty").Input("1,5");
        Assert.Empty(cut.FindAll(".line-errors"));
        await Task.CompletedTask;
    }

    [Fact]
    public void Switching_the_pricing_method_keeps_the_unit_price()
    {
        var cut = Render<QuoteEditor>();
        cut.WaitForElement("#l0-cost");
        cut.Find("#l0-cost").Input("80");
        Assert.Contains("€100.00", cut.Find(".line-figures").TextContent, StringComparison.Ordinal); // 80 + 25 %

        cut.Find("#l0-pricing").Change(nameof(PricingMethod.Margin));
        Assert.Equal("20", cut.Find("#l0-value").GetAttribute("value"));
        Assert.Contains("€100.00", cut.Find(".line-figures").TextContent, StringComparison.Ordinal);

        cut.Find("#l0-pricing").Change(nameof(PricingMethod.FixedPrice));
        Assert.Equal("100", cut.Find("#l0-value").GetAttribute("value"));
    }

    [Fact]
    public async Task Scenarios_are_compared_with_the_quotation()
    {
        var id = (await s.Quotes.SaveAsync(TestServices.SampleQuote(), null, TestContext.Current.CancellationToken)).Value;
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));
        cut.WaitForElement("#l0-desc");

        cut.FindAll("button").Single(b => b.TextContent.Contains("Add scenario", StringComparison.Ordinal)).Click();

        var rows = cut.FindAll(".compare-table tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("Current quotation", rows[0].TextContent, StringComparison.Ordinal);
        // Scenario 1 raises costs by 5 %: cabinets follow their markup, labour keeps its fixed price.
        // Base profit 295.00. New: net (4 × 262.50 + 550.00) × 0.9 = 1 440.00, cost 840.00 + 315.00 = 1 155.00 → 285.00.
        Assert.Contains("€1,440.00", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("-€10.00", rows[1].TextContent, StringComparison.Ordinal);
    }
}
