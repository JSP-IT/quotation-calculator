using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Suite;

/// <summary>What came of a search in Price List Builder's catalog.</summary>
public enum CatalogState
{
    /// <summary>The items are in the result (maybe none).</summary>
    Ok,

    /// <summary>The person must sign in again: the session has no usable tokens, or Price List Builder refused the token.</summary>
    SignIn,

    /// <summary>The person has no role in Price List Builder.</summary>
    NoAccess,

    /// <summary>The Price List Builder version has no catalog endpoint.</summary>
    Unsupported,

    /// <summary>Price List Builder did not answer, or answered something else than the catalog.</summary>
    Unavailable,
}

/// <summary>A priced row of a price list in Price List Builder, checked and parsed.</summary>
/// <param name="Price">The price per unit, in <paramref name="Currency"/>, including VAT when <paramref name="VatIncluded"/>.</param>
/// <param name="VatRate">VAT rate in percent, or null when the price list has no VAT information.</param>
/// <param name="Url">An http or https address that opens the price list, or null.</param>
public sealed record CatalogItem(string Id, string ListId, string ListName, string Name, string Description, string Unit, decimal Price,
    string Currency, decimal? VatRate, bool VatIncluded, string? Url);

public sealed record CatalogResult(CatalogState State, IReadOnlyList<CatalogItem> Items)
{
    public static CatalogResult Of(CatalogState state) => new(state, []);
}

/// <summary>
/// Searches the price lists of Price List Builder (<c>GET /api/suite/catalog</c>) as the signed-in person, from the
/// server, with the person's own access token. Price List Builder applies the person's own role and permissions. Its
/// answers are untrusted input: their shape is checked and items that do not fit are left out.
/// </summary>
public sealed partial class PriceListCatalog(SuiteSettings suite, SuiteTokenStore tokens, IHttpClientFactory httpClients, ILogger<PriceListCatalog> logger)
{
    /// <summary>The named HTTP client for calls to the other apps of the suite.</summary>
    public const string HttpClientName = "suite-apps";

    /// <summary>Price List Builder's app id, which is also its client id at the provider.</summary>
    public const string App = "price-list-builder";

    public const string Path = "/api/suite/catalog";
    public const int MaxQueryLength = 100;
    public const int Limit = 20;

    /// <summary>The most items read from one answer: the endpoint's own maximum.</summary>
    public const int MaxItems = 50;

    private const int MaxResponseBytes = 1024 * 1024;

    /// <summary>The search is available: SUITE_CATALOG_URL is set and single sign-on is on.</summary>
    public bool Enabled => suite.CatalogEnabled;

    public Task<CatalogResult> SearchAsync(ClaimsPrincipal user, string? query, CancellationToken ct)
    {
        var q = (query ?? string.Empty).Trim();
        if (q.Length > MaxQueryLength)
        {
            q = q[..MaxQueryLength];
        }

        return FetchAsync(user, $"?q={Uri.EscapeDataString(q)}&limit={Limit.ToString(CultureInfo.InvariantCulture)}", null, ct);
    }

    /// <summary>
    /// The current state of items taken earlier (<c>?ids=</c>), such as the rows of a quotation added from a price list:
    /// the items that still exist, with their prices now. At most <see cref="MaxItems"/> ids are asked; others are left
    /// out. A Price List Builder version without the lookup ignores <c>ids</c> and answers with other items: that is
    /// <see cref="CatalogState.Unsupported"/>, so a missing item never looks removed by mistake.
    /// </summary>
    public async Task<CatalogResult> LookupAsync(ClaimsPrincipal user, IEnumerable<string> ids, CancellationToken ct)
    {
        var asked = LookupIds(ids);
        if (asked.Count == 0)
        {
            return CatalogResult.Of(CatalogState.Ok);
        }

        var query = $"?ids={string.Join(',', asked.Select(Uri.EscapeDataString))}&limit={MaxItems.ToString(CultureInfo.InvariantCulture)}";
        return await FetchAsync(user, query, asked.ToHashSet(StringComparer.Ordinal), ct);
    }

    /// <summary>The ids <see cref="LookupAsync"/> asks about: the valid ones, once each, at most <see cref="MaxItems"/>.</summary>
    public static IReadOnlyList<string> LookupIds(IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return [.. ids.Where(id => IdPattern().IsMatch(id)).Distinct(StringComparer.Ordinal).Take(MaxItems)];
    }

    private async Task<CatalogResult> FetchAsync(ClaimsPrincipal user, string query, HashSet<string>? asked, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!Enabled)
        {
            return CatalogResult.Of(CatalogState.Unsupported);
        }

