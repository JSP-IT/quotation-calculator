using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Auth;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Pdf;
using QuotationCalculator.Web.Services;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Endpoints;

public static class AppEndpoints
{
    /// <summary>Set by signing out, for the notice on the next sign-in page.</summary>
    public const string SignedOutCookie = "qc_signed_out";

    public static void MapAppEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", () => Results.Text("ok")).AllowAnonymous();

        app.MapPost("/account/logout", async (HttpContext http, SuiteSettings suite, SuiteTokenStore tokens, AppOptions options, [FromForm] string? returnUrl) =>
        {
            var idToken = suite.Enabled ? await SingleSignOn.SessionIdTokenAsync(http) : null;
            // The session's access and refresh tokens for the other apps are discarded with it.
            tokens.Remove(http.User);
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            // The sign-in page shows a notice for it, also when the provider returns to the start page.
            http.Response.Cookies.Append(SignedOutCookie, "1", FlashCookie(http, options, TimeSpan.FromMinutes(5)));
            // A single sign-on session also ends at the provider, which then returns to the start page.
            var endSession = await SingleSignOn.EndSessionUrlAsync(http, suite, idToken);
            return endSession is null ? Results.LocalRedirect("/login") : Results.Redirect(endSession);
        });

        app.MapGet("/culture/{language}", (HttpContext http, string language, string? returnUrl) =>
        {
            if (!Localizer.IsSupported(language))
            {
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unsupported language.");
            }

            LanguageChoice.Remember(http, language);
            return Results.LocalRedirect(SafeReturnUrl(returnUrl));
        }).AllowAnonymous();

        app.MapGet("/branding/theme.css", async (SettingsService settings, CancellationToken ct) =>
        {
            var s = await settings.GetAsync(ct);
            // The colour is validated as #rrggbb when saved, so it is safe to embed.
            return Results.Text($":root{{--accent:{s.AccentColor};}}\n", "text/css");
        }).AllowAnonymous();

        app.MapGet("/branding/logo", async (SettingsService settings, CancellationToken ct) =>
        {
            var s = await settings.GetAsync(ct);
            return s.Logo is null || s.LogoContentType is null ? Results.NotFound() : Results.File(s.Logo, s.LogoContentType);
        }).RequireAuthorization();

        app.MapGet("/quotes/{id:int}/pdf", async (int id, string? lang, bool? download, QuoteService quotes, SettingsService settings, CancellationToken ct) =>
        {
            var quote = await quotes.GetAsync(id, ct);
            if (quote is null)
            {
                return Results.NotFound();
            }

            var language = Localizer.IsSupported(lang) ? lang! : quote.Language;
            var (result, errors) = QuoteMapper.TryCalculate(quote);
            if (result is null)
            {
                return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "The quotation has errors: " + string.Join(", ", errors.Select(e => $"{e.Field} {e.Code}")));
            }

            var pdf = QuotePdfRenderer.Render(quote, result, await settings.GetAsync(ct), language);
            return Results.File(pdf, "application/pdf", download == true ? FileName(quote.Number) : null);
        }).RequireAuthorization();

        // The document of GET /api/suite/export as a file for an administrator's own session, also without single sign-on.
        app.MapGet("/settings/export", async (HttpContext http, IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, CancellationToken ct) =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var document = await SuiteExportData.ExportAsync(db, clock.GetUtcNow(), ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(JsonSerializer.SerializeToUtf8Bytes(document, SuiteExportData.Json), "application/json",
                $"quotation-calculator-{clock.GetLocalNow():yyyy-MM-dd}.json");
        }).RequireAuthorization(policy => policy.RequireRole(AppClaims.AdminRole));
    }

    /// <summary>
    /// With single sign-on only (AUTH_LOCAL_LOGIN=false) there is no first-run setup page and no password sign-in:
    /// people are managed at the provider.
    /// </summary>
    public static IApplicationBuilder UseLocalLoginGuard(this IApplicationBuilder app, SuiteSettings suite)
    {
        ArgumentNullException.ThrowIfNull(suite);
        return suite.LocalLogin
            ? app
            : app.Use(async (context, next) =>
            {
                var path = context.Request.Path;
                if (path.Equals("/setup", StringComparison.OrdinalIgnoreCase)
                    || (path.Equals("/login", StringComparison.OrdinalIgnoreCase) && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                await next();
            });
    }

    /// <summary>Takes the note left by signing out: true once, on the first sign-in page after it.</summary>
    public static bool TakeSignedOut(HttpContext http, AppOptions options)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!http.Request.Cookies.ContainsKey(SignedOutCookie))
        {
            return false;
        }

        http.Response.Cookies.Delete(SignedOutCookie, FlashCookie(http, options, TimeSpan.Zero));
        return true;
    }

    /// <summary>A short-lived HttpOnly cookie for a note between two requests, secure like the session cookie.</summary>
    public static CookieOptions FlashCookie(HttpContext http, AppOptions options, TimeSpan maxAge)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(options);
        return new CookieOptions
        {
            MaxAge = maxAge,
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = options.SecureCookies || http.Request.IsHttps,
            Path = "/",
            IsEssential = true,
        };
    }

    /// <summary>Allows only local paths such as "/quotes/1"; anything else goes to the start page.</summary>
    public static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)
        && !returnUrl.StartsWith("/\\", StringComparison.Ordinal) && !returnUrl.Contains('\n', StringComparison.Ordinal)
            ? returnUrl
            : "/";

    private static string FileName(string number)
    {
        var safe = new string(number.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').ToArray());
        return (safe.Length == 0 ? "quotation" : safe) + ".pdf";
    }
}
