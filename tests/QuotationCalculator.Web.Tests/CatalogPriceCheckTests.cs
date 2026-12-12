using System.Security.Claims;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages.Quotes;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Suite;
using TestContext = Xunit.TestContext;

namespace QuotationCalculator.Web.Tests;

/// <summary>Rows added from a price list tell when the price in Price List Builder has changed since.</summary>
public sealed class CatalogPriceCheckTests : BunitContext
{
    private const string AccessToken = "access-token-of-the-person";

    private readonly TestServices s = new();
    private readonly CultureScope culture = new("en-GB");
    private readonly FakePriceListBuilder priceLists = new() { ValidToken = () => AccessToken };
    private readonly string sessionId;

    public CatalogPriceCheckTests()
    {
        Services.AddSingleton<Localizer>();
        Services.AddSingleton(s.Settings);
        Services.AddSingleton(s.Customers);
        Services.AddSingleton(s.Quotes);
        Services.AddSingleton(new SuiteSettings
        {
            Issuer = FakeOidcProvider.Issuer,
            ClientSecret = FakeOidcProvider.ClientSecret,
            PublicUrl = FakeOidcProvider.PublicUrl,
            CatalogUrl = FakePriceListBuilder.BaseUrl,
        });
        Services.AddSingleton<TimeProvider>(s.Clock);
        Services.AddLogging();
        Services.AddOptions();
        Services.AddSingleton<SuiteTokenStore>();
        Services.AddScoped<PriceListCatalog>();
        Services.AddHttpClient(PriceListCatalog.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => priceLists);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = AddAuthorization();
        sessionId = Services.GetRequiredService<SuiteTokenStore>().Add(1, new SuiteTokenSet { AccessToken = AccessToken, AccessTokenExpiresAt = s.Clock.GetUtcNow().AddHours(1) });
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(SuiteTokenStore.SessionClaim, sessionId));
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        priceLists.Dispose();
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    /// <summary>
    /// A quotation with three rows from price lists: one whose price has changed since (40.00 then, 42.50 now), one
    /// that is no longer there and one whose price is the same; and an ordinary row.
    /// </summary>
    private async Task<int> SaveQuoteAsync(QuoteStatus status = QuoteStatus.Draft)
    {
        await s.Settings.SaveVatRateAsync(new VatRate { Name = "Standard", RatePercent = 25.5m, IsDefault = true }, TestContext.Current.CancellationToken);
        var quote = TestServices.SampleQuote();
        quote.Status = status;
        quote.Lines.Add(Row(2, "Office cleaning", "list-7:row-42", 40m, vatIncluded: false));
        quote.Lines.Add(Row(3, "Floor waxing", "list-gone:row-1", 15m, vatIncluded: false));
        quote.Lines.Add(Row(4, "Window cleaning", "list-8:row-3", 4.9m, vatIncluded: true));
        var saved = await s.Quotes.SaveAsync(quote, null, TestContext.Current.CancellationToken);
        Assert.True(saved.Succeeded);
        return saved.Value;

        static QuoteLine Row(int order, string description, string itemId, decimal price, bool vatIncluded) => new()
        {
            SortOrder = order,
            Kind = LineKind.Product,
            Description = description,
            Quantity = 1m,
            Unit = "h",
            Pricing = PricingMethod.FixedPrice,
            PricingValue = price,
            VatRatePercent = 25.5m,
            CatalogItemId = itemId,
            CatalogPrice = price,
            CatalogVatIncluded = vatIncluded,
        };
    }

    private static void WaitFor(IRenderedComponent<QuoteEditor> cut, Action assertion) => cut.WaitForAssertion(assertion, TimeSpan.FromSeconds(5));

