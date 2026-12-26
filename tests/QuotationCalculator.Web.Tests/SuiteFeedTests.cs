using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

public sealed class SuiteFeedItemsTests
{
    private static readonly DateOnly Day = new(2026, 12, 7);
    private static readonly TimeZoneInfo Helsinki = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");

    private static QuoteSummary Quote(int id, QuoteStatus status, DateOnly validUntil, string title = "Office chairs", string? customer = "Harbor Oy",
        DateTimeOffset? statusChangedAt = null, int? createdById = null) =>
        new(id, $"Q-2026-{id:0000}", title, customer, status, validUntil.AddDays(-30), validUntil, "EUR", 2, 100m, 125.5m, 20m, 20m, statusChangedAt, createdById);

    /// <summary>The view of user 1 when today is <see cref="Day"/>.</summary>
    private static FeedView View(string language = "en", string publicUrl = "https://quotes.example.com") => new(1, Day, Helsinki, language, publicUrl);

    [Fact]
    public void An_expired_quotation_without_an_answer_stays_open_and_the_tones_follow_the_views_of_the_list()
    {
        var quotes = new[]
        {
            Quote(1, QuoteStatus.Sent, Day.AddDays(-84)),
            Quote(2, QuoteStatus.Sent, Day.AddDays(-1)),
            Quote(3, QuoteStatus.Sent, Day),
            Quote(4, QuoteStatus.Sent, Day.AddDays(7)),
            Quote(5, QuoteStatus.Sent, Day.AddDays(8)),
            Quote(6, QuoteStatus.Accepted, Day.AddDays(-1)),
            Quote(7, QuoteStatus.Rejected, Day.AddDays(-1)),
            Quote(8, QuoteStatus.Draft, Day.AddDays(-1)),
        };

        var items = SuiteAgenda.Items(quotes, Day.AddDays(-84), Day.AddDays(7), View(), all: true);
        Assert.Equal([("quote:1:valid_until", "danger"), ("quote:2:valid_until", "danger"), ("quote:3:valid_until", "warning"), ("quote:4:valid_until", "warning")],
            items.Select(i => (i.Id, i.Tone)));
        Assert.Equal("Quotation expired without an answer: Q-2026-0002 Office chairs", items[1].Title);
        Assert.Equal("Quotation validity ends: Q-2026-0003 Office chairs", items[2].Title);
        Assert.Equal("Tarjous vanheni ilman vastausta: Q-2026-0002 Office chairs", SuiteAgenda.Items(quotes, Day.AddDays(-1), Day, View("fi"), all: true)[0].Title);
        Assert.Equal("neutral", SuiteAgenda.Items(quotes, Day.AddDays(8), Day.AddDays(8), View(), all: true).Single().Tone);

        // The same rule as in the numbers and the views of the quotation list.
        Assert.Equal(quotes.Count(q => QuoteService.InView(q, QuoteView.Expired, Day)), items.Count(i => i.Tone == "danger"));
        Assert.Equal(SuiteSummary.Items(quotes, Day, "en", "x").Single(i => i.Id == "expiring_soon").Value, items.Count(i => i.Tone == "warning"));

        // An answer removes it from the open ones.
        quotes[1] = quotes[1] with { Status = QuoteStatus.Accepted };
        Assert.DoesNotContain(SuiteAgenda.Items(quotes, Day.AddDays(-84), Day.AddDays(7), View(), all: true), i => i.Id == "quote:2:valid_until");

        // Without the scope the same quotations with the titles they had, for calendar subscriptions.
        var calendar = SuiteAgenda.Items(quotes, Day.AddDays(-84), Day.AddDays(8), View(), all: false);
        Assert.Equal(["quote:1:valid_until", "quote:3:valid_until", "quote:4:valid_until", "quote:5:valid_until"], calendar.Select(i => i.Id));
        Assert.All(calendar, i => Assert.StartsWith("Quotation validity ends: ", i.Title, StringComparison.Ordinal));
    }

