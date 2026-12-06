using System.Text.Encodings.Web;
using System.Text.Unicode;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Suite;

/// <summary>The page shown when single sign-on does not succeed: a plain document with a translated message.</summary>
public static class SsoErrorPage
{
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    public static async Task WriteAsync(HttpContext http, int statusCode, string message)
    {
        ArgumentNullException.ThrowIfNull(http);
        var language = Localizer.CurrentLanguage;
        var e = Encoder;
        var title = Localizer.Get(language, "sso.errorTitle");
        http.Response.StatusCode = statusCode;
        http.Response.ContentType = "text/html; charset=utf-8";
        http.Response.Headers.CacheControl = "no-store";
        await http.Response.WriteAsync($"""
            <!DOCTYPE html>
            <html lang="{language}">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <meta name="color-scheme" content="light dark" />
                <title>{e.Encode(title)} · {e.Encode(Localizer.Get(language, "app.name"))}</title>
                <link rel="icon" href="/favicon.svg" type="image/svg+xml" />
                <link rel="stylesheet" href="/app.css" />
                <link rel="stylesheet" href="/branding/theme.css" />
            </head>
            <body>
                <main class="auth-page" id="main">
                    <div class="auth-card">
                        <h1>{e.Encode(title)}</h1>
                        <div class="alert alert-error" role="alert">{e.Encode(message)}</div>
                        <a class="button primary wide" href="/login">{e.Encode(Localizer.Get(language, "sso.backToSignIn"))}</a>
                    </div>
                </main>
            </body>
            </html>
            """, http.RequestAborted);
    }
}
