using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Net.Http.Headers;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>One number on the JSP Business Suite dashboard.</summary>
public sealed record SummaryItem(string Id, string Label, int Value, string Tone, string Url);

/// <summary>The answer of <c>GET /api/suite/summary</c> (integration contract 1).</summary>
public sealed record SummaryResponse(int Contract, string App, IReadOnlyList<SummaryItem> Items);

public static class SuiteSummary
{
    public const string Path = "/api/suite/summary";
    public const string App = "quotation-calculator";

    public static void MapSuiteSummary(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, QuoteService quotes, SettingsService settings,
            CancellationToken ct) =>
        {
            // Plain API answers: no friendly error pages instead of the status codes.
            if (http.Features.Get<IStatusCodePagesFeature>() is { } pages)
            {
                pages.Enabled = false;
            }

            if (!suite.Enabled)
            {
                return Results.NotFound();
            }

            http.Response.Headers.CacheControl = "no-store";
            var result = await http.AuthenticateAsync(SingleSignOn.BearerScheme);
            if (!result.Succeeded)
            {
                if (result.Failure is not null && SingleSignOn.IsUnavailable(result.Failure))
                {
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The single sign-on provider is not reachable.");
                }

                http.Response.Headers.WWWAuthenticate = result.None ? "Bearer" : "Bearer error=\"invalid_token\"";
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: result.None ? "A bearer token is required." : "The token is not valid.");
            }

            var identity = SsoIdentity.FromClaims(result.Principal, suite.ClientId);
            if (identity is null)
            {
                http.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "The token has no subject.");
            }

            // The role comes from the access token; a new user may be created, as at a sign-in.
            var (user, _, _) = await SingleSignOn.ResolveAsync(users, identity, signIn: false, ct);
            if (user is null)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "No access to this app.");
            }

            var language = Language(http.Request.Headers.AcceptLanguage.ToString(), (await settings.GetAsync(ct)).DefaultLanguage);
            return Results.Json(new SummaryResponse(1, App, Items(await quotes.ListAsync(ct: ct), quotes.Today, language, suite.PublicUrl)));
        }).AllowAnonymous();

    /// <summary>
    /// The numbers, counted from the quotations the person can see. Every signed-in user of the quotation tool sees
    /// every quotation, so the numbers are the same for both roles.
    /// </summary>
    public static List<SummaryItem> Items(IReadOnlyList<QuoteSummary> quotes, DateOnly today, string language, string publicUrl)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        int Count(Func<QuoteSummary, bool> predicate) => quotes.Count(predicate);
        SummaryItem Item(string id, string labelKey, int value, string tone, string query) =>
            new(id, Localizer.Get(language, labelKey), value, value == 0 ? "neutral" : tone, publicUrl + "/quotes?status=" + query);

        return
        [
            Item("drafts", "suite.drafts", Count(q => q.Status == QuoteStatus.Draft), "neutral", nameof(QuoteStatus.Draft)),
            Item("awaiting_answer", "suite.awaitingAnswer", Count(q => QuoteService.InView(q, QuoteView.AwaitingAnswer, today)), "neutral",
                nameof(QuoteView.AwaitingAnswer)),
            Item("expiring_soon", "suite.expiringSoon", Count(q => QuoteService.InView(q, QuoteView.ExpiringSoon, today)), "warning",
                nameof(QuoteView.ExpiringSoon)),
            Item("accepted_this_month", "suite.acceptedThisMonth", Count(q => QuoteService.InView(q, QuoteView.AcceptedThisMonth, today)), "good",
                nameof(QuoteView.AcceptedThisMonth)),
        ];
    }

    /// <summary>Finnish or English from an Accept-Language header, by preference; otherwise the fallback.</summary>
    public static string Language(string? acceptLanguage, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(acceptLanguage) && StringWithQualityHeaderValue.TryParseList([acceptLanguage], out var values))
        {
            foreach (var value in values.Where(v => (v.Quality ?? 1) > 0).OrderByDescending(v => v.Quality ?? 1))
            {
                var language = value.Value.ToString().Split('-')[0].ToLowerInvariant();
                if (Localizer.IsSupported(language))
                {
                    return language;
                }
            }
        }

        return Localizer.IsSupported(fallback) ? fallback : Localizer.Finnish;
    }
}
