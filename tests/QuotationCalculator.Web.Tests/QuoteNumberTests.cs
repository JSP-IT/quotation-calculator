using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace QuotationCalculator.Web.Tests;

/// <summary>A quotation number that was given once is never given again.</summary>
public sealed class QuoteNumberTests : IAsyncLifetime
{
    private readonly TestServices s = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => s.DisposeAsync();

    private async Task<(int Id, string Number)> SaveAsync(int year = 2026)
    {
        var quote = TestServices.SampleQuote();
        quote.IssueDate = new DateOnly(year, 3, 15);
        quote.ValidUntil = new DateOnly(year, 4, 14);
        var saved = await s.Quotes.SaveAsync(quote, null, Ct);
        Assert.True(saved.Succeeded);
        return (saved.Value, (await s.Quotes.GetAsync(saved.Value, Ct))!.Number);
    }

    private async Task<List<(string, int, int)>> GivenAsync()
    {
        await using var db = await s.DbFactory.CreateDbContextAsync(Ct);
        return [.. (await db.QuoteNumbers.OrderBy(n => n.Prefix).ThenBy(n => n.Year).ToListAsync(Ct)).Select(n => (n.Prefix, n.Year, n.Highest))];
    }

    [Fact]
    public async Task The_number_of_a_deleted_quotation_is_not_given_again()
    {
        var first = await SaveAsync();
        var newest = await SaveAsync();
        Assert.Equal(("Q-2026-0001", "Q-2026-0002"), (first.Number, newest.Number));
        Assert.True(await s.Quotes.DeleteAsync(newest.Id, Ct));
        var next = await SaveAsync();
        Assert.Equal("Q-2026-0003", next.Number);

        // Also when none is left, and for a copy.
        Assert.True(await s.Quotes.DeleteAsync(next.Id, Ct));
        var copy = await s.Quotes.DuplicateAsync(first.Id, null, "(copy)", Ct);
        Assert.Equal("Q-2026-0004", (await s.Quotes.GetAsync(copy.Value, Ct))!.Number);
        Assert.True(await s.Quotes.DeleteAsync(copy.Value, Ct));
        Assert.True(await s.Quotes.DeleteAsync(first.Id, Ct));
        Assert.Equal("Q-2026-0005", (await SaveAsync()).Number);
    }

    [Fact]
    public async Task Each_year_and_prefix_has_its_own_numbers()
    {
        await SaveAsync();
        var nextYear = await SaveAsync(2027);
        Assert.Equal("Q-2027-0001", nextYear.Number);
        Assert.True(await s.Quotes.DeleteAsync(nextYear.Id, Ct));
        Assert.Equal("Q-2027-0002", (await SaveAsync(2027)).Number);
        Assert.Equal("Q-2026-0002", (await SaveAsync()).Number);

        await PrefixAsync("T");
        Assert.Equal("T-2026-0001", (await SaveAsync()).Number);
        await PrefixAsync("Q");
        Assert.Equal("Q-2026-0003", (await SaveAsync()).Number);
        Assert.Equal([("Q", 2026, 3), ("Q", 2027, 2), ("T", 2026, 1)], await GivenAsync());

        async Task PrefixAsync(string prefix)
        {
            var settings = await s.Settings.GetAsync(Ct);
            settings.QuoteNumberPrefix = prefix;
            Assert.True((await s.Settings.SaveAsync(settings, Ct)).Succeeded);
        }
    }

    [Fact]
    public async Task People_who_save_at_the_same_moment_get_different_numbers()
    {
        Assert.True(await s.Quotes.DeleteAsync((await SaveAsync()).Id, Ct));
        var saved = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => SaveAsync(), Ct)));
        Assert.Equal(Enumerable.Range(2, 6).Select(n => $"Q-2026-{n:0000}"), saved.Select(q => q.Number).Order());
    }

    [Fact]
    public async Task An_upgraded_database_goes_on_after_its_quotations()
    {
        for (var i = 0; i < 3; i++)
        {
            await SaveAsync();
        }

        var newest = await SaveAsync(2027);
        await using (var db = await s.DbFactory.CreateDbContextAsync(Ct))
        {
            // As the earlier version left it: no table, a demo quotation, numbers of other forms and one of five digits.
            foreach (var (number, demo) in new[] { ("DEMO-Q-2026-0020", true), ("T2-2026-10001", false), ("By hand", false), ("2026-7", false), ("Q-2026-", false), ("Q-2026-9999999999", false) })
            {
                db.Quotations.Add(new Quotation { Number = number, Title = number, IsDemo = demo, Language = "en", CurrencyCode = "EUR" });
            }

            await db.SaveChangesAsync(Ct);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("TimesheetProjects", Ct);
            await migrator.MigrateAsync(cancellationToken: Ct);
        }

        Assert.Equal([("Q", 2026, 3), ("Q", 2027, 1), ("T2", 2026, 10001)], await GivenAsync());
        Assert.True(await s.Quotes.DeleteAsync(newest.Id, Ct));
        Assert.Equal("Q-2027-0002", (await SaveAsync(2027)).Number);
        Assert.Equal("Q-2026-0004", (await SaveAsync()).Number);
    }

    [Fact]
    public async Task The_sample_quotations_count_as_given()
    {
        await using (var db = await s.DbFactory.CreateDbContextAsync(Ct))
        {
            await DemoData.SeedAsync(db, s.Clock, s.Hasher, includeUsers: true, "en", Ct);
        }

        var newest = Assert.Single(await s.Quotes.ListAsync("Q-2026-0003", ct: Ct));
        Assert.True(await s.Quotes.DeleteAsync(newest.Id, Ct));
        Assert.Equal("Q-2026-0004", (await SaveAsync()).Number);
    }
}