    [Fact]
    public void A_quotation_is_the_persons_own_when_they_made_it()
    {
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var quotes = new[]
        {
            Quote(1, QuoteStatus.Sent, Day, createdById: 1),
            Quote(2, QuoteStatus.Sent, Day, createdById: 2),
            Quote(3, QuoteStatus.Sent, Day),
            Quote(4, QuoteStatus.Accepted, Day.AddDays(9), statusChangedAt: now.AddHours(-1), createdById: 1),
            Quote(5, QuoteStatus.Accepted, Day.AddDays(9), statusChangedAt: now.AddHours(-1), createdById: 2),
        };

        var feed = SuiteFeed.Items(quotes, Day, View(), now);
        Assert.Equal(5, feed.Count);
        Assert.Equal(["quote:1:valid_until", "quote:4:accepted"], feed.Where(i => i.Mine).Select(i => i.Id));
        Assert.Equal(["quote:2:valid_until"], SuiteFeed.Items(quotes, Day, View() with { UserId = 2 }).Where(i => i.Mine).Select(i => i.Id));
    }

    [Fact]
    public void Sent_quotations_whose_validity_ends_on_the_day_are_all_day_warnings()
    {
        var quotes = new[]
        {
            Quote(1, QuoteStatus.Sent, Day),
            Quote(2, QuoteStatus.Sent, Day.AddDays(1)),
            Quote(3, QuoteStatus.Sent, Day.AddDays(-1)),
            Quote(4, QuoteStatus.Draft, Day),
            Quote(5, QuoteStatus.Accepted, Day),
            Quote(6, QuoteStatus.Rejected, Day),
            Quote(7, QuoteStatus.Sent, Day, "Meeting room", customer: null),
        };

        var items = SuiteFeed.Items(quotes, Day, View("en", "https://quotes.example.com"));
        Assert.Equal(["quote:1:valid_until", "quote:7:valid_until"], items.Select(i => i.Id));
        Assert.All(items, i =>
        {
            Assert.Equal("agenda", i.Kind);
            Assert.True(i.AllDay);
            Assert.Equal("2026-12-07T00:00:00+02:00", i.Time);
            Assert.Null(i.End);
            Assert.Equal("warning", i.Tone);
        });
        Assert.Equal("Quotation validity ends: Q-2026-0001 Office chairs", items[0].Title);
        Assert.Equal("Harbor Oy", items[0].Detail);
        Assert.Null(items[1].Detail);
        Assert.Equal("https://quotes.example.com/quotes/1", items[0].Url);

        var fi = SuiteFeed.Items(quotes, Day, View("fi", "https://quotes.example.com"));
        Assert.Equal("Tarjouksen voimassaolo päättyy: Q-2026-0001 Office chairs", fi[0].Title);
    }

    [Fact]
    public void Quotations_sent_accepted_or_rejected_during_the_day_are_activity_until_now()
    {
        // 7 December 2026 in Helsinki (UTC+2) is 6 December 22:00 to 7 December 22:00 UTC; now is 12:00 in Helsinki.
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var quotes = new[]
        {
            Quote(1, QuoteStatus.Accepted, Day.AddDays(20), statusChangedAt: now.AddHours(-1)),
            Quote(2, QuoteStatus.Sent, Day.AddDays(30), statusChangedAt: new DateTimeOffset(2026, 12, 6, 22, 30, 0, TimeSpan.Zero)),
            Quote(3, QuoteStatus.Rejected, Day.AddDays(5), customer: null, statusChangedAt: now.AddMinutes(-5)),
            Quote(4, QuoteStatus.Draft, Day.AddDays(30), statusChangedAt: now.AddHours(-2)),
            Quote(5, QuoteStatus.Accepted, Day.AddDays(30), statusChangedAt: new DateTimeOffset(2026, 12, 6, 21, 30, 0, TimeSpan.Zero)),
            Quote(6, QuoteStatus.Accepted, Day.AddDays(30), statusChangedAt: now.AddMinutes(1)),
            Quote(7, QuoteStatus.Accepted, Day.AddDays(30)),
        };

        var items = SuiteFeed.Items(quotes, Day, View("en", "https://quotes.example.com"), now);
        Assert.Equal(["quote:2:sent", "quote:1:accepted", "quote:3:rejected"], items.Select(i => i.Id));
        Assert.All(items, i => Assert.Equal(("activity", false), (i.Kind, i.AllDay)));
        Assert.Equal(["2026-12-07T00:30:00+02:00", "2026-12-07T11:00:00+02:00", "2026-12-07T11:55:00+02:00"], items.Select(i => i.Time));
        Assert.Equal(["neutral", "good", "neutral"], items.Select(i => i.Tone));
        Assert.Equal("Quotation accepted: Q-2026-0001 Office chairs", items[1].Title);
        Assert.Equal(("Harbor Oy", null), (items[1].Detail, items[2].Detail));
        Assert.Equal("https://quotes.example.com/quotes/1", items[1].Url);
        Assert.Equal("Tarjous hyväksytty: Q-2026-0001 Office chairs", SuiteFeed.Items(quotes, Day, View("fi", "x"), now)[1].Title);

        // Without the time of now there is no activity, and another day has none of it.
        Assert.Empty(SuiteFeed.Items(quotes, Day, View("en", "x")));
        Assert.Equal(["quote:5:accepted"], SuiteFeed.Items(quotes, Day.AddDays(-1), View("en", "x"), now).Select(i => i.Id));
    }