        var token = await tokens.AccessTokenAsync(user, ct);
        if (token is null)
        {
            return CatalogResult.Of(CatalogState.SignIn);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"{suite.CatalogUrl}{Path}{query}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(Localizer.CurrentLanguage));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(SuiteTokenStore.CallTimeout);
        try
        {
            using var response = await httpClients.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    break;
                case HttpStatusCode.Unauthorized:
                    // Keycloak puts an app into the token's audience only when the person has a role there, so a token
                    // without Price List Builder in it means no role there; signing in again would not help.
                    return CatalogResult.Of(HasAudience(token, App) ? CatalogState.SignIn : CatalogState.NoAccess);
                case HttpStatusCode.Forbidden:
                    return CatalogResult.Of(CatalogState.NoAccess);
                case HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed:
                    return CatalogResult.Of(CatalogState.Unsupported);
                default:
                    LogUnexpected(logger, (int)response.StatusCode);
                    return CatalogResult.Of(CatalogState.Unavailable);
            }

            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                return CatalogResult.Of(CatalogState.Unavailable);
            }

            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, timeout.Token);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            var items = Parse(document.RootElement);
            if (items is null)
            {
                LogMalformed(logger);
                return CatalogResult.Of(CatalogState.Unavailable);
            }

            if (asked is not null && items.Any(i => !asked.Contains(i.Id)))
            {
                LogNoLookup(logger);
                return CatalogResult.Of(CatalogState.Unsupported);
            }

            return new CatalogResult(CatalogState.Ok, items);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            LogUnavailable(logger, e.GetType().Name);
            return CatalogResult.Of(CatalogState.Unavailable);
        }
    }

    /// <summary>
    /// Checks the shape of a catalog answer (contract 1) and reads its items. Returns null when the answer as a whole is
    /// not a catalog; leaves out single items that do not fit, and reads at most <see cref="MaxItems"/>.
    /// </summary>
    public static IReadOnlyList<CatalogItem>? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("contract", out var contract) || contract.ValueKind != JsonValueKind.Number
            || !contract.TryGetInt32(out var version) || version != 1
            || !root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var result = new List<CatalogItem>();
        foreach (var element in items.EnumerateArray().Take(MaxItems))
        {
            if (ParseItem(element) is { } item)
            {
                result.Add(item);
            }
        }

        return result;
    }

    /// <summary>Whether a JWT access token names the client in its audience. False for anything that is not a JWT.</summary>
    public static bool HasAudience(string token, string clientId)
    {
        try
        {
            return new JsonWebTokenHandler().CanReadToken(token) && new JsonWebToken(token).Audiences.Contains(clientId, StringComparer.Ordinal);
        }
        catch (Exception e) when (e is ArgumentException or SecurityTokenException)
        {
            return false;
        }
    }

    private static CatalogItem? ParseItem(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object
            || Text(e, "id", 1, 80) is not { } id || !IdPattern().IsMatch(id)
            || !e.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Object
            || Text(list, "id", 1, 80) is not { } listId
            || Text(list, "name", 1, 200) is not { } listName
            || Text(e, "name", 1, 200) is not { } name
            || Text(e, "description", 0, 2000) is not { } description
            || Text(e, "unit", 0, 40) is not { } unit
            || Text(e, "price", 1, 30) is not { } priceText || !PricePattern().IsMatch(priceText)
            || Text(e, "currency", 3, 3) is not { } currency || !CurrencyPattern().IsMatch(currency)
            || !e.TryGetProperty("vatIncluded", out var included) || included.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return null;
        }

        decimal? vatRate = null;
        if (e.TryGetProperty("vatRate", out var rate) && rate.ValueKind != JsonValueKind.Null)
        {
            if (rate.ValueKind != JsonValueKind.String || !RatePattern().IsMatch(rate.GetString()!))
            {
                return null;
            }

            vatRate = decimal.Parse(rate.GetString()!, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            if (vatRate > 100m)
            {
                return null;
            }
        }

        var price = decimal.Parse(priceText, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return new CatalogItem(id, listId, Clean(listName), Clean(name), Clean(description), Clean(unit), price, currency, vatRate,
            included.ValueKind == JsonValueKind.True, LinkUrl(e));
    }

    /// <summary>A string property of the given length, or null.</summary>
    private static string? Text(JsonElement e, string name, int min, int max) =>
        e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } s
        && s.Length >= min && s.Length <= max && (min == 0 || s.Trim().Length > 0)
            ? s
            : null;

    /// <summary>Only an absolute http or https address is linked; anything else is dropped.</summary>
    private static string? LinkUrl(JsonElement e) =>
        Text(e, "url", 1, 500) is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.AbsoluteUri
            : null;

    /// <summary>One line of plain text: control characters and runs of white space become single spaces.</summary>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    [GeneratedRegex("^[A-Za-z0-9_.:-]{1,80}$")]
    private static partial Regex IdPattern();

    // A decimal string with a dot and at most 4 decimals; never a float such as 1e3.
    [GeneratedRegex("^-?[0-9]{1,15}(\\.[0-9]{1,4})?$")]
    private static partial Regex PricePattern();

    [GeneratedRegex("^[0-9]{1,3}(\\.[0-9]{1,4})?$")]
    private static partial Regex RatePattern();

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyPattern();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Price List Builder answered the catalog search with {Status}")]
    private static partial void LogUnexpected(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Price List Builder's catalog answer does not have the expected shape")]
    private static partial void LogMalformed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Price List Builder is not reachable: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "This version of Price List Builder cannot look up catalog items by id")]
    private static partial void LogNoLookup(ILogger logger);
}
