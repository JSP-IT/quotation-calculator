using System.Net;
using System.Security.Claims;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Layout;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

/// <summary>The bell in the top bar and the messages under it, as the page shows them.</summary>
public sealed class SuiteBarComponentTests : BunitContext
{
    private const string AccessToken = "access-token-of-the-person";

    private readonly FakeClock clock = new(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
    private readonly CultureScope culture = new("en-GB");
    private readonly FakeDashboard dashboard = new();

    public SuiteBarComponentTests()
    {
        Services.AddSingleton<Localizer>();
        Services.AddSingleton(new SuiteSettings
        {
            Issuer = FakeOidcProvider.Issuer,
            ClientSecret = FakeOidcProvider.ClientSecret,
            PublicUrl = FakeOidcProvider.PublicUrl,
            SuiteUrl = "http://suite.example.test",
            SuiteInternalUrl = FakeDashboard.InternalUrl,
        });
        Services.AddSingleton<TimeProvider>(clock);
        Services.AddLogging();
        Services.AddOptions();
        Services.AddSingleton<SuiteTokenStore>();
        Services.AddSingleton<SuiteBarClient>();
        Services.AddHttpClient(PriceListCatalog.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => dashboard);
        Services.AddSingleton<AntiforgeryStateProvider, NoAntiforgery>();
        JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = AddAuthorization();
        var session = Services.GetRequiredService<SuiteTokenStore>().Add(1, new SuiteTokenSet { AccessToken = AccessToken, AccessTokenExpiresAt = clock.GetUtcNow().AddHours(1) });
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(SuiteTokenStore.SessionClaim, session));
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        await base.DisposeAsyncCore();
        dashboard.Dispose();
    }