    [Fact]
    public void Agenda_items_cover_every_day_of_the_range_sorted_with_the_feed_ids()
    {
        var quotes = new[]
        {
            Quote(9, QuoteStatus.Sent, Day.AddDays(3)),
            Quote(2, QuoteStatus.Sent, Day),
            Quote(1, QuoteStatus.Sent, Day.AddDays(3)),
            Quote(10, QuoteStatus.Sent, Day.AddDays(3)),
            Quote(4, QuoteStatus.Sent, Day.AddDays(-1)),
            Quote(5, QuoteStatus.Sent, Day.AddDays(4)),
            Quote(6, QuoteStatus.Accepted, Day.AddDays(1)),
            Quote(7, QuoteStatus.Draft, Day.AddDays(2)),
        };

        var items = SuiteAgenda.Items(quotes, Day, Day.AddDays(3), View("en", "https://quotes.example.com"), all: false);
        // By time, then by id (ordinal).
        Assert.Equal(["quote:2:valid_until", "quote:10:valid_until", "quote:1:valid_until", "quote:9:valid_until"], items.Select(i => i.Id));
        Assert.Equal(["2026-12-07T00:00:00+02:00", "2026-12-10T00:00:00+02:00", "2026-12-10T00:00:00+02:00", "2026-12-10T00:00:00+02:00"],
            items.Select(i => i.Time));
        Assert.All(items, i => Assert.Equal(("agenda", true, "warning"), (i.Kind, i.AllDay, i.Tone)));

        // The same items as in the feed of the day.
        Assert.Equal(items.Skip(1).OrderBy(i => i.Id, StringComparer.Ordinal),
            SuiteFeed.Items(quotes, Day.AddDays(3), View("en", "https://quotes.example.com")).OrderBy(i => i.Id, StringComparer.Ordinal));
        Assert.Equal(SuiteFeed.Items(quotes, Day, View("en", "https://quotes.example.com")), items.Take(1));

        var many = Enumerable.Range(1, 600).Select(i => Quote(i, QuoteStatus.Sent, Day.AddDays(i % 92)));
        var limited = SuiteAgenda.Items(many, Day, Day.AddDays(91), View("en", "x"), all: false);
        Assert.Equal(SuiteAgenda.MaxItems, limited.Count);
        Assert.Equal(limited.OrderBy(i => i.Time, StringComparer.Ordinal).ThenBy(i => i.Id, StringComparer.Ordinal), limited);
    }

