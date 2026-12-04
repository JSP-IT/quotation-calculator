using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace QuotationCalculator.Web.Tests;

/// <summary>A migrated SQLite database in a temporary file with the application services on top of it.</summary>
public sealed class TestServices : IAsyncDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "qc-tests-" + Guid.NewGuid().ToString("N"));

    public TestServices()
    {
        Directory.CreateDirectory(directory);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory, "test.db")};Pooling=False")
            .Options;
        DbFactory = new Factory(options);
        using (var db = DbFactory.CreateDbContext())
        {
            db.Database.Migrate();
            db.Settings.Add(new CompanySettings { CompanyName = "Test Oy" });
            db.SaveChanges();
        }

        Settings = new SettingsService(DbFactory);
        Customers = new CustomerService(DbFactory, Clock);
        Quotes = new QuoteService(DbFactory, Settings, Clock);
        Users = new UserService(DbFactory, Hasher, Clock);
    }

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 3, 15, 10, 0, 0, TimeSpan.Zero));
    public IDbContextFactory<AppDbContext> DbFactory { get; }
    public PasswordHasher<AppUser> Hasher { get; } = new();
    public SettingsService Settings { get; }
    public CustomerService Customers { get; }
    public QuoteService Quotes { get; }
    public UserService Users { get; }

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        await Task.Yield();
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // A file may still be locked on Windows; the temp directory is cleaned up by the OS eventually.
        }
    }

    public static Quotation SampleQuote(string title = "Kitchen renovation") => new()
    {
        Title = title,
        IssueDate = new DateOnly(2026, 3, 15),
        ValidUntil = new DateOnly(2026, 4, 14),
        Language = "en",
        CurrencyCode = "EUR",
        CurrencyDecimals = 2,
        DiscountType = DiscountType.Percent,
        DiscountValue = 10m,
        Lines =
        [
            new QuoteLine { SortOrder = 0, Kind = LineKind.Material, Description = "Cabinets", Quantity = 4m, Unit = "pcs", UnitCost = 200m, Pricing = PricingMethod.Markup, PricingValue = 25m, VatRatePercent = 24m },
            new QuoteLine { SortOrder = 1, Kind = LineKind.Labor, Description = "Installation", Quantity = 10m, Unit = "h", UnitCost = 30m, Pricing = PricingMethod.FixedPrice, PricingValue = 55m, VatRatePercent = 24m },
        ],
    };

    private sealed class Factory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }
}

public sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
