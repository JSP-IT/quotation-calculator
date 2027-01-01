using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

/// <summary>The expected income of the quotations for Cashflow Planner: which quotations, when, and how much.</summary>
public sealed class SuiteCashflowItemsTests
{
    private const string Url = "https://quotes.example.com";

    /// <summary>Monday 7 December 2026 in Helsinki.</summary>
    private static readonly DateOnly Today = new(2026, 12, 7);

    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2027, 12, 31);
    private static readonly TimeZoneInfo Helsinki = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CashflowQuote Quote(int id, QuoteStatus status, DateOnly validUntil, DateTimeOffset? acceptedAt = null, string terms = "",
        decimal total = 1240m, decimal vat = 240m, string currency = "EUR", string title = "Office renovation", string? customer = "Harbor Oy",
        bool contractDraft = false) =>
        new(id, $"Q-2026-{id:0000}", title, customer, status, validUntil.AddDays(-30), validUntil, acceptedAt, currency, terms, total, vat, contractDraft);

    private static List<CashflowItem> Items(IEnumerable<CashflowQuote> quotes, DateOnly? from = null, DateOnly? to = null, DateOnly? today = null,
        string language = "en") =>
        SuiteCashflow.Items(quotes, from ?? From, to ?? To, today ?? Today, Helsinki, "EUR", language, Url);

    [Fact]
    public void Sent_quotations_that_have_not_expired_and_accepted_ones_are_income_on_their_payment_dates()
    {
        var quotes = new[]
        {
            // Sent: from the last day of the validity, with the default term of 14 days.
            Quote(1, QuoteStatus.Sent, Today.AddDays(10)),
            // Accepted at 00:30 on 7 December in Helsinki (22:30 UTC the day before), with 30 days in the terms.
            Quote(2, QuoteStatus.Accepted, Today.AddDays(20), new DateTimeOffset(2026, 12, 6, 22, 30, 0, TimeSpan.Zero), "Payment term 30 days net."),
            // Accepted before the time of a status change was stored: from the issue date, 20 November.
            Quote(3, QuoteStatus.Accepted, new DateOnly(2026, 12, 20), customer: null),
            Quote(4, QuoteStatus.Draft, Today.AddDays(10)),
            Quote(5, QuoteStatus.Rejected, Today.AddDays(10)),
            // Expired yesterday; another one is valid until the end of today.
            Quote(6, QuoteStatus.Sent, Today.AddDays(-1)),
            Quote(7, QuoteStatus.Sent, Today),
            // Another currency than the app's, and nothing to pay.
            Quote(8, QuoteStatus.Accepted, Today, new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), currency: "USD"),
            Quote(9, QuoteStatus.Accepted, Today, new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), total: 0m, vat: 0m),
        };

        var items = Items(quotes);
        Assert.Equal(["quote:3", "quote:7", "quote:1", "quote:2"], items.Select(i => i.Id));
        Assert.Equal(["2026-12-04", "2026-12-21", "2026-12-31", "2027-01-06"], items.Select(i => i.Date));
        Assert.All(items, i =>
        {
            Assert.Equal(i.Id, i.Source);
            Assert.Equal("in", i.Direction);
            Assert.Equal(("1240.00", "240.00"), (i.Amount, i.Vat!));
            Assert.Matches("^[A-Za-z0-9_.:-]{1,80}$", i.Id);
        });

        var accepted = items[3];
        Assert.Equal(("Quotation Q-2026-0002 Office renovation", "Harbor Oy", "accepted", (int?)100, $"{Url}/quotes/2"),
            (accepted.Title, accepted.Counterparty, accepted.Status, accepted.Probability, accepted.Url));

        // The person sets the win probability of a sent quotation in Cashflow Planner.
        Assert.Equal(("sent", (int?)null), (items[2].Status, items[2].Probability));
        Assert.Equal(string.Empty, items[0].Counterparty);
        Assert.Equal("Tarjous Q-2026-0002 Office renovation", Items(quotes, language: "fi")[3].Title);
    }

    [Fact]
    public void A_quotation_with_a_contract_draft_in_Contract_Reminder_is_left_out_and_the_others_keep_their_items()
    {
        var acceptedAt = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
        var withoutDraft = new[]
        {
            Quote(1, QuoteStatus.Sent, Today.AddDays(10)),
            Quote(2, QuoteStatus.Accepted, Today.AddDays(20), acceptedAt),
            Quote(3, QuoteStatus.Accepted, Today.AddDays(20), acceptedAt.AddDays(1), "Net 30"),
        };
        var before = Items(withoutDraft);
        Assert.Equal(["quote:2", "quote:1", "quote:3"], before.Select(i => i.Id));

        // A contract draft is made of the accepted quotation 2: Contract Reminder answers for its payments from then on.
        var drafted = withoutDraft.Select(q => q.Id == 2 ? q with { HasContractDraft = true } : q).ToList();
        var after = Items(drafted);
        Assert.Equal(["quote:1", "quote:3"], after.Select(i => i.Id));
        Assert.Equal(before.Where(i => i.Id != "quote:2"), after);
        Assert.False(SuiteCashflow.Counts(drafted[1], Today, "EUR"));
        Assert.True(SuiteCashflow.Counts(drafted[0], Today, "EUR"));

        // The link stays when the status is changed back to sent: the draft is still in Contract Reminder.
        Assert.Empty(Items([Quote(4, QuoteStatus.Sent, Today.AddDays(10), contractDraft: true)]));
        Assert.Empty(Items([Quote(5, QuoteStatus.Accepted, Today, acceptedAt, contractDraft: true)], language: "fi"));
    }

    [Fact]
    public void Both_days_of_the_range_are_included()
    {
        // Valid until 17 December: expected on 31 December.
        var quotes = new[] { Quote(1, QuoteStatus.Sent, Today.AddDays(10)) };
        var day = new DateOnly(2026, 12, 31);
        Assert.Single(Items(quotes, day, day));
        Assert.Single(Items(quotes, day.AddDays(-731), day));
        Assert.Single(Items(quotes, day, day.AddDays(731)));
        Assert.Empty(Items(quotes, day.AddDays(1), day.AddDays(30)));
        Assert.Empty(Items(quotes, day.AddDays(-30), day.AddDays(-1)));
    }

    [Fact]
    public void Amounts_and_vat_are_rounded_to_the_cent_halves_away_from_zero()
    {
        var quotes = new[]
        {
            // A currency with three decimals.
            Quote(1, QuoteStatus.Sent, Today, total: 1240.005m, vat: 240.004m),
            Quote(2, QuoteStatus.Sent, Today.AddDays(1), total: 99.994m, vat: 19.995m),
            // A currency without decimals.
            Quote(3, QuoteStatus.Sent, Today.AddDays(2), total: 125500m, vat: 25500m),
            // Less than half a cent is nothing to pay.
            Quote(4, QuoteStatus.Sent, Today.AddDays(3), total: 0.004m, vat: 0m),
            // No VAT at all.
            Quote(5, QuoteStatus.Sent, Today.AddDays(4), total: 980m, vat: 0m),
        };

        var items = Items(quotes);
        Assert.Equal([("1240.01", "240.00"), ("99.99", "20.00"), ("125500.00", "25500.00"), ("980.00", "0.00")],
            items.Select(i => (i.Amount, i.Vat!)));
        Assert.All(items, i => Assert.Matches(@"^\d+\.\d{2}$", i.Amount));
    }

    [Fact]
    public void An_item_keeps_its_id_when_the_range_the_language_the_day_the_status_or_the_terms_change()
    {
        var sent = Quote(2, QuoteStatus.Sent, Today.AddDays(5));
        var first = Assert.Single(Items([sent]));
        Assert.Equal(first, Assert.Single(Items([sent])));
        Assert.Equal(first.Id, Assert.Single(Items([sent], language: "fi")).Id);
        Assert.Equal(first, Assert.Single(Items([sent], today: Today.AddDays(3))));
        Assert.Equal(first, Assert.Single(Items([sent], new DateOnly(2026, 12, 20), new DateOnly(2027, 1, 31))));

        // Accepted with a longer term: another date, the same id and source.
        var accepted = sent with { Status = QuoteStatus.Accepted, StatusChangedAt = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero), Terms = "Net 30" };
        var later = Assert.Single(Items([accepted]));
        Assert.Equal((first.Id, first.Source, "2027-01-08", "accepted"), (later.Id, later.Source, later.Date, later.Status));
    }

    [Fact]
    public void At_most_two_thousand_items_sorted_by_date_with_the_nearest_kept()
    {
        var quotes = Enumerable.Range(1, 2100).Select(i => Quote(i, QuoteStatus.Sent, Today.AddDays((i * 7) % 100))).ToList();
        var items = Items(quotes);
        Assert.Equal(SuiteCashflow.MaxItems, items.Count);
        var expected = quotes.OrderBy(q => q.ValidUntil).ThenBy(q => q.Id).Take(SuiteCashflow.MaxItems).Select(q => $"quote:{q.Id}");
        Assert.Equal(expected, items.Select(i => i.Id));
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct().Count());
    }

    [Fact]
    public void Titles_and_counterparties_are_at_most_160_characters()
    {
        var item = Assert.Single(Items([Quote(1, QuoteStatus.Sent, Today, title: new string('t', 200), customer: new string('c', 300))]));
        Assert.InRange(item.Title.Length, 1, SuiteCashflow.MaxTitle);
        Assert.Equal(SuiteCashflow.MaxCounterparty, item.Counterparty.Length);
        Assert.EndsWith("…", item.Counterparty, StringComparison.Ordinal);
    }

    [Fact]
    public void The_payment_date_counts_from_the_acceptance_day_in_the_apps_time_zone()
    {
        // 22:30 UTC on 6 December is already 7 December in Helsinki.
        var quote = Quote(1, QuoteStatus.Accepted, Today, new DateTimeOffset(2026, 12, 6, 22, 30, 0, TimeSpan.Zero));
        Assert.Equal(new DateOnly(2026, 12, 21), SuiteCashflow.ExpectedDate(quote, Helsinki));
        Assert.Equal(new DateOnly(2026, 12, 20), SuiteCashflow.ExpectedDate(quote, TimeZoneInfo.Utc));

        // A sent quotation from the end of its validity, whatever its issue date.
        Assert.Equal(new DateOnly(2027, 1, 14), SuiteCashflow.ExpectedDate(Quote(2, QuoteStatus.Sent, new DateOnly(2026, 12, 31)), Helsinki));
        Assert.Equal(new DateOnly(2027, 1, 7), SuiteCashflow.ExpectedDate(Quote(3, QuoteStatus.Sent, new DateOnly(2026, 12, 31), terms: "Maksuehto 7 pv netto"), Helsinki));

        // Nothing beyond the calendar.
        Assert.Null(SuiteCashflow.ExpectedDate(Quote(4, QuoteStatus.Sent, DateOnly.MaxValue.AddDays(-3)), Helsinki));
    }

    [Theory]
    [InlineData("Payment term 14 days net. Prices exclude VAT unless otherwise stated.", 14)]
    [InlineData("Maksuehto 14 päivää netto. Hinnat ilman arvonlisäveroa, ellei toisin mainita.", 14)]
    [InlineData("30 days net", 30)]
    [InlineData("14 pv netto", 14)]
    [InlineData("Net 45", 45)]
    [InlineData("netto 10 pv", 10)]
    [InlineData("Terms of payment: 21 days", 21)]
    [InlineData("Maksuaika 7 pv.", 7)]
    [InlineData("PAYMENT TERM 60 DAYS", 60)]
    [InlineData("Toimitus kahden viikon kuluessa. Maksuehto 21 päivää netto.", 21)]
    [InlineData("Payment term 0 days net", 0)]
    [InlineData("Delivery within 3–4 weeks of order confirmation.", null)]
    [InlineData("Valid for 30 days.", null)]
    [InlineData("Payment term 400 days net", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_payment_term_is_read_from_the_terms(string? terms, int? days) =>
        Assert.Equal(days, SuiteCashflow.PaymentTermDays(terms));

    [Theory]
    [InlineData("2027-01-01", "2027-12-31", true)]
    [InlineData("2027-01-01", "2027-01-01", true)]
    [InlineData("2027-01-01", "2029-01-01", true)]
    [InlineData("2027-01-01", "2029-01-02", false)]
    [InlineData("2027-12-31", "2027-01-01", false)]
    [InlineData(null, "2027-12-31", false)]
    [InlineData("2027-01-01", null, false)]
    [InlineData("", "", false)]
    [InlineData("2027-1-01", "2027-12-31", false)]
    [InlineData("01.01.2027", "2027-12-31", false)]
    [InlineData("2027-02-30", "2027-03-31", false)]
    public void The_range_is_two_days_at_most_731_days_apart(string? from, string? to, bool valid) =>
        Assert.Equal(valid, SuiteCashflow.TryGetRange(from, to, out _, out _));

    [Fact]
    public async Task The_amounts_come_from_the_rows_of_every_users_sent_and_accepted_quotations()
    {
        await using var s = new TestServices();
        var anna = (await s.Users.CreateAsync(new UserInput("anna@example.com", "Anna", UserRole.User, "a long enough password"), Ct)).Value!;
        var ben = (await s.Users.CreateAsync(new UserInput("ben@example.com", "Ben", UserRole.Admin, "a long enough password"), Ct)).Value!;

        async Task<int> SaveAsync(AppUser user, QuoteStatus status, Action<Quotation>? change = null)
        {
            var quote = TestServices.SampleQuote();
            quote.Status = status;
            change?.Invoke(quote);
            var saved = await s.Quotes.SaveAsync(quote, user.Id, Ct);
            Assert.True(saved.Succeeded);
            return saved.Value;
        }

        // Today is 15 March 2026 (UTC). The sample is valid until 14 April and has no payment term in its terms.
        var sent = await SaveAsync(anna, QuoteStatus.Sent);
        var accepted = await SaveAsync(ben, QuoteStatus.Accepted, q => q.Terms = "Maksuehto 30 päivää netto.");
        await SaveAsync(anna, QuoteStatus.Draft);
        await SaveAsync(anna, QuoteStatus.Rejected);
        await SaveAsync(anna, QuoteStatus.Sent, q =>
        {
            q.IssueDate = new DateOnly(2026, 2, 1);
            q.ValidUntil = new DateOnly(2026, 3, 14);
        });
        await SaveAsync(ben, QuoteStatus.Accepted, q => q.CurrencyCode = "USD");

        // The totals stored for the lists do not count: the rows do.
        await using (var db = await s.DbFactory.CreateDbContextAsync(Ct))
        {
            await db.Quotations.ExecuteUpdateAsync(u => u.SetProperty(q => q.TotalIncludingVat, 1m).SetProperty(q => q.NetTotal, 1m), Ct);
        }

        var today = s.Quotes.Today;
        var from = new DateOnly(2026, 1, 1);
        var to = new DateOnly(2026, 12, 31);
        var quotes = await SuiteCashflow.QuotesAsync(s.DbFactory, from, to, today, TimeZoneInfo.Utc, "EUR", Ct);
        var items = SuiteCashflow.Items(quotes, from, to, today, TimeZoneInfo.Utc, "EUR", "en", Url);

        // 4 × 250.00 + 10 × 55.00 = 1 550.00, less 10 % = 1 395.00, VAT 24 % 334.80.
        Assert.Equal([($"quote:{accepted}", "2026-04-14", "accepted"), ($"quote:{sent}", "2026-04-28", "sent")],
            items.Select(i => (i.Id, i.Date, i.Status)));
        Assert.All(items, i => Assert.Equal(("1729.80", "334.80"), (i.Amount, i.Vat!)));

        // Quotations whose payment is outside the range are not read.
        Assert.Empty(await SuiteCashflow.QuotesAsync(s.DbFactory, from, new DateOnly(2026, 4, 13), today, TimeZoneInfo.Utc, "EUR", Ct));
        Assert.Equal([accepted], (await SuiteCashflow.QuotesAsync(s.DbFactory, from, new DateOnly(2026, 4, 14), today, TimeZoneInfo.Utc, "EUR", Ct)).Select(q => q.Id));
    }

    [Fact]
    public async Task An_accepted_quotation_linked_to_a_contract_draft_is_left_out_of_the_stored_quotations()
    {
        await using var s = new TestServices();
        var anna = (await s.Users.CreateAsync(new UserInput("anna@example.com", "Anna", UserRole.User, "a long enough password"), Ct)).Value!;

        async Task<int> SaveAsync(QuoteStatus status)
        {
            var quote = TestServices.SampleQuote();
            quote.Status = status;
            var saved = await s.Quotes.SaveAsync(quote, anna.Id, Ct);
            Assert.True(saved.Succeeded);
            return saved.Value;
        }

        var sent = await SaveAsync(QuoteStatus.Sent);
        var accepted = await SaveAsync(QuoteStatus.Accepted);
        var drafted = await SaveAsync(QuoteStatus.Accepted);
        var today = s.Quotes.Today;
        var from = new DateOnly(2026, 1, 1);
        var to = new DateOnly(2026, 12, 31);

        async Task<List<CashflowItem>> ItemsAsync() =>
            SuiteCashflow.Items(await SuiteCashflow.QuotesAsync(s.DbFactory, from, to, today, TimeZoneInfo.Utc, "EUR", Ct), from, to, today,
                TimeZoneInfo.Utc, "EUR", "en", Url);

        // Without a draft link every one of them is income.
        var before = await ItemsAsync();
        Assert.Equal([$"quote:{accepted}", $"quote:{drafted}", $"quote:{sent}"], before.Select(i => i.Id));

        // An invoice or a project of it changes nothing here: Invoicing tells how much of the quotation its invoices cover.
        await using (var db = await s.DbFactory.CreateDbContextAsync(Ct))
        {
            db.QuoteLinks.Add(new QuoteLink { QuotationId = accepted, App = "invoicing", Ref = "invoice:31", Title = "x", Url = "https://invoices.example.test/31" });
            db.QuoteLinks.Add(new QuoteLink { QuotationId = accepted, App = "project-management", Ref = "project:5", Title = "x", Url = "https://projects.example.test/5" });
            db.QuoteLinks.Add(new QuoteLink { QuotationId = accepted, App = "timesheet", Ref = "timesheet-project:8", Title = "x", Url = "https://timesheet.example.test/8", ProjectRef = "project:5" });
            await db.SaveChangesAsync(Ct);
        }

        Assert.Equal(before, await ItemsAsync());

        // "Create a contract draft" stores the draft's link in the quotation, as ContractReminderDrafts does.
        await using (var db = await s.DbFactory.CreateDbContextAsync(Ct))
        {
            await db.Quotations.Where(q => q.Id == drafted).ExecuteUpdateAsync(u => u
                .SetProperty(q => q.ContractRef, "contract:12")
                .SetProperty(q => q.ContractUrl, "https://contracts.example.test/contracts/12")
                .SetProperty(q => q.ContractLinkedAt, s.Clock.GetUtcNow()), Ct);
        }

        // Its rows are not even read.
        var quotes = await SuiteCashflow.QuotesAsync(s.DbFactory, from, to, today, TimeZoneInfo.Utc, "EUR", Ct);
        Assert.Equal([sent, accepted], quotes.Select(q => q.Id).Order());
        Assert.All(quotes, q => Assert.False(q.HasContractDraft));

        // The others keep their items, ids and all.
        var after = await ItemsAsync();
        Assert.Equal([$"quote:{accepted}", $"quote:{sent}"], after.Select(i => i.Id));
        Assert.Equal(before.Where(i => i.Id != $"quote:{drafted}"), after);
    }
}

/// <summary>The cash flow endpoint on the running application with single sign-on and the sample data.</summary>
public sealed class SuiteCashflowEndpointTests(SsoOnlyFixture fixture) : IClassFixture<SsoOnlyFixture>
{
    private readonly AppFactory app = fixture.App;
    private readonly FakeOidcProvider provider = fixture.Provider;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private string Token(string subject, string role = "user") => provider.Sign(FakeOidcProvider.Person(subject, subject + "@example.com", role));

    private async Task<HttpResponseMessage> GetAsync(string? token, string query, string? language = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(SuiteCashflow.Path + query, UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (language is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Language", language);
        }

        return await app.Client().SendAsync(request, Ct);
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    [Fact]
    public async Task The_cash_flow_needs_a_valid_token_and_access_to_the_app()
    {
        const string Query = "?from=2027-01-01&to=2027-12-31";
        var missing = await GetAsync(null, Query);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal("Bearer", missing.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal("no-store", missing.Headers.CacheControl!.ToString());
        Assert.Equal("unauthenticated", (await BodyAsync(missing)).GetProperty("error").GetString());

        var invalid = await GetAsync(provider.SignWithBadSignature(FakeOidcProvider.Person("cash-admin", "cash-admin@example.com", "admin")), Query);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        Assert.Contains("invalid_token", invalid.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        Assert.Equal("invalid_token", (await BodyAsync(invalid)).GetProperty("error").GetString());

        var noRole = await GetAsync(Token("cash-none", "viewer"), Query);
        Assert.Equal(HttpStatusCode.Forbidden, noRole.StatusCode);
        Assert.Equal("forbidden", (await BodyAsync(noRole)).GetProperty("error").GetString());

        // A deactivated user stays out.
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(Token("cash-leaver"), Query)).StatusCode);
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        var leaver = (await users.ListAsync(Ct)).Single(u => u.OidcSubject == "cash-leaver");
        Assert.True((await users.SetActiveAsync(leaver.Id, false, Ct)).Succeeded);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(Token("cash-leaver"), Query)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?from=2027-01-01")]
    [InlineData("?to=2027-12-31")]
    [InlineData("?from=2027-1-01&to=2027-12-31")]
    [InlineData("?from=2027-01-01&to=31.12.2027")]
    [InlineData("?from=2027-12-31&to=2027-01-01")]
    [InlineData("?from=2027-01-01&to=2029-01-02")]
    [InlineData("?from=next-month&to=2027-12-31")]
    public async Task A_bad_range_gives_400_invalid_range(string query)
    {
        var response = await GetAsync(Token("cash-admin", "admin"), query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await BodyAsync(response);
        Assert.Equal(("invalid_range", SuiteCashflow.RangeProblem), (body.GetProperty("error").GetString(), body.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task The_sent_and_the_accepted_sample_quotations_are_expected_income_for_both_roles_in_both_languages()
    {
        using var scope = app.Services.CreateScope();
        var quotes = scope.ServiceProvider.GetRequiredService<QuoteService>();
        var today = quotes.Today;
        var sent = (await quotes.ListAsync(status: QuoteStatus.Sent, ct: Ct)).Single();
        var accepted = (await quotes.ListAsync(status: QuoteStatus.Accepted, ct: Ct)).Single();

        // The sample terms say "Payment term 14 days net".
        var sentDate = sent.ValidUntil.AddDays(14);
        var acceptedDate = (accepted.StatusChangedAt is { } at ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local).DateTime) : accepted.IssueDate)
            .AddDays(14);
        var acceptedTotals = PricingEngine.Calculate(QuoteMapper.ToInput((await quotes.GetAsync(accepted.Id, Ct))!));
        var query = $"?from={Iso(today.AddDays(-60))}&to={Iso(today.AddDays(60))}";

        var response = await GetAsync(Token("cash-admin", "admin"), query, "en-GB,en;q=0.8");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await BodyAsync(response);
        Assert.Equal((1, "quotation-calculator", "EUR"),
            (body.GetProperty("contract").GetInt32(), body.GetProperty("app").GetString(), body.GetProperty("currency").GetString()));

        // The draft never appears.
        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([$"quote:{accepted.Id}", $"quote:{sent.Id}"], items.Select(i => i.GetProperty("id").GetString()));

        var first = items[0];
        Assert.Equal(($"quote:{accepted.Id}", "in", Iso(acceptedDate), "accepted", 100),
            (first.GetProperty("source").GetString(), first.GetProperty("direction").GetString(), first.GetProperty("date").GetString(),
                first.GetProperty("status").GetString(), first.GetProperty("probability").GetInt32()));
        Assert.Equal((acceptedTotals.TotalIncludingVat.ToString("0.00", CultureInfo.InvariantCulture), acceptedTotals.VatTotal.ToString("0.00", CultureInfo.InvariantCulture)),
            (first.GetProperty("amount").GetString(), first.GetProperty("vat").GetString()));
        Assert.Equal(accepted.CustomerName, first.GetProperty("counterparty").GetString());

        // The sample "Meeting room renovation": 5 271.12 excl. VAT and 1 344.14 VAT.
        var second = items[1];
        Assert.Equal((Iso(sentDate), "6615.26", "1344.14", "sent", JsonValueKind.Null),
            (second.GetProperty("date").GetString(), second.GetProperty("amount").GetString(), second.GetProperty("vat").GetString(),
                second.GetProperty("status").GetString(), second.GetProperty("probability").ValueKind));
        Assert.Equal(($"Quotation {sent.Number} Meeting room renovation", "Harbor Logistics Ltd", $"{FakeOidcProvider.PublicUrl}/quotes/{sent.Id}"),
            (second.GetProperty("title").GetString(), second.GetProperty("counterparty").GetString(), second.GetProperty("url").GetString()));

        var fi = await BodyAsync(await GetAsync(Token("cash-admin", "admin"), query, "fi"));
        Assert.Equal($"Tarjous {sent.Number} Meeting room renovation", fi.GetProperty("items")[1].GetProperty("title").GetString());

        // Every user sees every quotation with its amounts, so a user gets the same items.
        var user = await BodyAsync(await GetAsync(Token("cash-user"), query, "en"));
        Assert.Equal(body.GetProperty("items").GetRawText(), user.GetProperty("items").GetRawText());

        // Only the payments inside the range.
        var after = await BodyAsync(await GetAsync(Token("cash-admin", "admin"), $"?from={Iso(sentDate.AddDays(1))}&to={Iso(sentDate.AddDays(731))}"));
        Assert.Empty(after.GetProperty("items").EnumerateArray());
        var onlySent = await BodyAsync(await GetAsync(Token("cash-admin", "admin"), $"?from={Iso(sentDate)}&to={Iso(sentDate)}"));
        Assert.Equal([$"quote:{sent.Id}"], onlySent.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()));
    }
}