    [Fact]
    public void The_range_needs_from_and_to_within_92_days()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 6, 23, 30, 0, TimeSpan.Zero));
        Assert.True(SuiteAgenda.TryGetRange("2026-12-01", "2027-03-02", null, clock, out var from, out var to, out var zone, out _));
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2027, 3, 2), TimeZoneInfo.Utc), (from, to, zone));
        Assert.True(SuiteAgenda.TryGetRange("2026-12-07", "2026-12-07", "Europe/Helsinki", clock, out _, out _, out zone, out _));
        Assert.Equal("Europe/Helsinki", zone.Id);

        foreach (var (f, t, tz) in new (string?, string?, string?)[]
        {
            (null, "2026-12-07", null), ("2026-12-07", null, null), ("2026-12-07", "2026-12-06", null), ("2026-12-01", "2027-03-03", null),
            ("2026-12-7", "2026-12-08", null), ("2026-12-07", "8.12.2026", null), ("2026-12-07", "2026-12-08", "Mars/Olympus"),
        })
        {
            Assert.False(SuiteAgenda.TryGetRange(f, t, tz, clock, out _, out _, out _, out var problem));
            Assert.NotEmpty(problem);
        }
    }

    [Fact]
    public void The_start_of_the_day_follows_the_time_zone()
    {
        Assert.Equal("2026-07-01T00:00:00+03:00", SuiteFeed.Items([Quote(1, QuoteStatus.Sent, new(2026, 7, 1))], new(2026, 7, 1), View("en", "x"))[0].Time);
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        Assert.Equal("2026-12-07T00:00:00-05:00", SuiteFeed.Items([Quote(1, QuoteStatus.Sent, Day)], Day, View("en", "x") with { Zone = newYork })[0].Time);
        Assert.Equal("2026-12-07T00:00:00+00:00", SuiteFeed.Rfc3339(SuiteFeed.StartOfDay(Day, TimeZoneInfo.Utc)));
    }

    [Fact]
    public void At_most_fifty_items_sorted_with_short_titles()
    {
        var longTitle = new string('x', 200);
        var quotes = Enumerable.Range(1, 60).Select(i => Quote(61 - i, QuoteStatus.Sent, Day, i == 60 ? longTitle : "Office chairs", new string('c', 300)));

        var items = SuiteFeed.Items(quotes, Day, View("en", "https://quotes.example.com"));
        Assert.Equal(SuiteFeed.MaxItems, items.Count);
        Assert.Equal(items.OrderBy(i => i.Time, StringComparer.Ordinal).ThenBy(i => i.Title, StringComparer.Ordinal), items);
        Assert.All(items, i => Assert.True(i.Title.Length <= SuiteFeed.MaxTitle && i.Detail!.Length <= SuiteFeed.MaxDetail));
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct().Count());
        Assert.Matches("^[a-z0-9_.:-]{1,80}$", items[0].Id);
        Assert.Equal(SuiteFeed.MaxTitle, items[0].Title.Length);
        Assert.EndsWith("…", items[0].Title, StringComparison.Ordinal);
    }

    [Fact]
    public void The_day_defaults_to_today_in_the_app_time_zone_and_bad_values_are_refused()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 6, 23, 30, 0, TimeSpan.Zero));
        Assert.True(SuiteFeed.TryGetDay(null, null, clock, out var day, out var zone, out _));
        Assert.Equal(new DateOnly(2026, 12, 6), day);
        Assert.Equal(TimeZoneInfo.Utc, zone);

        // In Helsinki it is already the next day.
        Assert.True(SuiteFeed.TryGetDay(null, "Europe/Helsinki", clock, out day, out zone, out _));
        Assert.Equal(new DateOnly(2026, 12, 7), day);
        Assert.Equal("Europe/Helsinki", zone.Id);
        Assert.True(SuiteFeed.TryGetDay("2026-02-28", "Europe/Helsinki", clock, out day, out _, out _));
        Assert.Equal(new DateOnly(2026, 2, 28), day);

        foreach (var (date, tz) in new[] { ("2026-02-30", "UTC"), ("7.12.2026", "UTC"), ("2026-12-7", "UTC"), ("2026-12-07", "Mars/Olympus"), ("2026-12-07", "../etc/passwd") })
        {
            Assert.False(SuiteFeed.TryGetDay(date, tz, clock, out _, out _, out var problem));
            Assert.NotEmpty(problem);
        }
    }
}

