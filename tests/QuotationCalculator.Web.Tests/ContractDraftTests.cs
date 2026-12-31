using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Components.Pages.Quotes;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Suite;
using TestContext = Xunit.TestContext;

namespace QuotationCalculator.Web.Tests;

public sealed class ContractDraftUnitTests
{
    private static SuiteSettings Load(Dictionary<string, string?> values) =>
        SuiteSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    private static Dictionary<string, string?> Sso(string? contracts) => new(FakeOidcProvider.Settings(localLogin: true).Select(kv => KeyValuePair.Create(kv.Key, (string?)kv.Value)))
    {
        ["SUITE_CONTRACT_URL"] = contracts,
    };

    [Fact]
    public void The_contract_url_is_read_trimmed_and_needs_single_sign_on()
    {
        var s = Load(Sso(" http://contracts:8080/ "));
        Assert.Equal("http://contracts:8080", s.ContractUrl);
        Assert.True(s.ContractsEnabled);
        Assert.False(Load(Sso(null)).ContractsEnabled);
        Assert.False(Load(new() { ["SUITE_CONTRACT_URL"] = "http://contracts:8080" }).ContractsEnabled);
    }

    [Theory]
    [InlineData("ftp://contracts", "SUITE_CONTRACT_URL must start with")]
    [InlineData("contracts:8080", "SUITE_CONTRACT_URL must start with")]
    [InlineData("http://a.test,http://b.test", "SUITE_CONTRACT_URL takes the address of one")]
    public void A_bad_contract_url_stops_the_start(string url, string message)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Load(Sso(url)));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    private static Quotation Accepted(decimal net = 7460m, string currency = "EUR", Customer? customer = null) => new()
    {
        Id = 42,
        Number = "Q-2026-0042",
        Title = "Club room\nrenovation",
        Status = QuoteStatus.Accepted,
        CurrencyCode = currency,
        NetTotal = net,
        Customer = customer,
    };

    [Fact]
    public void The_body_carries_the_customer_the_value_the_dates_and_a_link_back()
    {
        var customer = new Customer
        {
            Id = 7, Name = "Asunto Oy Koivurinne", BusinessId = " 1234567-8 ", ContactPerson = "Anna Laine", Email = "anna.laine@example.com",
            Phone = "040 123 4567", Address = "Koivukuja 3\n00100 Helsinki",
        };
        var body = ContractReminderDrafts.Body(Accepted(1234.565m, customer: customer), new DateOnly(2027, 1, 4), new DateOnly(2027, 3, 31), "https://quotes.example.test");
        Assert.Equal(
            """{"title":"Club room renovation","reference":"Q-2026-0042","startDate":"2027-01-04","endDate":"2027-03-31","partner":{"app":"quotation-calculator","id":"customer:7","name":"Asunto Oy Koivurinne","businessId":"1234567-8","contactPerson":"Anna Laine","email":"anna.laine@example.com","phone":"040 123 4567","address":"Koivukuja 3\n00100 Helsinki"},"value":{"amount":"1234.57","currency":"EUR","period":"one_time"},"source":{"app":"quotation-calculator","id":"quote:42","title":"Q-2026-0042 Club room renovation","url":"https://quotes.example.test/quotes/42"}}""",
            body.ToJsonString());
    }

    [Fact]
    public void The_partner_has_the_reference_of_a_customer_copied_from_another_app()
    {
        var customer = new Customer { Id = 7, Name = "Asunto Oy Koivurinne", SourceApp = "customer-management", SourceRef = "customer:12", SourceTitle = "x", SourceUrl = "https://customers.example.test/customers/12" };
        JsonObject Partner() => ContractReminderDrafts.Body(Accepted(customer: customer), new DateOnly(2027, 1, 4), null, string.Empty)["partner"]!.AsObject();
        Assert.Equal("""{"app":"customer-management","id":"customer:12","name":"Asunto Oy Koivurinne"}""", Partner().ToJsonString());

        // A customer copied by an earlier version has no id of the other app, so it is told as the customer here.
        customer.SourceRef = null;
        Assert.Equal("""{"app":"quotation-calculator","id":"customer:7","name":"Asunto Oy Koivurinne"}""", Partner().ToJsonString());
    }

    [Fact]
    public void What_contract_reminder_cannot_take_is_left_out()
    {
        // No customer, no end date, no public address: no partner, an open end and no link back.
        var plain = ContractReminderDrafts.Body(Accepted(customer: new Customer { Name = "  " }), new DateOnly(2027, 1, 1), null, string.Empty);
        Assert.Null(plain["partner"]);
        Assert.Null(plain["endDate"]);
        Assert.Equal("""{"app":"quotation-calculator","id":"quote:42","title":"Q-2026-0042 Club room renovation"}""", plain["source"]!.ToJsonString());
        Assert.Equal("7460.00", (string)plain["value"]!["amount"]!);

        // A value that is negative, too large or in an odd currency is left out rather than refused.
        Assert.Null(ContractReminderDrafts.Body(Accepted(-1m), new DateOnly(2027, 1, 1), null, string.Empty)["value"]);
        Assert.Null(ContractReminderDrafts.Body(Accepted(1_000_000_000_000m), new DateOnly(2027, 1, 1), null, string.Empty)["value"]);
        Assert.Null(ContractReminderDrafts.Body(Accepted(currency: "eur"), new DateOnly(2027, 1, 1), null, string.Empty)["value"]);
        Assert.Equal("0.00", (string)ContractReminderDrafts.Body(Accepted(0m), new DateOnly(2027, 1, 1), null, string.Empty)["value"]!["amount"]!);
    }

    [Fact]
    public void The_key_is_the_same_for_every_try_of_a_quotation() =>
        Assert.Equal("quotation-calculator:quote:42:contract", ContractReminderDrafts.IdempotencyKey(42));

    private static (string Ref, string Url)? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return SuiteDraftSender.Parse(document.RootElement) is { } draft ? (draft.Ref, draft.Url) : null;
    }

    [Fact]
    public void A_draft_answer_is_read_and_anything_else_is_refused()
    {
        Assert.Equal(("contract:12", "https://contracts.example.test/contracts/12"),
            Parse("""{"contract":1,"app":"contract-reminder","draft":{"id":"contract:12","title":"x","status":"draft","url":"https://contracts.example.test/contracts/12","partner":null}}"""));
        Assert.Null(Parse("""{"contract":2,"draft":{"id":"contract:12","url":"https://contracts.example.test/contracts/12"}}"""));
        Assert.Null(Parse("""{"contract":1,"draft":{"id":"contract 12","url":"https://contracts.example.test/contracts/12"}}"""));
        Assert.Null(Parse("""{"contract":1,"draft":{"id":"contract:12","url":"javascript:alert(1)"}}"""));
        Assert.Null(Parse("""{"contract":1,"draft":{"id":"contract:12","url":"/contracts/12"}}"""));
        Assert.Null(Parse("""{"contract":1,"draft":{"id":"contract:12"}}"""));
        Assert.Null(Parse("""{"contract":1,"contracts":[]}"""));
        Assert.Null(Parse("""[]"""));
    }

    [Theory]
    [InlineData("https://contracts.old.example/contracts/12", "https://contracts.new.example/contracts/12")]
    [InlineData("https://contracts.old.example", "https://contracts.new.example")]
    [InlineData("https://contracts.old.example.org/contracts/12", "https://contracts.old.example.org/contracts/12")]
    [InlineData("https://elsewhere.example/contracts/12", "https://elsewhere.example/contracts/12")]
    [InlineData("https://contracts.old.example/archive/12", "https://archive.new.example/12")]
    public void Url_rewrites_take_the_longest_leading_address(string url, string expected) =>
        Assert.Equal(expected, SuiteExportData.RewriteUrl(url,
        [
            new UrlRewrite("https://contracts.old.example", "https://contracts.new.example"),
            new UrlRewrite("https://contracts.old.example/archive", "https://archive.new.example"),
        ]));
}

