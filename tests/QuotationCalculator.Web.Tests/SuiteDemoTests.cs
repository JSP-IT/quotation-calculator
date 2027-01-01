using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

public sealed class SuiteDemoDataTests
{
    private static readonly TimeZoneInfo Helsinki = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("2026-12-07T12:00:00+02:00")]
    [InlineData("2026-12-01T00:05:00+02:00")]
    [InlineData("2027-01-01T23:59:00+02:00")]
    public async Task The_demo_dates_are_relative_to_today_and_never_in_the_future(string time)
    {
        await using var s = new TestServices();
        var now = DateTimeOffset.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
        var today = DateOnly.FromDateTime(now.DateTime);
        var startOfToday = SuiteFeed.StartOfDay(today, Helsinki);
        var caller = (await s.Users.CreateAsync(new UserInput("boss@example.com", "Boss", UserRole.Admin, "a long enough password"), Ct)).Value!;

        await using var db = await s.DbFactory.CreateDbContextAsync(Ct);
        var items = await SuiteDemoData.ReplaceAsync(db, caller.Id, today, Helsinki, now, "fi", Ct);
        Assert.Equal(items, await SuiteDemoData.CountAsync(db, Ct));

        var quotes = await db.Quotations.AsNoTracking().ToListAsync(Ct);
        Assert.InRange(quotes.Count, 10, 30);
        Assert.All(quotes, q => Assert.True(q.IsDemo));
        Assert.All(quotes, q => Assert.True(q.CreatedAt <= now && q.StatusChangedAt <= now && q.UpdatedAt <= now && q.CreatedAt <= q.StatusChangedAt));
        Assert.All(quotes, q => Assert.True(q.ValidUntil >= q.IssueDate && q.IssueDate <= today && q.NetTotal > 0));
        Assert.Equal(quotes.Count, quotes.Select(q => q.Number).Distinct().Count());

        var sent = quotes.Where(q => q.Status == QuoteStatus.Sent).ToList();
        Assert.Equal(2, sent.Count(q => q.ValidUntil == today));
        Assert.True(sent.Count(q => q.ValidUntil < today) >= 2);
        Assert.True(sent.Count(q => q.ValidUntil > today && q.ValidUntil <= today.AddDays(7)) >= 2);
        Assert.True(sent.Count(q => q.ValidUntil > today.AddDays(7) && q.ValidUntil <= today.AddDays(30)) >= 2);
        Assert.Contains(sent, q => q.ValidUntil > today.AddDays(30));
        Assert.True(quotes.Count(q => q.Status == QuoteStatus.Accepted) >= 3);
        Assert.Contains(quotes, q => q.Status == QuoteStatus.Rejected);
        Assert.Contains(quotes, q => q.Status == QuoteStatus.Draft && q.MarginPercent < 10m);
        Assert.Contains(quotes, q => q.Status == QuoteStatus.Accepted && q.IssueDate.Month == today.Month && q.IssueDate.Year == today.Year);

        // Something happened earlier today: a quotation sent and one accepted.
        var changedToday = quotes.Where(q => q.StatusChangedAt >= startOfToday).Select(q => q.Status).ToList();
        Assert.Contains(QuoteStatus.Sent, changedToday);
        Assert.Contains(QuoteStatus.Accepted, changedToday);

        // The caller has a natural share: one of the quotations ending today among them.
        Assert.InRange(quotes.Count(q => q.CreatedById == caller.Id), quotes.Count / 3, quotes.Count - 3);
        Assert.Contains(sent, q => q.ValidUntil == today && q.CreatedById == caller.Id);
    }
}