    [Fact]
    public async Task A_changed_price_is_shown_on_the_row_and_can_be_taken()
    {
        var id = await SaveQuoteAsync();
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));

        WaitFor(cut, () => Assert.Equal(2, cut.FindAll(".line-catalog").Count));
        var request = Assert.Single(priceLists.Requests);
        Assert.Equal("/api/suite/catalog?ids=list-7%3Arow-42,list-gone%3Arow-1,list-8%3Arow-3&limit=50", request.PathAndQuery);
        Assert.Equal(AccessToken, request.Token);

        var rows = cut.FindAll(".line-item");
        Assert.Empty(rows[0].QuerySelectorAll(".line-catalog"));
        Assert.Contains("now €42.50 excl. VAT, was €40.00 excl. VAT", rows[2].QuerySelector(".line-catalog")!.TextContent, StringComparison.Ordinal);
        Assert.Contains("no longer in the price lists", rows[3].QuerySelector(".line-catalog")!.TextContent, StringComparison.Ordinal);
        Assert.Empty(rows[4].QuerySelectorAll(".line-catalog"));
        Assert.Contains("Price list notices on 2 rows.", cut.Markup, StringComparison.Ordinal);

        var take = rows[2].QuerySelector(".line-catalog button")!;
        Assert.Equal("Use the new price on row 3", take.GetAttribute("aria-label"));
        take.Click();

        WaitFor(cut, () => Assert.Single(cut.FindAll(".line-catalog")));
        Assert.Equal("42.5", cut.Find("#l2-value").GetAttribute("value"));
        Assert.Contains("Row 3 now has the price list's price.", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Unsaved changes", cut.Markup, StringComparison.Ordinal);

        // Saved, the row remembers the new price, so the hint does not come back.
        cut.FindAll("button").Single(b => b.TextContent == "Save").Click();
        WaitFor(cut, () => Assert.Contains("saved", cut.Find(".alert-success").TextContent, StringComparison.OrdinalIgnoreCase));
        var stored = await s.Quotes.GetAsync(id, TestContext.Current.CancellationToken);
        Assert.Equal(42.50m, stored!.Lines[2].CatalogPrice);
        WaitFor(cut, () => Assert.Equal(2, priceLists.Requests.Count));
        WaitFor(cut, () => Assert.Single(cut.FindAll(".line-catalog")));
    }

    [Fact]
    public async Task A_sent_quotation_is_not_checked()
    {
        var id = await SaveQuoteAsync(QuoteStatus.Sent);
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));
        cut.WaitForElement("#l0-desc");
        Assert.Empty(priceLists.Requests);
        Assert.Empty(cut.FindAll(".line-catalog"));
    }

    [Fact]
    public async Task An_older_price_list_builder_without_the_lookup_shows_nothing()
    {
        priceLists.WithoutLookup = true;
        var id = await SaveQuoteAsync();
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));
        WaitFor(cut, () => Assert.Single(priceLists.Requests));
        cut.WaitForElement("#l0-desc");
        Assert.Empty(cut.FindAll(".line-catalog"));
        Assert.Empty(cut.FindAll(".catalog-note"));
    }

    [Fact]
    public async Task When_price_list_builder_is_down_the_editor_works_and_says_so()
    {
        priceLists.Unreachable = true;
        var id = await SaveQuoteAsync();
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));
        WaitFor(cut, () => Assert.Contains("rows' prices were not checked", cut.Find(".catalog-note").TextContent, StringComparison.Ordinal));
        Assert.Empty(cut.FindAll(".line-catalog"));

        priceLists.Unreachable = false;
        cut.Find(".catalog-note button").Click();
        WaitFor(cut, () => Assert.Equal(2, cut.FindAll(".line-catalog").Count));
        Assert.Empty(cut.FindAll(".catalog-note"));
    }

    [Fact]
    public async Task Without_tokens_the_check_asks_to_sign_in_again()
    {
        var id = await SaveQuoteAsync();
        Services.GetRequiredService<SuiteTokenStore>().Remove(sessionId);
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));
        WaitFor(cut, () => Assert.Contains("Sign in again to check the rows' prices", cut.Find(".catalog-note").TextContent, StringComparison.Ordinal));
        Assert.Empty(priceLists.Requests);
    }

    [Fact]
    public void A_row_remembers_the_item_and_its_price()
    {
        var item = new CatalogItem("list-8:row-3", "list-8", "Consumer prices", "Window cleaning", string.Empty, "m²", 4.90m, "EUR", 25.5m, true, null);
        var quote = TestServices.SampleQuote();
        var line = CatalogLines.ToLine(item, quote, 25.5m);
        Assert.Equal(("list-8:row-3", 4.90m, true), (line.CatalogItemId, line.CatalogPrice, line.CatalogVatIncluded));
        Assert.False(CatalogLines.PriceChanged(line, item));

        var raised = item with { Price = 5.20m };
        Assert.True(CatalogLines.PriceChanged(line, raised));
        Assert.True(CatalogLines.PriceChanged(line, item with { VatIncluded = false }));

        line.Quantity = 3m;
        line.DiscountPercent = 10m;
        CatalogLines.TakePrice(line, raised, quote);
        Assert.Equal((4.14m, 25.5m, 5.20m), (line.PricingValue, line.VatRatePercent, line.CatalogPrice!.Value));
        Assert.Equal((3m, 10m), (line.Quantity, line.DiscountPercent));
        Assert.False(CatalogLines.PriceChanged(line, raised));

        // Only an item that was asked about and did not come back counts as removed.
        var check = new CatalogCheck(["list-8:row-3", "gone:1"], []);
        Assert.Equal(CatalogHintKind.Removed, check.Hint(line)!.Kind);
        Assert.Null(check.Hint(new QuoteLine { CatalogItemId = "never:asked" }));
        Assert.Null(check.Hint(new QuoteLine()));
        check.Add(raised);
        Assert.Null(check.Hint(line));
    }
}
