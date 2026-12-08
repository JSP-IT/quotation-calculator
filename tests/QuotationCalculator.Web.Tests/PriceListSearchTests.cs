using System.Net;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages.Quotes;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Suite;
using TestContext = Xunit.TestContext;

namespace QuotationCalculator.Web.Tests;

/// <summary>"Add from price list" in the quotation editor, against a fake Price List Builder.</summary>
public sealed class PriceListSearchTests : BunitContext
{
    private const string AccessToken = "access-token-of-the-person";

    private readonly TestServices s = new();
    private readonly CultureScope culture = new("en-GB");
    private readonly FakePriceListBuilder priceLists = new() { ValidToken = () => AccessToken };
    private readonly BunitAuthorizationContext auth;

    public PriceListSearchTests()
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
        auth = AddAuthorization();
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        priceLists.Dispose();
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private async Task<IRenderedComponent<QuoteEditor>> OpenAsync(bool withTokens = true)
    {
        await s.Settings.SaveVatRateAsync(new VatRate { Name = "Standard", RatePercent = 25.5m, IsDefault = true }, TestContext.Current.CancellationToken);
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "1") };
        if (withTokens)
        {
            var id = Services.GetRequiredService<SuiteTokenStore>().Add(1, new SuiteTokenSet { AccessToken = AccessToken, AccessTokenExpiresAt = s.Clock.GetUtcNow().AddHours(1) });
            claims.Add(new Claim(SuiteTokenStore.SessionClaim, id));
        }

        auth.SetAuthorized("Aino");
        auth.SetClaims([.. claims]);

        Services.GetRequiredService<NavigationManager>().NavigateTo("quotes/new");
        var cut = Render<QuoteEditor>();
        cut.WaitForElement("#l0-desc");
        cut.FindAll("button").Single(b => b.TextContent.Contains("Add from price list", StringComparison.Ordinal)).Click();
        return cut;
    }

    private static void WaitFor(IRenderedComponent<QuoteEditor> cut, Action assertion) => cut.WaitForAssertion(assertion, TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Searching_and_choosing_an_item_adds_an_ordinary_row()
    {
        var cut = await OpenAsync();
        WaitFor(cut, () => Assert.Equal(3, cut.FindAll("#catalog-results [role=option]").Count));
        Assert.Equal(AccessToken, priceLists.Requests.Last().Token);
        Assert.Equal("en", priceLists.Requests.Last().Language);

        // An item in another currency is shown, but cannot be added, and says why.
        var sek = cut.FindAll("[role=option]").Single(o => o.TextContent.Contains("Carpet wash", StringComparison.Ordinal));
        Assert.Equal("true", sek.GetAttribute("aria-disabled"));
        Assert.Contains("The price is in SEK and this quotation is in EUR", sek.TextContent, StringComparison.Ordinal);
        sek.Click();
        WaitFor(cut, () => Assert.Contains("cannot be added", cut.Find(".catalog-search [role=status]").TextContent, StringComparison.Ordinal));
        Assert.Single(cut.FindAll(".line-item"));

        // Typing searches after a pause; the keyboard chooses and adds.
        cut.Find("#catalog-q").Input("window");
        WaitFor(cut, () => Assert.Single(cut.FindAll("#catalog-results [role=option]")));
        Assert.Equal("/api/suite/catalog?q=window&limit=20", priceLists.Requests.Last().PathAndQuery);
        var option = cut.Find("[role=option]");
        Assert.Contains("€4.90 / m²", option.TextContent, StringComparison.Ordinal);
        Assert.Contains("incl. VAT 25.5%", option.TextContent, StringComparison.Ordinal);
        Assert.Contains("On the quotation €3.90 excl. VAT", option.TextContent, StringComparison.Ordinal);
        Assert.Equal(option.Id, cut.Find("#catalog-q").GetAttribute("aria-activedescendant"));
        Assert.Contains("Open the price list Consumer prices", cut.Find(".catalog-open a").TextContent, StringComparison.Ordinal);
        Assert.Equal("noopener noreferrer", cut.Find(".catalog-open a").GetAttribute("rel"));

        cut.Find("#catalog-q").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        WaitFor(cut, () => Assert.Equal(2, cut.FindAll(".line-item").Count));
        Assert.Equal("Window cleaning", cut.Find("#l1-desc").GetAttribute("value"));
        Assert.Equal("m²", cut.Find("#l1-unit").GetAttribute("value"));
        Assert.Equal("1", cut.Find("#l1-qty").GetAttribute("value"));
        Assert.Equal(nameof(PricingMethod.FixedPrice), cut.Find("#l1-pricing").GetAttribute("value"));
        Assert.Equal("3.9", cut.Find("#l1-value").GetAttribute("value"));
        Assert.Equal("25.5", cut.Find("#l1-vat").GetAttribute("value"));
        Assert.Contains("Row 2 added: Window cleaning", cut.Find(".catalog-search [role=status]").TextContent, StringComparison.Ordinal);
        Assert.Contains("Unsaved changes", cut.Markup, StringComparison.Ordinal);

        // The row is ordinary: it can be edited like any other.
        cut.Find("#l1-qty").Input("3");
        WaitFor(cut, () => Assert.Contains("€11.70", cut.FindAll(".line-figures")[1].TextContent, StringComparison.Ordinal));

        // Escape closes the search.
        cut.Find(".catalog-search").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        WaitFor(cut, () => Assert.Empty(cut.FindAll(".catalog-search")));
    }

    [Fact]
    public async Task Arrow_keys_move_through_the_results()
    {
        var cut = await OpenAsync();
        WaitFor(cut, () => Assert.Equal(3, cut.FindAll("[role=option]").Count));
        string? Active() => cut.Find("#catalog-q").GetAttribute("aria-activedescendant");
        void Press(string key) => cut.Find("#catalog-q").KeyDown(new KeyboardEventArgs { Key = key });

        Assert.Equal("catalog-item-0", Active());
        Press("ArrowDown");
        WaitFor(cut, () => Assert.Equal("catalog-item-1", Active()));
        Press("ArrowUp");
        WaitFor(cut, () => Assert.Equal("catalog-item-0", Active()));
        Press("ArrowUp");
        WaitFor(cut, () => Assert.Equal("catalog-item-2", Active()));
        Assert.Equal("true", cut.Find("#catalog-item-2").GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task Without_tokens_the_search_asks_to_sign_in_again_and_comes_back()
    {
        var cut = await OpenAsync(withTokens: false);
        WaitFor(cut, () => Assert.Contains("Sign in again to use the price lists", cut.Find(".catalog-note").TextContent, StringComparison.Ordinal));
        var link = cut.Find(".catalog-note a");
        Assert.Equal("/auth/oidc/login?next=%2Fquotes%2Fnew", link.GetAttribute("href"));
        Assert.Equal("false", link.GetAttribute("data-enhance-nav"));
        Assert.Empty(priceLists.Requests);
        // The rest of the editor keeps working.
        cut.Find("#l0-desc").Input("Standing desk");
        WaitFor(cut, () => Assert.Equal("Standing desk", cut.Find("#l0-desc").GetAttribute("value")));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "You have no access to Price List Builder")]
    [InlineData(HttpStatusCode.NotFound, "does not offer its price lists to other apps")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Price List Builder is not reachable right now")]
    public async Task Failures_are_explained_in_the_search(HttpStatusCode status, string text)
    {
        priceLists.Status = status;
        var cut = await OpenAsync();
        WaitFor(cut, () => Assert.Contains(text, cut.Find(".catalog-note").TextContent, StringComparison.Ordinal));
        Assert.Empty(cut.FindAll("[role=option]"));
        if (status == HttpStatusCode.ServiceUnavailable)
        {
            priceLists.Status = null;
            cut.FindAll(".catalog-note button").Single().Click();
            WaitFor(cut, () => Assert.Equal(3, cut.FindAll("[role=option]").Count));
        }
    }

    [Fact]
    public async Task Text_from_price_list_builder_is_shown_as_text()
    {
        priceLists.Body = """
            {"contract":1,"app":"price-list-builder","items":[{"id":"x:1","list":{"id":"x","name":"<b>List</b>"},"name":"<script>alert(1)</script>Tool",
            "description":"<img src=x onerror=alert(1)>","unit":"pcs","price":"10.00","currency":"EUR","vatRate":"25.5","vatIncluded":false,"url":"javascript:alert(1)"}]}
            """;
        var cut = await OpenAsync();
        WaitFor(cut, () => Assert.Single(cut.FindAll("[role=option]")));
        Assert.Equal("<script>alert(1)</script>Tool", cut.Find(".catalog-item-name").TextContent);
        Assert.Empty(cut.FindAll(".catalog-search script"));
        Assert.Empty(cut.FindAll(".catalog-search img"));
        Assert.Empty(cut.FindAll(".catalog-search b"));
        // A link that is not http or https is not shown.
        Assert.Empty(cut.FindAll(".catalog-open"));
    }
}