public sealed class SuiteFeedTests(SsoOnlyFixture fixture) : IClassFixture<SsoOnlyFixture>
{
    private readonly AppFactory app = fixture.App;
    private readonly FakeOidcProvider provider = fixture.Provider;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> FeedAsync(string? token, string query = "", string? language = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(SuiteFeed.Path + query, UriKind.Relative));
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

    private async Task<HttpResponseMessage> AgendaAsync(string? token, string query, string? language = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(SuiteAgenda.Path + query, UriKind.Relative));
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

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private string Token(string subject, string role) => provider.Sign(FakeOidcProvider.Person(subject, subject + "@example.com", role));

    [Fact]
    public async Task The_feed_requires_a_valid_access_token_and_access_to_the_app()
    {
        var missing = await FeedAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal("Bearer", missing.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal("no-store", missing.Headers.CacheControl!.ToString());

        var invalid = await FeedAsync(provider.SignWithBadSignature(FakeOidcProvider.Person("feed-admin", "feed-admin@example.com", "admin")));
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        Assert.Contains("invalid_token", invalid.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await FeedAsync(Token("feed-none", "viewer"))).StatusCode);

        // A deactivated user stays out.
        Assert.Equal(HttpStatusCode.OK, (await FeedAsync(Token("feed-leaver", "user"))).StatusCode);
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        var leaver = (await users.ListAsync(Ct)).Single(u => u.OidcSubject == "feed-leaver");
        Assert.True((await users.SetActiveAsync(leaver.Id, false, Ct)).Succeeded);
        Assert.Equal(HttpStatusCode.Forbidden, (await FeedAsync(Token("feed-leaver", "user"))).StatusCode);
    }