    /// <summary>The sign-out form of the layout has no token here.</summary>
    private sealed class NoAntiforgery : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken? GetAntiforgeryToken() => null;
    }

    private IRenderedComponent<SuiteBarHost> RenderBar() => Render<SuiteBarHost>();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_language_switch_tells_the_dashboard_and_opens_the_page_in_the_language_also_when_the_dashboard_is_down(bool down)
    {
        if (down)
        {
            // The bar, then the choice.
            dashboard.Down();
            dashboard.Down();
        }

        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("quotes?status=Sent");
        var cut = Render<MainLayout>();
        cut.WaitForAssertion(() => Assert.Single(dashboard.Requests), TimeSpan.FromSeconds(5));
        Assert.Equal("Business Suite", cut.Find("a.suite-link > span:last-child").TextContent);

        cut.Find(".language-switch button[lang=fi]").Click();

        cut.WaitForAssertion(() => Assert.EndsWith("/culture/fi?returnUrl=%2Fquotes%3Fstatus%3DSent", navigation.Uri, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        var put = dashboard.Requests.Last();
        Assert.Equal((HttpMethod.Put, "/api/suite-bar/language", "Bearer " + AccessToken, "{\"language\":\"fi\"}"),
            (put.Method, put.Url.AbsolutePath, put.Authorization, put.Body));
    }

    [Fact]
    public async Task The_bell_and_the_messages_appear_after_the_page_and_a_message_can_be_dismissed()
    {
        var cut = RenderBar();
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("a.suite-bell")), TimeSpan.FromSeconds(5));

        var bell = cut.Find("a.suite-bell");
        Assert.Equal("http://suite.example.test/notifications", bell.GetAttribute("href"));
        Assert.Equal("true", bell.QuerySelector("svg")!.GetAttribute("aria-hidden"));
        Assert.Contains("Notifications", bell.TextContent, StringComparison.Ordinal);
        Assert.Equal("3, 3 unread", cut.Find(".suite-bell-badge").TextContent);
        Assert.Equal("true", cut.Find(".suite-bell-badge > span").GetAttribute("aria-hidden"));
        Assert.Equal("Bearer " + AccessToken, Assert.Single(dashboard.Requests).Authorization);
        // Nothing to announce on the first answer: only a growing number is announced.
        Assert.Equal(string.Empty, cut.Find("[aria-live=polite]").TextContent);

        Assert.Equal("Messages from Business Suite", cut.Find("section.suite-messages").GetAttribute("aria-label"));
        var messages = cut.FindAll(".suite-message");
        Assert.Equal(2, messages.Count);
        Assert.Contains("alert-warning", messages[0].ClassName, StringComparison.Ordinal);
        Assert.Equal("Warning:", messages[0].QuerySelector("strong")!.TextContent);
        // The dashboard's text is shown as text, never as markup.
        Assert.Contains("Service break on <b>Saturday</b>.", messages[0].TextContent, StringComparison.Ordinal);
        Assert.Empty(messages[0].QuerySelectorAll("b"));
        var more = messages[0].QuerySelector("a")!;
        Assert.Equal(("https://status.example.com/", "Read more"), (more.GetAttribute("href"), more.TextContent));
        Assert.Contains("alert-info", messages[1].ClassName, StringComparison.Ordinal);
        Assert.Equal("Notice:", messages[1].QuerySelector("strong")!.TextContent);
        Assert.Null(messages[1].QuerySelector("a"));

        var dismiss = messages[0].QuerySelector("button")!;
        Assert.Equal("Dismiss", dismiss.TextContent);
        await dismiss.ClickAsync(new MouseEventArgs());

        Assert.Contains("New version of the suite", Assert.Single(cut.FindAll(".suite-message")).TextContent, StringComparison.Ordinal);
        Assert.Contains(dashboard.Requests, r => r.Method == HttpMethod.Post && r.Url.AbsoluteUri == FakeDashboard.InternalUrl + "/api/suite-bar/messages/7/dismiss");
    }

    [Fact]
    public void Without_an_answer_there_is_no_bell_and_no_message()
    {
        dashboard.Answer(HttpStatusCode.ServiceUnavailable, """{"error": "unavailable", "message": "Down."}""");

        var cut = RenderBar();
        cut.WaitForAssertion(() => Assert.Single(dashboard.Requests), TimeSpan.FromSeconds(5));

        Assert.Empty(cut.FindAll(".suite-bell"));
        Assert.Empty(cut.FindAll(".suite-message"));
    }

    [Fact]
    public void An_unread_count_of_zero_shows_the_bell_without_a_badge()
    {
        dashboard.Answer(HttpStatusCode.OK, """{"contract": 1, "unread": 0, "unreadText": "No unread", "messages": []}""");
        var empty = RenderBar();
        empty.WaitForAssertion(() => Assert.Single(empty.FindAll("a.suite-bell")), TimeSpan.FromSeconds(5));
        Assert.Empty(empty.FindAll(".suite-bell-badge"));
        Assert.Empty(empty.FindAll(".suite-messages"));
        Assert.Equal("http://suite.example.test/notifications", empty.Find("a.suite-bell").GetAttribute("href"));
    }

    [Fact]
    public void A_large_count_is_shown_as_99_plus_with_the_dashboard_s_words_for_screen_readers()
    {
        dashboard.Answer(HttpStatusCode.OK, """{"contract": 1, "unread": 250, "unreadText": "250 unread", "messages": []}""");
        var cut = RenderBar();
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".suite-bell-badge")), TimeSpan.FromSeconds(5));
        Assert.Equal("99+, 250 unread", cut.Find(".suite-bell-badge").TextContent);
    }
}

/// <summary>The suite bar with the top bar's outlet for the bell, as in the layout.</summary>
public sealed class SuiteBarHost : ComponentBase
{
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.OpenComponent<SectionOutlet>(0);
        builder.AddAttribute(1, nameof(SectionOutlet.SectionName), SuiteBar.BellSection);
        builder.CloseComponent();
        builder.OpenComponent<SuiteBar>(2);
        builder.CloseComponent();
    }
}
