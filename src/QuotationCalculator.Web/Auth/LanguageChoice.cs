using Microsoft.AspNetCore.Localization;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Auth;

/// <summary>
/// The language a person has chosen, with the switch of the app or in JSP-IT Business Suite. The app keeps it in the
/// browser's language cookie; a user has no saved language.
/// </summary>
public static class LanguageChoice
{
    /// <summary>The language when it is one the app has, exactly <c>fi</c> or <c>en</c>; otherwise null.</summary>
    public static string? Known(string? language) => Localizer.IsSupported(language) ? language : null;

    /// <summary>Keeps the language in the browser for a year.</summary>
    public static void Remember(HttpContext http, string language)
    {
        ArgumentNullException.ThrowIfNull(http);
        http.Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(Localizer.CultureFor(language).Name)),
            new CookieOptions { MaxAge = TimeSpan.FromDays(365), HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, Secure = http.Request.IsHttps });
    }
}
