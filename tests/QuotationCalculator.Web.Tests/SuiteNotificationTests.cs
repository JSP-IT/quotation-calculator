using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

/// <summary>The notifications of the suite dashboard's bell: the person's sent quotations that are about to expire.</summary>
public sealed class SuiteNotificationItemsTests
{
    private const string Url = "https://quotes.example.com";

    /// <summary>Monday 7 December 2026, 12:00 in Helsinki (UTC+2).</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 12, 7);
    private static readonly TimeZoneInfo Helsinki = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SentQuote Quote(int id, DateOnly validUntil, DateTimeOffset? sentAt = null, string title = "Office chairs", string? customer = "Harbor Oy") =>
        new(id, $"Q-2026-{id:0000}", title, customer, validUntil, sentAt ?? Now.AddDays(-20));

    private static List<NotificationItem> Items(IEnumerable<SentQuote> quotes, DateTimeOffset? since = null, DateTimeOffset? now = null, string language = "en") =>
        SuiteNotifications.Items(quotes, since ?? Now.AddDays(-30), now ?? Now, Helsinki, language, Url);

    [Fact]
    public void A_sent_quotation_is_expiring_from_the_start_of_the_seventh_day_before_its_validity_ends()
    {
        var quotes = new[]
        {
            Quote(1, Today),
            Quote(2, Today.AddDays(7)),
            Quote(3, Today.AddDays(8)),
            Quote(4, Today.AddDays(-1)),
            // Sent with a short validity: from the moment it was sent.
            Quote(5, Today.AddDays(3), sentAt: Now.AddHours(-1), customer: null),
        };

        var items = Items(quotes);
        Assert.Equal(["quote:5:expiring", "quote:2:expiring", "quote:1:expiring"], items.Select(i => i.Id));
        Assert.Equal(["2026-12-07T11:00:00+02:00", "2026-12-07T00:00:00+02:00", "2026-11-30T00:00:00+02:00"], items.Select(i => i.Time));
        Assert.All(items, i => Assert.Equal((SuiteNotifications.QuoteExpiring, "warning"), (i.Kind, i.Severity)));
        Assert.Equal("Quotation valid until 14 Dec 2026: Q-2026-0002 Office chairs", items[1].Title);
        Assert.Equal(("Harbor Oy", (string?)null), (items[1].Detail, items[0].Detail));
        Assert.Equal($"{Url}/quotes/2", items[1].Url);
        Assert.Equal("Tarjous voimassa 14.12.2026 asti: Q-2026-0002 Office chairs", Items(quotes, language: "fi")[1].Title);
    }

