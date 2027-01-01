using System.Globalization;

namespace QuotationCalculator.Web.Localization;

/// <summary>
/// Finnish and English user-interface texts. The language follows <see cref="CultureInfo.CurrentUICulture"/>, which the
/// request localization middleware sets from the language cookie; documents ask for a language explicitly.
/// </summary>
public sealed class Localizer
{
    public const string Finnish = "fi";
    public const string English = "en";
    public static readonly IReadOnlyList<string> Languages = [Finnish, English];

    public static string CurrentLanguage =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == Finnish ? Finnish : English;

    public string this[string key] => Get(CurrentLanguage, key);

    public string this[string key, params object?[] args] =>
        string.Format(CultureInfo.CurrentCulture, Get(CurrentLanguage, key), args);

    /// <summary>A text that counts something, the count as its first placeholder: "key.one" when there is one, otherwise "key".</summary>
    public string Count(string key, int count, params object?[] args) =>
        this[count == 1 ? key + ".one" : key, [count, .. args]];

    public static string Get(string language, string key)
    {
        var table = language == Finnish ? Strings.Fi : Strings.En;
        return table.TryGetValue(key, out var value) ? value : key;
    }

    public static string Format(string language, string key, params object?[] args) =>
        string.Format(CultureFor(language), Get(language, key), args);

    public static bool IsSupported(string? language) => language is Finnish or English;

    public static CultureInfo CultureFor(string language) =>
        CultureInfo.GetCultureInfo(language == Finnish ? "fi-FI" : "en-GB");
}
