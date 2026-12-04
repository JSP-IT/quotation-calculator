using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace QuotationCalculator.Web.Data;

public static class DatabaseInitializer
{
    /// <summary>Applies migrations, creates the settings row and, if asked, demo data in an empty database.</summary>
    public static async Task InitializeAsync(IServiceProvider services, bool seedDemoData, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.MigrateAsync(ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);

        if (!await db.Settings.AnyAsync(ct))
        {
            db.Settings.Add(new CompanySettings());
            await db.SaveChangesAsync(ct);
        }

        if (seedDemoData && !await db.Users.AnyAsync(ct))
        {
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();
            var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
            await DemoData.SeedAsync(db, clock, hasher, includeUsers: true, ct);
        }
    }
}