    [Theory]
    [InlineData("?date=2026-13-01")]
    [InlineData("?date=07.12.2026")]
    [InlineData("?date=2026-12-07&tz=Europe/Nowhere")]
    [InlineData("?tz=FLE%20Standard%20Time")]
    public async Task A_bad_date_or_time_zone_gives_400(string query)
    {
        var response = await FeedAsync(Token("feed-admin", "admin"), query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task The_feed_lists_the_quotations_whose_validity_ends_on_the_day_in_both_languages()
    {
        using var scope = app.Services.CreateScope();
        var sent = (await scope.ServiceProvider.GetRequiredService<QuoteService>().ListAsync(status: QuoteStatus.Sent, ct: Ct)).Single();
        var date = sent.ValidUntil.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var helsinki = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");

        var fi = await FeedAsync(Token("feed-admin", "admin"), $"?date={date}&tz=Europe/Helsinki", "fi");
        Assert.Equal(HttpStatusCode.OK, fi.StatusCode);
        Assert.Equal("no-store", fi.Headers.CacheControl!.ToString());
        var body = await fi.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(1, body.GetProperty("contract").GetInt32());
        Assert.Equal("quotation-calculator", body.GetProperty("app").GetString());
        Assert.Equal(date, body.GetProperty("date").GetString());
        var item = body.GetProperty("items").EnumerateArray().Single();
        Assert.Equal($"quote:{sent.Id}:valid_until", item.GetProperty("id").GetString());
        Assert.Equal("agenda", item.GetProperty("kind").GetString());
        Assert.True(item.GetProperty("allDay").GetBoolean());
        Assert.Equal(SuiteFeed.Rfc3339(new DateTimeOffset(sent.ValidUntil.ToDateTime(TimeOnly.MinValue), helsinki.GetUtcOffset(sent.ValidUntil.ToDateTime(TimeOnly.MinValue)))),
            item.GetProperty("time").GetString());
        Assert.False(item.TryGetProperty("end", out _));
        Assert.Equal($"Tarjouksen voimassaolo päättyy: {sent.Number} Meeting room renovation", item.GetProperty("title").GetString());
        Assert.Equal(sent.CustomerName, item.GetProperty("detail").GetString());
        // The sample quotation is valid for longer than the seven days of "expiring soon".
        Assert.Equal("neutral", item.GetProperty("tone").GetString());
        Assert.False(item.GetProperty("mine").GetBoolean());
        Assert.Equal($"{FakeOidcProvider.PublicUrl}/quotes/{sent.Id}", item.GetProperty("url").GetString());

        var en = await (await FeedAsync(Token("feed-admin", "admin"), $"?date={date}&tz=Europe/Helsinki", "en-GB,en;q=0.8")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal($"Quotation validity ends: {sent.Number} Meeting room renovation", en.GetProperty("items")[0].GetProperty("title").GetString());

        // Every user sees every quotation, so a user gets the same items.
        var user = await (await FeedAsync(Token("feed-user", "user"), $"?date={date}&tz=Europe/Helsinki", "fi")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(body.GetProperty("items").GetRawText(), user.GetProperty("items").GetRawText());

        // Other days have nothing: the draft and the accepted quotation of the demo data never appear.
        var dayBefore = sent.ValidUntil.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var other = await (await FeedAsync(Token("feed-admin", "admin"), $"?date={dayBefore}&tz=Europe/Helsinki")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Empty(other.GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("user")]
    [InlineData("admin")]
    public async Task The_numbers_equal_the_items_of_Today_for_every_role(string role)
    {
        var token = Token("today-" + role, role);
        Assert.Equal(HttpStatusCode.OK, (await FeedAsync(token)).StatusCode);
        using var scope = app.Services.CreateScope();
        var quotes = scope.ServiceProvider.GetRequiredService<QuoteService>();
        var me = (await scope.ServiceProvider.GetRequiredService<UserService>().ListAsync(Ct)).Single(u => u.OidcSubject == "today-" + role).Id;
        var today = quotes.Today;
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var added = new List<int>();
        foreach (var (days, creator) in new (int, int?)[] { (-20, me), (-1, null), (0, me), (6, null) })
        {
            var quote = TestServices.SampleQuote($"Today {role} {days}");
            quote.IssueDate = today.AddDays(-30);
            quote.ValidUntil = today.AddDays(days);
            added.Add((await quotes.SaveAsync(quote, creator, Ct)).Value);
        }

        try
        {
            await using (var db = await dbFactory.CreateDbContextAsync(Ct))
            {
                await db.Quotations.Where(q => added.Contains(q.Id)).ExecuteUpdateAsync(s => s.SetProperty(q => q.Status, QuoteStatus.Sent), Ct);
            }

            var body = await (await AgendaAsync(token, $"?from={Iso(today.AddDays(-84))}&to={Iso(today.AddDays(7))}&scope=all", "en")).Content.ReadFromJsonAsync<JsonElement>(Ct);
            var items = body.GetProperty("items").EnumerateArray().ToList();
            int Tone(string tone) => items.Count(i => i.GetProperty("tone").GetString() == tone);
            Assert.Equal((await quotes.GetDashboardAsync(Ct)).ExpiredCount, Tone("danger"));
            Assert.Equal((await quotes.ListAsync(QuoteView.Expired, ct: Ct)).Count, Tone("danger"));
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(SuiteSummary.Path, UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var summary = await (await app.Client().SendAsync(request, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(summary.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetString() == "expiring_soon").GetProperty("value").GetInt32(),
                Tone("warning"));
            Assert.Equal((2, 2), (Tone("danger"), Tone("warning")));
            Assert.Equal([$"quote:{added[0]}:valid_until", $"quote:{added[2]}:valid_until"],
                items.Where(i => i.GetProperty("mine").GetBoolean()).Select(i => i.GetProperty("id").GetString()));

            // Another scope is ignored, and without it the same quotations are there.
            foreach (var other in new[] { string.Empty, "&scope=team" })
            {
                var calendar = await (await AgendaAsync(token, $"?from={Iso(today.AddDays(-84))}&to={Iso(today.AddDays(7))}{other}", "en")).Content.ReadFromJsonAsync<JsonElement>(Ct);
                Assert.Equal(items.Select(i => i.GetProperty("id").GetString()), calendar.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()));
                Assert.StartsWith("Quotation validity ends: ", calendar.GetProperty("items")[0].GetProperty("title").GetString(), StringComparison.Ordinal);
            }
        }
        finally
        {
            // The other tests of the class share the database and expect only the sample data.
            await using var db = await dbFactory.CreateDbContextAsync(Ct);
            await db.Quotations.Where(q => added.Contains(q.Id)).ExecuteDeleteAsync(Ct);
        }
    }

    [Fact]
    public async Task Without_parameters_the_feed_is_for_today()
    {
        static string Today() => DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var before = Today();
        var response = await FeedAsync(Token("feed-admin", "admin"));
        var after = Today();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Contains(body.GetProperty("date").GetString(), new[] { before, after });
    }

    [Fact]
    public async Task The_agenda_has_the_access_rules_of_the_feed()
    {
        const string Query = "?from=2026-12-01&to=2026-12-31";
        var missing = await AgendaAsync(null, Query);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal("Bearer", missing.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal("no-store", missing.Headers.CacheControl!.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await AgendaAsync(provider.SignWithBadSignature(FakeOidcProvider.Person("feed-admin", "feed-admin@example.com", "admin")), Query)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AgendaAsync(Token("agenda-none", "viewer"), Query)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await AgendaAsync(Token("agenda-leaver", "user"), Query)).StatusCode);
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        var leaver = (await users.ListAsync(Ct)).Single(u => u.OidcSubject == "agenda-leaver");
        Assert.True((await users.SetActiveAsync(leaver.Id, false, Ct)).Succeeded);
        Assert.Equal(HttpStatusCode.Forbidden, (await AgendaAsync(Token("agenda-leaver", "user"), Query)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?from=2026-12-01")]
    [InlineData("?to=2026-12-31")]
    [InlineData("?from=2026-12-1&to=2026-12-31")]
    [InlineData("?from=2026-12-01&to=31.12.2026")]
    [InlineData("?from=2026-12-31&to=2026-12-01")]
    [InlineData("?from=2026-12-01&to=2027-03-03")]
    [InlineData("?from=2026-12-01&to=2026-12-31&tz=Europe/Nowhere")]
    public async Task A_bad_agenda_range_or_time_zone_gives_400(string query)
    {
        var response = await AgendaAsync(Token("feed-admin", "admin"), query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task The_agenda_lists_the_days_of_the_range_with_the_ids_of_the_feed()
    {
        using var scope = app.Services.CreateScope();
        var sent = (await scope.ServiceProvider.GetRequiredService<QuoteService>().ListAsync(status: QuoteStatus.Sent, ct: Ct)).Single();
        var from = Iso(sent.ValidUntil.AddDays(-91));
        var to = Iso(sent.ValidUntil);

        var response = await AgendaAsync(Token("feed-admin", "admin"), $"?from={from}&to={to}&tz=Europe/Helsinki", "en");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((1, "quotation-calculator", from, to),
            (body.GetProperty("contract").GetInt32(), body.GetProperty("app").GetString(), body.GetProperty("from").GetString(), body.GetProperty("to").GetString()));
        var item = body.GetProperty("items").EnumerateArray().Single();
        Assert.Equal($"quote:{sent.Id}:valid_until", item.GetProperty("id").GetString());
        Assert.Equal("agenda", item.GetProperty("kind").GetString());
        Assert.Equal($"Quotation validity ends: {sent.Number} Meeting room renovation", item.GetProperty("title").GetString());

        // The item equals the feed's item of the day.
        var feed = await (await FeedAsync(Token("feed-admin", "admin"), $"?date={to}&tz=Europe/Helsinki", "en")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(feed.GetProperty("items")[0].GetRawText(), item.GetRawText());

        // Every user sees every quotation.
        var user = await (await AgendaAsync(Token("feed-user", "user"), $"?from={from}&to={to}&tz=Europe/Helsinki", "en")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(body.GetProperty("items").GetRawText(), user.GetProperty("items").GetRawText());

        // Only the days of the range: the day before and the day after have nothing.
        foreach (var (f, t) in new[] { (sent.ValidUntil.AddDays(-30), sent.ValidUntil.AddDays(-1)), (sent.ValidUntil.AddDays(1), sent.ValidUntil.AddDays(1)) })
        {
            var other = await (await AgendaAsync(Token("feed-admin", "admin"), $"?from={Iso(f)}&to={Iso(t)}")).Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Empty(other.GetProperty("items").EnumerateArray());
        }
    }
}
