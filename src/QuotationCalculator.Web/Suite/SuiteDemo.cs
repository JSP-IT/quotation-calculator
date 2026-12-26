using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>
/// Whether demo data is stored, how many demo rows there are, and the public addresses of the example records that other
/// apps' example data can point to. The addresses are left out when there are none.
/// </summary>
public sealed record DemoState(bool Present, int Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Records = null);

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
            return await AnswerAsync(db, suite, await SuiteDemoData.CountAsync(db, ct), ct);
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
            var items = await SuiteDemoData.ReplaceAsync(db, user.Id, today, zone, clock.GetUtcNow(), language, ct);
            return await AnswerAsync(db, suite, items, ct);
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
            return await AnswerAsync(db, suite, await SuiteDemoData.CountAsync(db, ct), ct);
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

    /// <summary>The answer, with the address of the example quotation for the club room when it is there and the app knows its own public address.</summary>
    private static async Task<IResult> AnswerAsync(AppDbContext db, SuiteSettings suite, int items, CancellationToken ct)
    {
        Dictionary<string, string>? records = null;
        if (items > 0 && suite.PublicUrl.Length > 0 && await SuiteDemoData.ClubRoomIdAsync(db, ct) is { } id)
        {
            records = new() { ["quotation-clubroom"] = $"{suite.PublicUrl}/quotes/{id}" };
        }

        return Results.Json(new DemoResponse(1, SuiteSummary.App, new DemoState(items > 0, items, records)));
    }
}