public sealed class SuiteDemoNumberTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<string> SaveRealAsync(TestServices s)
    {
        var id = (await s.Quotes.SaveAsync(TestServices.SampleQuote(), null, Ct)).Value;
        return (await s.Quotes.GetAsync(id, Ct))!.Number;
    }

    [Fact]
    public async Task Demo_quotations_have_their_own_numbers_and_the_real_numbering_goes_on_as_without_them()
    {
        // Without demo data the real numbers of 2026 are Q-2026-0001, Q-2026-0002, Q-2026-0003.
        await using var plain = new TestServices();
        Assert.Equal(["Q-2026-0001", "Q-2026-0002", "Q-2026-0003"], [await SaveRealAsync(plain), await SaveRealAsync(plain), await SaveRealAsync(plain)]);

        await using var s = new TestServices();
        var caller = (await s.Users.CreateAsync(new UserInput("boss@example.com", "Boss", UserRole.Admin, "a long enough password"), Ct)).Value!;
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.FromHours(2));
        Assert.Equal("Q-2026-0001", await SaveRealAsync(s));

        // The demo quotations of 2026 are numbered DEMO-Q-2026-0001 onwards, also when added again.
        for (var i = 0; i < 2; i++)
        {
            await using var db = await s.DbFactory.CreateDbContextAsync(Ct);
            await SuiteDemoData.ReplaceAsync(db, caller.Id, new DateOnly(2026, 12, 7), zone, now, "en", Ct);
            var numbers = await db.Quotations.Where(q => q.IsDemo).OrderBy(q => q.Number).Select(q => q.Number).ToListAsync(Ct);
            Assert.Equal(20, numbers.Count);
            Assert.All(numbers, n => Assert.Matches("^DEMO-Q-2026-[0-9]{4}$", n));
            Assert.Equal("DEMO-Q-2026-0001", numbers[0]);
        }

        Assert.Equal("Q-2026-0002", await SaveRealAsync(s));
        await using (var db = await s.DbFactory.CreateDbContextAsync(Ct))
        {
            await SuiteDemoData.RemoveAsync(db, Ct);
        }

        Assert.Equal("Q-2026-0003", await SaveRealAsync(s));
        await using var after = await s.DbFactory.CreateDbContextAsync(Ct);
        Assert.Equal(("Q", 2026, 3), (await after.QuoteNumbers.ToListAsync(Ct)).Select(n => (n.Prefix, n.Year, n.Highest)).Single());
    }
}

/// <summary>An app with single sign-on only and no sample data, for the demo data endpoint.</summary>
public sealed class SuiteDemoFixture : IAsyncDisposable
{
    public FakeOidcProvider Provider { get; } = new();

    public AppFactory App { get; }

    public SuiteDemoFixture() => App = new AppFactory { SeedDemoData = false, Provider = Provider, Settings = FakeOidcProvider.Settings(localLogin: false) };

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Provider.Dispose();
    }
}

public sealed class SuiteDemoTests(SuiteDemoFixture fixture) : IClassFixture<SuiteDemoFixture>
{
    private const string Admin = "demo-admin";
    private readonly AppFactory app = fixture.App;
    private readonly FakeOidcProvider provider = fixture.Provider;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Token(string subject, string role, string? email = null) =>
        provider.Sign(FakeOidcProvider.Person(subject, email ?? subject + "@example.com", role));

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token, string? language = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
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

    private async Task<JsonElement> DemoAsync(HttpMethod method, string query = "", string? language = null)
    {
        var response = await SendAsync(method, SuiteDemo.Path + query, Token(Admin, "admin"), language);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((1, "quotation-calculator"), (body.GetProperty("contract").GetInt32(), body.GetProperty("app").GetString()));
        return body.GetProperty("demo");
    }

    private AppDbContext Db() => app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();

    private static async Task<int> DemoRowsAsync(AppDbContext db) =>
        await db.Users.CountAsync(u => u.IsDemo, Ct) + await db.Customers.CountAsync(c => c.IsDemo, Ct) + await db.Quotations.CountAsync(q => q.IsDemo, Ct)
        + await db.QuoteLines.CountAsync(l => l.IsDemo, Ct) + await db.QuoteScenarios.CountAsync(s => s.IsDemo, Ct);