    [Fact]
    public void The_time_stays_while_nothing_changes_and_nothing_is_before_since_or_in_the_future()
    {
        var quotes = new[] { Quote(2, Today.AddDays(7)) };
        var first = Assert.Single(Items(quotes));

        // The same id and time every day until the validity has ended; then the notification is gone.
        for (var days = 1; days <= 7; days++)
        {
            Assert.Equal(first, Assert.Single(Items(quotes, now: Now.AddDays(days))));
        }

        Assert.Empty(Items(quotes, now: Now.AddDays(8)));

        // Only from since on: the time is 7 December 00:00 in Helsinki, 6 December 22:00 UTC.
        Assert.Single(Items(quotes, since: new DateTimeOffset(2026, 12, 6, 22, 0, 0, TimeSpan.Zero)));
        Assert.Empty(Items(quotes, since: new DateTimeOffset(2026, 12, 6, 22, 0, 1, TimeSpan.Zero)));
        Assert.Empty(Items(quotes, since: Now.AddDays(1)));

        // Never ahead of now: a minute before midnight in Helsinki the quotation is not yet in the window.
        Assert.Empty(Items(quotes, now: new DateTimeOffset(2026, 12, 6, 21, 59, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void A_validity_that_is_extended_and_ends_again_gives_a_later_time()
    {
        var extended = new[] { Quote(2, Today.AddDays(17)) };
        Assert.Empty(Items(extended));

        var again = Assert.Single(Items(extended, now: Now.AddDays(10)));
        Assert.Equal(("quote:2:expiring", "2026-12-17T00:00:00+02:00"), (again.Id, again.Time));
    }

    [Fact]
    public void At_most_a_hundred_items_newest_first_with_short_texts()
    {
        var quotes = Enumerable.Range(1, 120).Select(i => Quote(i, Today.AddDays(i % 8), sentAt: Now.AddMinutes(-i), title: new string('t', 200),
            customer: new string('c', 300)));

        var items = Items(quotes);
        Assert.Equal(SuiteNotifications.MaxItems, items.Count);
        Assert.Equal(items.OrderByDescending(i => DateTimeOffset.Parse(i.Time, CultureInfo.InvariantCulture)).ThenBy(i => i.Id, StringComparer.Ordinal), items);
        Assert.Equal("quote:1:expiring", items[0].Id);
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct().Count());
        Assert.All(items, i =>
        {
            Assert.Matches("^[a-z0-9_.:-]{1,80}$", i.Id);
            Assert.InRange(i.Title.Length, 1, 160);
            Assert.InRange(i.Detail!.Length, 1, 200);
        });
    }

    [Fact]
    public void Every_kind_has_a_label_in_both_languages()
    {
        Assert.Equal([new NotificationKind("quote_expiring", "Your quotations about to expire")], SuiteNotifications.KindList("en"));
        Assert.Equal("Pian vanhenevat tarjouksesi", Assert.Single(SuiteNotifications.KindList("fi")).Label);
        foreach (var language in Localizer.Languages)
        {
            var kinds = SuiteNotifications.KindList(language);
            Assert.Equal(SuiteNotifications.Kinds, kinds.Select(k => k.Id));
            Assert.All(kinds, k => Assert.InRange(k.Label.Length, 1, 80));
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("2026-12-01T08:00:00Z", true)]
    [InlineData("2026-12-01T08:00:00.123+02:00", true)]
    [InlineData("2026-12-01t08:00:00z", true)]
    [InlineData("2026-12-01", false)]
    [InlineData("2026-12-01T08:00:00", false)]
    [InlineData("2026-12-01T08:00:00+0200", false)]
    [InlineData("1.12.2026 08:00", false)]
    [InlineData("2026-13-01T08:00:00Z", false)]
    [InlineData("yesterday", false)]
    public void Since_is_an_rfc_3339_time(string? since, bool valid)
    {
        Assert.Equal(valid, SuiteNotifications.TryGetSince(since, Now, out var from));
        if (valid && string.IsNullOrEmpty(since))
        {
            Assert.Equal(Now.AddDays(-30), from);
        }
    }

    [Fact]
    public void Since_is_read_as_an_instant()
    {
        Assert.True(SuiteNotifications.TryGetSince("2026-12-01T10:00:00+02:00", Now, out var from));
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), from);
    }

    [Fact]
    public async Task Only_the_sent_quotations_that_the_person_made_count()
    {
        await using var s = new TestServices();
        var anna = (await s.Users.CreateAsync(new UserInput("anna@example.com", "Anna", UserRole.User, "a long enough password"), Ct)).Value!;
        var ben = (await s.Users.CreateAsync(new UserInput("ben@example.com", "Ben", UserRole.User, "a long enough password"), Ct)).Value!;

        async Task<int> SaveAsync(AppUser user, QuoteStatus status, string title)
        {
            var quote = TestServices.SampleQuote(title);
            quote.Status = status;
            var saved = await s.Quotes.SaveAsync(quote, user.Id, Ct);
            Assert.True(saved.Succeeded);
            return saved.Value;
        }

        var sent = await SaveAsync(anna, QuoteStatus.Sent, "Kitchen renovation");
        await SaveAsync(anna, QuoteStatus.Draft, "Bathroom renovation");
        await SaveAsync(anna, QuoteStatus.Accepted, "Sauna renovation");
        await SaveAsync(ben, QuoteStatus.Sent, "Garage renovation");

        var quote = Assert.Single(await SuiteNotifications.SentQuotesAsync(s.DbFactory, anna.Id, Ct));
        Assert.Equal((sent, "Kitchen renovation", new DateOnly(2026, 4, 14), (string?)null), (quote.Id, quote.Title, quote.ValidUntil, quote.CustomerName));
        Assert.Equal(s.Clock.GetUtcNow(), quote.SentAt);

        // The validity ends on 14 April: the notification starts on 7 April, in the app's time zone (UTC here).
        s.Clock.Now = new DateTimeOffset(2026, 4, 7, 6, 0, 0, TimeSpan.Zero);
        var now = s.Clock.GetUtcNow();
        var item = Assert.Single(SuiteNotifications.Items(await SuiteNotifications.SentQuotesAsync(s.DbFactory, anna.Id, Ct), now.AddDays(-30), now,
            s.Clock.LocalTimeZone, "en", "https://quotes.example.com"));
        Assert.Equal(($"quote:{sent}:expiring", "2026-04-07T00:00:00+00:00"), (item.Id, item.Time));
    }
}

/// <summary>The notifications endpoint on the running application with single sign-on.</summary>
public sealed class SuiteNotificationEndpointTests(SsoOnlyFixture fixture) : IClassFixture<SsoOnlyFixture>
{
    private readonly AppFactory app = fixture.App;
    private readonly FakeOidcProvider provider = fixture.Provider;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Token(string subject, string role = "user") => provider.Sign(FakeOidcProvider.Person(subject, subject + "@example.com", role));

    private async Task<HttpResponseMessage> GetAsync(string? token, string query = "", string? language = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(SuiteNotifications.Path + query, UriKind.Relative));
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
    public async Task The_notifications_need_a_valid_token_access_to_the_app_and_a_valid_since()
    {
        var missing = await GetAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal("Bearer", missing.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal("no-store", missing.Headers.CacheControl!.ToString());
        Assert.Equal("unauthenticated", (await BodyAsync(missing)).GetProperty("error").GetString());

        var invalid = await GetAsync(provider.SignWithBadSignature(FakeOidcProvider.Person("notify-anna", "notify-anna@example.com", "user")));
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        Assert.Contains("invalid_token", invalid.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);

        var noRole = await GetAsync(Token("notify-none", "viewer"));
        Assert.Equal(HttpStatusCode.Forbidden, noRole.StatusCode);
        Assert.Equal("forbidden", (await BodyAsync(noRole)).GetProperty("error").GetString());

        foreach (var since in new[] { "2026-12-01", "yesterday", "2026-12-01T08:00:00", "2026-12-01T08:00:00%2B0200" })
        {
            var response = await GetAsync(Token("notify-anna"), "?since=" + since);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
            Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
            var body = await BodyAsync(response);
            Assert.Equal(("validation", SuiteNotifications.SinceProblem), (body.GetProperty("error").GetString(), body.GetProperty("message").GetString()));
        }
    }

    [Fact]
    public async Task The_person_gets_their_own_sent_quotations_that_are_about_to_expire_in_both_languages()
    {
        // The first calls create the people, as a sign-in would; they have no quotations yet.
        var anna = Token("notify-anna");
        var first = await GetAsync(anna, language: "fi");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("no-store", first.Headers.CacheControl!.ToString());
        var empty = await BodyAsync(first);
        Assert.Equal((1, "quotation-calculator"), (empty.GetProperty("contract").GetInt32(), empty.GetProperty("app").GetString()));
        var kind = Assert.Single(empty.GetProperty("kinds").EnumerateArray());
        Assert.Equal(("quote_expiring", "Pian vanhenevat tarjouksesi"), (kind.GetProperty("id").GetString(), kind.GetProperty("label").GetString()));
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(Token("notify-ben"))).StatusCode);

        // Anna's sent quotation ends in three days. Her other quotations, and Ben's, are not hers to hear about.
        using var scope = app.Services.CreateScope();
        var users = await scope.ServiceProvider.GetRequiredService<UserService>().ListAsync(Ct);
        var quotes = scope.ServiceProvider.GetRequiredService<QuoteService>();
        var today = quotes.Today;

        async Task<int> SaveAsync(string subject, QuoteStatus status, int days, string title)
        {
            var quote = TestServices.SampleQuote(title);
            quote.Status = status;
            quote.IssueDate = today.AddDays(-20);
            quote.ValidUntil = today.AddDays(days);
            var saved = await quotes.SaveAsync(quote, users.Single(u => u.OidcSubject == subject).Id, Ct);
            Assert.True(saved.Succeeded);
            return saved.Value;
        }

        var expiring = await SaveAsync("notify-anna", QuoteStatus.Sent, 3, "Office move");
        await SaveAsync("notify-anna", QuoteStatus.Sent, 20, "Warehouse shelves");
        await SaveAsync("notify-anna", QuoteStatus.Draft, 2, "Reception desk");
        var bens = await SaveAsync("notify-ben", QuoteStatus.Sent, 1, "Meeting room chairs");

        // Sent ten days ago: the notification starts at the beginning of the seventh day before the end.
        await using (var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(Ct))
        {
            var stored = await db.Quotations.SingleAsync(q => q.Id == expiring, Ct);
            stored.StatusChangedAt = DateTimeOffset.UtcNow.AddDays(-10);
            await db.SaveChangesAsync(Ct);
        }

        var number = (await quotes.ListAsync(ct: Ct)).Single(q => q.Id == expiring).Number;
        var validUntil = today.AddDays(3);
        var time = SuiteFeed.Rfc3339(SuiteFeed.StartOfDay(today.AddDays(-4), TimeZoneInfo.Local));

        var fi = await BodyAsync(await GetAsync(anna, language: "fi"));
        var item = Assert.Single(fi.GetProperty("items").EnumerateArray());
        Assert.Equal($"quote:{expiring}:expiring", item.GetProperty("id").GetString());
        Assert.Equal(("quote_expiring", "warning", time),
            (item.GetProperty("kind").GetString(), item.GetProperty("severity").GetString(), item.GetProperty("time").GetString()));
        Assert.Equal($"Tarjous voimassa {Formatter.Date(validUntil, CultureInfo.GetCultureInfo("fi-FI"))} asti: {number} Office move",
            item.GetProperty("title").GetString());
        Assert.False(item.TryGetProperty("detail", out _));
        Assert.Equal($"{FakeOidcProvider.PublicUrl}/quotes/{expiring}", item.GetProperty("url").GetString());

        var en = await BodyAsync(await GetAsync(anna, language: "en-GB,en;q=0.8"));
        Assert.Equal("Your quotations about to expire", en.GetProperty("kinds")[0].GetProperty("label").GetString());
        Assert.Equal($"Quotation valid until {Formatter.Date(validUntil, CultureInfo.GetCultureInfo("en-GB"))}: {number} Office move",
            en.GetProperty("items")[0].GetProperty("title").GetString());

        // Ben gets only his own.
        var ben = await BodyAsync(await GetAsync(Token("notify-ben")));
        Assert.Equal([$"quote:{bens}:expiring"], ben.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()));

        // Nothing before since.
        var at = DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);
        string Since(DateTimeOffset value) => "?since=" + Uri.EscapeDataString(value.ToString("yyyy-MM-dd'T'HH:mm:ssK", CultureInfo.InvariantCulture));
        Assert.Single((await BodyAsync(await GetAsync(anna, Since(at)))).GetProperty("items").EnumerateArray());
        Assert.Empty((await BodyAsync(await GetAsync(anna, Since(at.AddSeconds(1))))).GetProperty("items").EnumerateArray());
    }
}
