using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>Whether the suite's demo data is stored, and how many demo rows there are.</summary>
public sealed record DemoState(bool Present, int Items);

/// <summary>The answer of <c>GET</c>, <c>POST</c> and <c>DELETE /api/suite/demo</c> (integration contract 1).</summary>
public sealed record DemoResponse(int Contract, string App, DemoState Demo);

/// <summary>
/// The suite's demo data button: <c>GET</c> tells whether the demo data is there (any role), <c>POST</c> adds a fresh
/// set and <c>DELETE</c> removes it (administrators only). See <see cref="SuiteDemoData"/>.
/// </summary>
public static class SuiteDemo
{
    public const string Path = "/api/suite/demo";

    private const string Refusal = "Only an administrator can change the demo data.";

    public static void MapSuiteDemo(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, SettingsService settings,
            IDbContextFactory<AppDbContext> dbFactory, CancellationToken ct) =>
        {
            var (user, _, error) = await SuiteSummary.AuthorizeAsync(http, suite, users, settings, ct);
            if (user is null)
            {
                return error;
            }

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            return Answer(await SuiteDemoData.CountAsync(db, ct));
        }).AllowAnonymous();

        // POST /api/suite/demo?tz=Europe/Helsinki: the dates are relative to today in the zone (by default the server's).
        app.MapPost(Path, async (HttpContext http, SuiteSettings suite, UserService users, SettingsService settings,
            IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, string? tz, CancellationToken ct) =>
        {
            var (user, language, error) = await AuthorizeAdminAsync(http, suite, users, settings, Refusal, ct);
            if (user is null)
            {
                return error;
            }

            if (!SuiteFeed.TryGetDay(null, tz, clock, out var today, out var zone, out var problem))
            {
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: problem);
            }

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            return Answer(await SuiteDemoData.ReplaceAsync(db, user.Id, today, zone, clock.GetUtcNow(), language, ct));
        }).AllowAnonymous();

        app.MapDelete(Path, async (HttpContext http, SuiteSettings suite, UserService users, SettingsService settings,
            IDbContextFactory<AppDbContext> dbFactory, CancellationToken ct) =>
        {
            var (user, _, error) = await AuthorizeAdminAsync(http, suite, users, settings, Refusal, ct);
            if (user is null)
            {
                return error;
            }

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            await SuiteDemoData.RemoveAsync(db, ct);
            return Answer(await SuiteDemoData.CountAsync(db, ct));
        }).AllowAnonymous();
    }

    /// <summary>The checks of the suite endpoints, and 403 for anyone but an administrator.</summary>
    internal static async Task<(AppUser? User, string Language, IResult Error)> AuthorizeAdminAsync(HttpContext http, SuiteSettings suite,
        UserService users, SettingsService settings, string refusal, CancellationToken ct)
    {
        var (user, language, error) = await SuiteSummary.AuthorizeAsync(http, suite, users, settings, ct);
        return user is { Role: not UserRole.Admin }
            ? (null, language, Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: refusal))
            : (user, language, error);
    }

    private static IResult Answer(int items) => Results.Json(new DemoResponse(1, SuiteSummary.App, new DemoState(items > 0, items)));
}