    [Fact]
    public async Task Everyone_can_see_the_demo_state_but_only_administrators_change_it()
    {
        var missing = await SendAsync(HttpMethod.Post, SuiteDemo.Path, null);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal("Bearer", missing.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Get, SuiteDemo.Path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Delete, SuiteDemo.Path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await SendAsync(HttpMethod.Post, SuiteDemo.Path, provider.SignWithBadSignature(FakeOidcProvider.Person(Admin, Admin + "@example.com", "admin")))).StatusCode);
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post, HttpMethod.Delete })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(method, SuiteDemo.Path, Token("demo-none", "viewer"))).StatusCode);
        }

        var get = await SendAsync(HttpMethod.Get, SuiteDemo.Path, Token("demo-user", "user"));
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal("no-store", get.Headers.CacheControl!.ToString());
        var post = await SendAsync(HttpMethod.Post, SuiteDemo.Path, Token("demo-user", "user"));
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Equal("no-store", post.Headers.CacheControl!.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, SuiteDemo.Path, Token("demo-user", "user"))).StatusCode);

        var bad = await SendAsync(HttpMethod.Post, SuiteDemo.Path + "?tz=Europe/Nowhere", Token(Admin, "admin"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("application/problem+json", bad.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Post_adds_one_marked_set_and_delete_removes_only_it()
    {
        using var scope = app.Services.CreateScope();
        var customers = scope.ServiceProvider.GetRequiredService<CustomerService>();
        var quotes = scope.ServiceProvider.GetRequiredService<QuoteService>();
        await DemoAsync(HttpMethod.Delete);
        var realCustomer = (await customers.SaveAsync(new Customer { Name = "Real Customer Oy", Language = "fi" }, Ct)).Value!;
        var realQuote = TestServices.SampleQuote("Real quotation");
        realQuote.CustomerId = realCustomer.Id;
        var realQuoteId = (await quotes.SaveAsync(realQuote, null, Ct)).Value;
        int users, customerCount, quoteCount, lineCount;
        await using (var db = Db())
        {
            (users, customerCount, quoteCount, lineCount) = (await db.Users.CountAsync(Ct), await db.Customers.CountAsync(Ct), await db.Quotations.CountAsync(Ct),
                await db.QuoteLines.CountAsync(Ct));
        }

        var first = await DemoAsync(HttpMethod.Post, "?tz=Europe/Helsinki");
        Assert.True(first.GetProperty("present").GetBoolean());
        var items = first.GetProperty("items").GetInt32();
        await using (var db = Db())
        {
            Assert.Equal(items, await DemoRowsAsync(db));
            var demoUsers = await db.Users.Where(u => u.IsDemo).ToListAsync(Ct);
            Assert.Equal(3, demoUsers.Count);
            Assert.All(demoUsers, u =>
            {
                Assert.EndsWith("@demo.invalid", u.Email, StringComparison.Ordinal);
                Assert.Equal((false, false, (string?)null, UserRole.User), (u.IsActive, u.HasPassword, u.OidcSubject, u.Role));
            });
            Assert.Contains(demoUsers, u => u.DisplayName == "Maija Virtanen" && u.Email == "maija.virtanen@demo.invalid");
            Assert.Equal(customerCount + 8, await db.Customers.CountAsync(Ct));
            Assert.Equal(quoteCount + 20, await db.Quotations.CountAsync(Ct));

            // Every row of the demo quotations is marked, and the real rows are not.
            Assert.False(await db.QuoteLines.AnyAsync(l => !l.IsDemo && db.Quotations.Any(q => q.Id == l.QuotationId && q.IsDemo), Ct));
            Assert.Equal(lineCount, await db.QuoteLines.CountAsync(l => !l.IsDemo, Ct));
            Assert.False((await db.Customers.SingleAsync(c => c.Id == realCustomer.Id, Ct)).IsDemo);

            // The caller is linked and owns part of the quotations.
            var caller = await db.Users.SingleAsync(u => u.OidcSubject == Admin, Ct);
            Assert.False(caller.IsDemo);
            Assert.True(await db.Quotations.CountAsync(q => q.IsDemo && q.CreatedById == caller.Id, Ct) >= 5);
        }

        // The example data of other apps can link to the quotation for the club room.
        foreach (var (language, title) in new[] { ("en", "Club room renovation"), ("fi", "Kerhohuoneen remontti") })
        {
            var posted = (await DemoAsync(HttpMethod.Post, language: language)).GetProperty("records");
            await using var db = Db();
            var quote = await db.Quotations.SingleAsync(q => q.IsDemo && q.Title == title, Ct);
            Assert.Equal(QuoteStatus.Accepted, quote.Status);
            Assert.Equal($"{FakeOidcProvider.PublicUrl}/quotes/{quote.Id}", posted.GetProperty("quotation-clubroom").GetString());
            Assert.Equal(posted.GetRawText(), (await DemoAsync(HttpMethod.Get)).GetProperty("records").GetRawText());

            // Customer Management finds it by the business ID that its example customer has too.
            var records = await SendAsync(HttpMethod.Get, "/api/suite/customer-records?customer=customer:1&businessId=0000001-9", Token(Admin, "admin"));
            var found = (await records.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items");
            Assert.Contains(found.EnumerateArray(), i => i.GetProperty("id").GetString() == $"quote:{quote.Id}");
        }

        // POST again: still one set.
        var second = await DemoAsync(HttpMethod.Post);
        Assert.Equal(items, second.GetProperty("items").GetInt32());
        Assert.Equal(items, (await DemoAsync(HttpMethod.Get)).GetProperty("items").GetInt32());

        // A real quotation for a demo customer, created by a demo user.
        int referringId;
        await using (var db = Db())
        {
            Assert.Equal(quoteCount + 20, await db.Quotations.CountAsync(Ct));
            var demoCustomer = await db.Customers.FirstAsync(c => c.IsDemo, Ct);
            var demoUser = await db.Users.FirstAsync(u => u.IsDemo, Ct);
            var referring = TestServices.SampleQuote("Real quotation for a demo customer");
            referring.CustomerId = demoCustomer.Id;
            referringId = (await quotes.SaveAsync(referring, demoUser.Id, Ct)).Value;
        }

        var stamp = (await quotes.GetAsync(referringId, Ct))!.ConcurrencyStamp;
        var deleted = await DemoAsync(HttpMethod.Delete);
        Assert.Equal((false, 0), (deleted.GetProperty("present").GetBoolean(), deleted.GetProperty("items").GetInt32()));
        Assert.False((await DemoAsync(HttpMethod.Get)).GetProperty("present").GetBoolean());
        Assert.False(deleted.TryGetProperty("records", out _));
        await using (var db = Db())
        {
            Assert.Equal(0, await DemoRowsAsync(db));
            Assert.Equal((users, customerCount, quoteCount + 1, lineCount + 2),
                (await db.Users.CountAsync(Ct), await db.Customers.CountAsync(Ct), await db.Quotations.CountAsync(Ct), await db.QuoteLines.CountAsync(Ct)));
            Assert.Equal(realCustomer.Id, (await db.Quotations.SingleAsync(q => q.Id == realQuoteId, Ct)).CustomerId);
            var referring = await db.Quotations.Include(q => q.Lines).SingleAsync(q => q.Id == referringId, Ct);
            Assert.Equal(((int?)null, (int?)null, 2), (referring.CustomerId, referring.CreatedById, referring.Lines.Count));
            Assert.NotEqual(stamp, referring.ConcurrencyStamp);
        }

        // The app works on without the demo data: the customer list and a new quotation's number.
        Assert.DoesNotContain(await customers.ListAsync(ct: Ct), c => c.Name.Contains("Pikkukuppi", StringComparison.Ordinal));
        Assert.True((await quotes.SaveAsync(TestServices.SampleQuote("After the demo"), null, Ct)).Succeeded);
    }

    [Fact]
    public async Task After_post_the_summary_and_the_feed_of_today_have_something_for_the_caller()
    {
        await DemoAsync(HttpMethod.Post, language: "en");

        var summary = await (await SendAsync(HttpMethod.Get, SuiteSummary.Path, Token(Admin, "admin"), "en")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var numbers = summary.GetProperty("items").EnumerateArray().ToList();
        Assert.All(numbers, n => Assert.True(n.GetProperty("value").GetInt32() > 0, n.GetProperty("id").GetString()));
        Assert.Contains(numbers, n => n.GetProperty("tone").GetString() is "warning" or "danger");

        foreach (var query in new[] { string.Empty, "?tz=UTC" })
        {
            var before = DateTimeOffset.UtcNow;
            var feed = await (await SendAsync(HttpMethod.Get, SuiteFeed.Path + query, Token(Admin, "admin"), "en")).Content.ReadFromJsonAsync<JsonElement>(Ct);
            var items = feed.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(2, items.Count(i => i.GetProperty("kind").GetString() == "agenda"));
            var activity = items.Where(i => i.GetProperty("kind").GetString() == "activity").ToList();
            Assert.Equal(2, activity.Count);
            Assert.All(activity, i => Assert.True(DateTimeOffset.Parse(i.GetProperty("time").GetString()!, System.Globalization.CultureInfo.InvariantCulture) <= before));
            Assert.Contains(activity, i => i.GetProperty("title").GetString()!.StartsWith("Quotation accepted: ", StringComparison.Ordinal)
                && i.GetProperty("tone").GetString() == "good");
        }

        // In another time zone the demo is dated by that zone's today.
        await DemoAsync(HttpMethod.Post, "?tz=Pacific/Kiritimati");
        var kiritimati = await (await SendAsync(HttpMethod.Get, SuiteFeed.Path + "?tz=Pacific/Kiritimati", Token(Admin, "admin"))).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(2, kiritimati.GetProperty("items").EnumerateArray().Count(i => i.GetProperty("kind").GetString() == "agenda"));
        Assert.Contains(kiritimati.GetProperty("items").EnumerateArray(), i => i.GetProperty("kind").GetString() == "activity");

        // The agenda of the next 30 days has the quotations ending in them, with the feed's ids.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Pacific/Kiritimati")).DateTime);
        var agenda = await (await SendAsync(HttpMethod.Get, $"{SuiteAgenda.Path}?from={today:yyyy-MM-dd}&to={today.AddDays(29):yyyy-MM-dd}&tz=Pacific/Kiritimati",
            Token(Admin, "admin"))).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var ids = agenda.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).ToList();
        Assert.True(ids.Count >= 6, string.Join(", ", ids));
        Assert.Subset(ids.ToHashSet(), kiritimati.GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("kind").GetString() == "agenda").Select(i => i.GetProperty("id").GetString()).ToHashSet());
    }

    [Theory]
    [InlineData("fi", "Porraskäytävien maalaus", "Kahvila Pikkukuppi")]
    [InlineData("en-GB,en;q=0.8", "Stairwell painting", "Pikkukuppi Café")]
    public async Task The_demo_content_is_in_the_language_asked_for(string language, string title, string customer)
    {
        await DemoAsync(HttpMethod.Post, language: language);
        await using var db = Db();
        Assert.True(await db.Quotations.AnyAsync(q => q.IsDemo && q.Title == title, Ct));
        Assert.True(await db.Customers.AnyAsync(c => c.IsDemo && c.Name == customer, Ct));
        var expected = language[..2];
        Assert.True(await db.Quotations.Where(q => q.IsDemo).AllAsync(q => q.Language == expected, Ct));
    }

    [Fact]
    public async Task Demo_users_cannot_sign_in_or_be_linked_by_single_sign_on()
    {
        await DemoAsync(HttpMethod.Post);
        const string Email = "maija.virtanen@demo.invalid";
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        Assert.Equal(SignInOutcome.InvalidCredentials, (await users.SignInAsync(Email, string.Empty, Ct)).Outcome);
        Assert.NotEqual(SsoLinkOutcome.Success,
            (await users.LinkSingleSignOnAsync("someone-real", Email, emailVerified: true, "Maija", UserRole.Admin, signIn: true, Ct)).Outcome);

        // Even an administrator who activates the user and gives a password does not make it a real account.
        var demo = (await users.ListAsync(Ct)).Single(u => u.Email == Email);
        Assert.True((await users.SetActiveAsync(demo.Id, true, Ct)).Succeeded);
        Assert.True((await users.ResetPasswordAsync(demo.Id, "a long enough password", Ct)).Succeeded);
        Assert.Equal(SignInOutcome.InvalidCredentials, (await users.SignInAsync(Email, "a long enough password", Ct)).Outcome);
        Assert.Equal(SsoLinkOutcome.EmailLinkedToOther,
            (await users.LinkSingleSignOnAsync("someone-real", Email, emailVerified: true, "Maija", UserRole.Admin, signIn: true, Ct)).Outcome);

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, SuiteSummary.Path, Token("someone-real", "admin", Email))).StatusCode);
        var (_, callback) = await SingleSignOnTests.SignInAsync(app, provider, FakeOidcProvider.Person("someone-real", Email, "user"));
        Assert.Equal(HttpStatusCode.Forbidden, callback.StatusCode);
        await using var db = Db();
        Assert.Null((await db.Users.SingleAsync(u => u.Email == Email, Ct)).OidcSubject);
        Assert.False(await db.Users.AnyAsync(u => u.OidcSubject == "someone-real", Ct));
    }
}