/// <summary>The "Contract" panel of the quotation editor, against a real database and a fake Contract Reminder.</summary>
public sealed class ContractDraftTests : BunitContext
{
    private readonly TestServices s = new();
    private readonly CultureScope culture = new("en-GB");
    private readonly FakeContractReminder contracts = new();
    private readonly SuiteTokenStore tokens;
    private readonly string session;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ContractDraftTests()
    {
        var auth = AddAuthorization();
        Configure(this, s, contracts, enabled: true);
        tokens = Services.GetRequiredService<SuiteTokenStore>();
        session = tokens.Add(1, new SuiteTokenSet { AccessToken = "token-1", AccessTokenExpiresAt = s.Clock.GetUtcNow().AddHours(1) });
        auth.SetAuthorized("Aino");
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(SuiteTokenStore.SessionClaim, session));
    }

    /// <summary>The services of the editor and the panel; Contract Reminder's address is set when <paramref name="enabled"/>.</summary>
    private static void Configure(BunitContext context, TestServices s, FakeContractReminder contracts, bool enabled)
    {
        context.Services.AddSingleton<Localizer>();
        context.Services.AddSingleton(s.Settings);
        context.Services.AddSingleton(s.Customers);
        context.Services.AddSingleton(s.Quotes);
        context.Services.AddSingleton(s.DbFactory);
        context.Services.AddSingleton<TimeProvider>(s.Clock);
        context.Services.AddSingleton(enabled
            ? new SuiteSettings { Issuer = "https://auth.example.test/realms/suite", PublicUrl = "https://quotes.example.test", ContractUrl = FakeContractReminder.BaseUrl }
            : new SuiteSettings());
        context.Services.AddLogging();
        context.Services.AddOptions();
        context.Services.AddSingleton<SuiteTokenStore>();
        context.Services.AddHttpClient(PriceListCatalog.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => contracts);
        context.Services.AddScoped<SuiteDraftSender>();
        context.Services.AddScoped<ContractReminderDrafts>();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        culture.Dispose();
        contracts.Dispose();
        await s.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private async Task<int> SaveAsync(QuoteStatus status, bool withCustomer = true)
    {
        int? customerId = null;
        if (withCustomer)
        {
            var customer = await s.Customers.SaveAsync(new Customer
            {
                Name = "Asunto Oy Koivurinne", BusinessId = "1234567-8", ContactPerson = "Anna Laine", Email = "anna.laine@example.com", Language = "en",
            }, Ct);
            customerId = customer.Value!.Id;
        }

        var quote = TestServices.SampleQuote("Club room renovation");
        quote.Status = status;
        quote.CustomerId = customerId;
        var saved = await s.Quotes.SaveAsync(quote, null, Ct);
        Assert.True(saved.Succeeded);
        return saved.Value;
    }

    private IRenderedComponent<QuoteEditor> Open(int id)
    {
        var cut = Render<QuoteEditor>(p => p.Add(x => x.Id, id));
        cut.WaitForElement("#l0-desc");
        return cut;
    }

    private async Task<Quotation> StoredAsync(int id)
    {
        await using var db = await s.DbFactory.CreateDbContextAsync(Ct);
        return await db.Quotations.AsNoTracking().SingleAsync(q => q.Id == id, Ct);
    }

    [Fact]
    public async Task Only_a_saved_accepted_quotation_offers_the_action()
    {
        var accepted = Open(await SaveAsync(QuoteStatus.Accepted));
        Assert.Equal("Contract", accepted.Find("[data-contract-action] h2").TextContent);
        Assert.Equal("2026-03-15", accepted.Find("#contract-start").GetAttribute("value"));
        Assert.Equal(string.Empty, accepted.Find("#contract-end").GetAttribute("value") ?? string.Empty);

        foreach (var status in new[] { QuoteStatus.Draft, QuoteStatus.Sent, QuoteStatus.Rejected })
        {
            Assert.Empty(Open(await SaveAsync(status, withCustomer: false)).FindAll(".contract-card"));
        }

        Assert.Empty(Render<QuoteEditor>().FindAll(".contract-card"));
    }

    [Fact]
    public async Task The_draft_is_made_with_the_person_s_token_and_both_records_link_to_each_other()
    {
        var id = await SaveAsync(QuoteStatus.Accepted);
        var cut = Open(id);
        cut.Find("#contract-start").Change("2027-01-04");
        cut.Find("#contract-end").Change("2027-03-31");
        await cut.Find("[data-contract-action] button.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-contract-link]")));
        var request = Assert.Single(contracts.Requests);
        Assert.Equal(("/api/suite/contract-drafts", "token-1", $"quotation-calculator:quote:{id}:contract", "en"), (request.Path, request.Token, request.Key, request.Language));
        Assert.Equal("Club room renovation", request.Body.GetProperty("title").GetString());
        Assert.StartsWith("Q-", request.Body.GetProperty("reference").GetString(), StringComparison.Ordinal);
        Assert.Equal(("2027-01-04", "2027-03-31"), (request.Body.GetProperty("startDate").GetString(), request.Body.GetProperty("endDate").GetString()));
        Assert.Equal(("Asunto Oy Koivurinne", "1234567-8"), (request.Body.GetProperty("partner").GetProperty("name").GetString(), request.Body.GetProperty("partner").GetProperty("businessId").GetString()));
        // Net (4 × 250.00 + 10 × 55.00) × 0.9 = 1 395.00 after the 10 % discount, in euros, once.
        Assert.Equal("""{"amount":"1395.00","currency":"EUR","period":"one_time"}""", request.Body.GetProperty("value").GetRawText());
        Assert.Equal($"https://quotes.example.test/quotes/{id}", request.Body.GetProperty("source").GetProperty("url").GetString());

        var stored = await StoredAsync(id);
        Assert.Equal(("contract:12", "https://contracts.example.test/contracts/12", s.Clock.GetUtcNow()), (stored.ContractRef, stored.ContractUrl, stored.ContractLinkedAt));

        var link = cut.Find("[data-contract-link] a");
        Assert.Equal(("https://contracts.example.test/contracts/12", "_blank", "noopener noreferrer"), (link.GetAttribute("href"), link.GetAttribute("target"), link.GetAttribute("rel")));
        Assert.Contains("(opens in a new tab)", link.TextContent, StringComparison.Ordinal);
        Assert.Contains("A contract draft was made in Contract Reminder on 15 Mar 2026.", cut.Find("[data-contract-link]").TextContent, StringComparison.Ordinal);
        Assert.Contains("Contract draft made in Contract Reminder.", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-contract-action]"));

        // Saving the quotation again keeps the link; a copy of it is a new quotation without one.
        var reopened = Open(id);
        reopened.Find("#title").Input("Club room renovation, phase 1");
        reopened.FindAll("button").Single(b => b.TextContent == "Save").Click();
        reopened.WaitForAssertion(() => Assert.Equal("Club room renovation, phase 1", reopened.Find("#title").GetAttribute("value")));
        Assert.Equal("https://contracts.example.test/contracts/12", (await StoredAsync(id)).ContractUrl);
        var copy = await s.Quotes.DuplicateAsync(id, null, "(copy)", Ct);
        Assert.Null((await StoredAsync(copy.Value)).ContractUrl);
    }

    [Fact]
    public async Task Unsaved_changes_are_saved_first()
    {
        var cut = Open(await SaveAsync(QuoteStatus.Accepted));
        cut.Find("#title").Input("Changed");
        var button = cut.Find("[data-contract-action] button.primary");
        Assert.True(button.HasAttribute("disabled"));
        Assert.Equal("contract-save-first", button.GetAttribute("aria-describedby"));
        Assert.Equal("Save the changes first", cut.Find("#contract-save-first").TextContent);
        Assert.Empty(contracts.Requests);
    }

    [Fact]
    public async Task When_contract_reminder_is_down_nothing_is_lost_and_trying_again_makes_one_draft()
    {
        var id = await SaveAsync(QuoteStatus.Accepted);
        var cut = Open(id);
        contracts.Unreachable = true;
        await cut.Find("[data-contract-action] button.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains("Contract Reminder is not reachable right now. Nothing was lost: try again in a moment.",
            cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Null((await StoredAsync(id)).ContractUrl);

        contracts.Unreachable = false;
        await cut.Find(".contract-note button").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-contract-link]")));
        Assert.Equal(2, contracts.Requests.Count);
        Assert.Single(contracts.Requests.Select(r => r.Key).Distinct());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "You may not add contracts in Contract Reminder. Ask your administrator.")]
    [InlineData(HttpStatusCode.NotFound, "This version of Contract Reminder does not take contract drafts from other apps.")]
    [InlineData(HttpStatusCode.MethodNotAllowed, "This version of Contract Reminder does not take contract drafts from other apps.")]
    [InlineData(HttpStatusCode.InternalServerError, "Contract Reminder is not reachable right now.")]
    [InlineData(HttpStatusCode.Found, "Contract Reminder is not reachable right now.")]
    // An access token without Contract Reminder in its audience means no role there.
    [InlineData(HttpStatusCode.Unauthorized, "You may not add contracts in Contract Reminder.")]
    public async Task Answers_of_contract_reminder_say_what_to_do(HttpStatusCode status, string message)
    {
        var id = await SaveAsync(QuoteStatus.Accepted);
        var cut = Open(id);
        contracts.Status = status;
        await cut.Find("[data-contract-action] button.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains(message, cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Null((await StoredAsync(id)).ContractUrl);
    }

    [Fact]
    public async Task A_refusal_shows_contract_reminder_s_own_explanation()
    {
        var cut = Open(await SaveAsync(QuoteStatus.Accepted));
        contracts.Status = HttpStatusCode.UnprocessableEntity;
        contracts.Message = "The Idempotency-Key was already used with another request. <b>A contract draft</b> was made from the first one.";
        await cut.Find("[data-contract-action] button.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains("Contract Reminder did not accept the contract draft.", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        // Plain text: the explanation is shown, never run as markup.
        Assert.Contains("&lt;b&gt;A contract draft&lt;/b&gt;", cut.Find(".contract-note").InnerHtml, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll(".contract-note button"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_draft_made_by_an_earlier_version_without_the_reference_is_found_again(bool sameDetails)
    {
        var id = await SaveAsync(QuoteStatus.Accepted);
        await using (var db = await s.DbFactory.CreateDbContextAsync(Ct))
        {
            await db.Customers.ExecuteUpdateAsync(u => u.SetProperty(c => c.SourceApp, "customer-management").SetProperty(c => c.SourceRef, "customer:12")
                .SetProperty(c => c.SourceTitle, "x").SetProperty(c => c.SourceUrl, "https://customers.example.test/customers/12"), Ct);
        }

        // Contract Reminder knows the partner's reference, so with it this is another request than the one that made the draft.
        contracts.Refuses = body => !sameDetails || body.GetProperty("partner").TryGetProperty("app", out _);
        var cut = Open(id);
        await cut.Find("[data-contract-action] button.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(sameDetails ? "[data-contract-link]" : ".contract-note")));
        Assert.Equal(2, contracts.Requests.Count);
        Assert.Single(contracts.Requests.Select(r => r.Key).Distinct());
        Assert.Equal("customer:12", contracts.Requests.First().Body.GetProperty("partner").GetProperty("id").GetString());
        Assert.False(contracts.Requests.Last().Body.GetProperty("partner").TryGetProperty("id", out _));
        Assert.All(contracts.Requests, r => Assert.Equal($"quote:{id}", r.Body.GetProperty("source").GetProperty("id").GetString()));
        Assert.Equal(sameDetails, (await StoredAsync(id)).ContractUrl is not null);
    }

    [Fact]
    public async Task An_answer_that_is_not_a_draft_links_nothing()
    {
        var id = await SaveAsync(QuoteStatus.Accepted);
        var cut = Open(id);
        contracts.Body = """{"contract":1,"draft":{"id":"contract:12","url":"javascript:alert(1)"}}""";
        await cut.Find("[data-contract-action] button.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains("Contract Reminder is not reachable right now.", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Null((await StoredAsync(id)).ContractUrl);
        Assert.DoesNotContain("javascript:", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_without_tokens_asks_to_sign_in_again()
    {
        var cut = Open(await SaveAsync(QuoteStatus.Accepted));
        tokens.Remove(session);
        await cut.Find("[data-contract-action] button.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains("Sign in again to make the contract draft. Nothing was lost.", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.StartsWith("/auth/oidc/login?next=", cut.Find(".contract-note a").GetAttribute("href"), StringComparison.Ordinal);
        Assert.Empty(contracts.Requests);
    }

    [Fact]
    public async Task An_end_before_the_start_is_refused_here()
    {
        var cut = Open(await SaveAsync(QuoteStatus.Accepted));
        cut.Find("#contract-start").Change("2027-03-01");
        cut.Find("#contract-end").Change("2027-02-28");
        await cut.Find("[data-contract-action] button.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains("Choose the start date, and an end date that is not before it.", cut.Find(".contract-note").TextContent, StringComparison.Ordinal));
        Assert.Empty(contracts.Requests);
    }

    [Fact]
    public async Task Without_the_setting_there_is_no_action_but_a_link_stays()
    {
        await using var alone = new BunitContext();
        using var handler = new FakeContractReminder();
        alone.AddAuthorization().SetAuthorized("Aino");
        Configure(alone, s, handler, enabled: false);
        var accepted = await SaveAsync(QuoteStatus.Accepted);
        var linked = await SaveAsync(QuoteStatus.Accepted, withCustomer: false);
        await using (var db = await s.DbFactory.CreateDbContextAsync(Ct))
        {
            await db.Quotations.Where(q => q.Id == linked).ExecuteUpdateAsync(u => u
                .SetProperty(q => q.ContractRef, "contract:3")
                .SetProperty(q => q.ContractUrl, "https://contracts.example.test/contracts/3")
                .SetProperty(q => q.ContractLinkedAt, s.Clock.GetUtcNow()), Ct);
        }

        var plain = alone.Render<QuoteEditor>(p => p.Add(x => x.Id, accepted));
        plain.WaitForElement("#l0-desc");
        Assert.Empty(plain.FindAll(".contract-card"));

        var withLink = alone.Render<QuoteEditor>(p => p.Add(x => x.Id, linked));
        withLink.WaitForElement("#l0-desc");
        Assert.Equal("https://contracts.example.test/contracts/3", withLink.Find("[data-contract-link] a").GetAttribute("href"));
        Assert.Empty(handler.Requests);
    }
}
