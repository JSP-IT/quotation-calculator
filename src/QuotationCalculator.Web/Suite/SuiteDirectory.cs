using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>
/// One organization in an app's directory (integration contract 1): a customer here, a partner in Contract Reminder.
/// Missing details are empty strings.
/// </summary>
public sealed record DirectoryEntry(string Id, string Name, string BusinessId, string ContactPerson, string Email, string Phone, string Address, string Url);

/// <summary>The answer of <c>GET /api/suite/directory</c>. <c>Name</c> is the app's name in the asked language.</summary>
public sealed record DirectoryResponse(int Contract, string App, string Name, IReadOnlyList<DirectoryEntry> Items);

/// <summary>
/// The directory endpoint: the customers, for another app of the suite to fill in its own form, such as a new partner in
/// Contract Reminder. Read only; every signed-in user of the quotation tool sees every customer.
/// </summary>
public static class SuiteDirectory
{
    public const string Path = "/api/suite/directory";
    public const int MaxQueryLength = 100;
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;

    public static void MapSuiteDirectory(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, SettingsService settings, CustomerService customers,
            string? q, string? limit, CancellationToken ct) =>
        {
            var (user, language, error) = await SuiteSummary.AuthorizeAsync(http, suite, users, settings, ct);
            if (user is null)
            {
                return error;
            }

            var query = (q ?? string.Empty).Trim();
            if (query.Length > MaxQueryLength)
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "validation", $"q must be at most {MaxQueryLength} characters.");
            }

            var count = DefaultLimit;
            if (limit is not null && (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out count) || count is < 1 or > MaxLimit))
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "validation", $"limit must be a whole number from 1 to {MaxLimit}.");
            }

            var items = Items(await customers.AllAsync(ct), query, count, suite.PublicUrl);
            return Results.Json(new DirectoryResponse(1, SuiteSummary.App, Localizer.Get(language, "app.name"), items));
        }).AllowAnonymous();

    /// <summary>
    /// The customers whose name, business ID, contact person or e-mail contains the text (any case), sorted by name.
    /// </summary>
    public static List<DirectoryEntry> Items(IEnumerable<Customer> customers, string query, int limit, string publicUrl)
    {
        ArgumentNullException.ThrowIfNull(customers);
        ArgumentNullException.ThrowIfNull(query);
        bool Has(string? value) => value is not null && value.Contains(query, StringComparison.OrdinalIgnoreCase);
        return
        [
            .. customers
                .Where(c => query.Length == 0 || Has(c.Name) || Has(c.BusinessId) || Has(c.ContactPerson) || Has(c.Email))
                .OrderBy(c => c.Name, StringComparer.InvariantCultureIgnoreCase)
                .ThenBy(c => c.Id)
                .Take(limit)
                .Select(c => new DirectoryEntry(
                    $"customer:{c.Id.ToString(CultureInfo.InvariantCulture)}",
                    SuiteFeed.Limit(c.Name, 200),
                    SuiteFeed.Limit(c.BusinessId ?? string.Empty, 50),
                    SuiteFeed.Limit(c.ContactPerson ?? string.Empty, 150),
                    c.Email?.Length is > 0 and <= 255 ? c.Email : string.Empty,
                    SuiteFeed.Limit(c.Phone ?? string.Empty, 50),
                    SuiteFeed.Limit(c.Address ?? string.Empty, 500),
                    $"{publicUrl}/customers?edit={c.Id.ToString(CultureInfo.InvariantCulture)}")),
        ];
    }
}

/// <summary>What came of a search in another app's directory.</summary>
public enum DirectoryState
{
    /// <summary>The entries are in the result (maybe none).</summary>
    Ok,

    /// <summary>The session has no usable tokens, or the other app did not accept the token: sign in again.</summary>
    SignIn,

    /// <summary>The person has no role in the other app.</summary>
    NoAccess,

    /// <summary>The other app has no directory endpoint.</summary>
    Unsupported,

    /// <summary>The other app did not answer, or answered something else than a directory.</summary>
    Unavailable,
}

/// <param name="App">The other app's id, such as "contract-reminder".</param>
/// <param name="AppName">The other app's name in the person's language.</param>
public sealed record DirectoryResult(DirectoryState State, string App, string AppName, IReadOnlyList<DirectoryEntry> Items)
{
    public static DirectoryResult Of(DirectoryState state) => new(state, string.Empty, string.Empty, []);
}

/// <summary>An entry chosen from another app's directory, with the app it came from.</summary>
public sealed record DirectoryPick(DirectoryEntry Entry, string App, string AppName);

/// <summary>
/// Searches the directory of the app in SUITE_DIRECTORY_URL (<c>GET /api/suite/directory</c>), such as Contract
/// Reminder's partners, as the signed-in person, from the server, with the person's own access token. The other app
/// applies the person's own role. Its answers are untrusted input: their shape is checked and entries that do not fit
/// are left out.
/// </summary>
public sealed partial class SuiteDirectoryLookup(SuiteSettings suite, SuiteTokenStore tokens, IHttpClientFactory httpClients,
    ILogger<SuiteDirectoryLookup> logger)
{
    public const int Limit = 20;
    private const int MaxResponseBytes = 1024 * 1024;

    /// <summary>The search is available: SUITE_DIRECTORY_URL is set and single sign-on is on.</summary>
    public bool Enabled => suite.DirectoryEnabled;

    public async Task<DirectoryResult> SearchAsync(ClaimsPrincipal user, string? query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!Enabled)
        {
            return DirectoryResult.Of(DirectoryState.Unsupported);
        }

        var q = (query ?? string.Empty).Trim();
        if (q.Length > SuiteDirectory.MaxQueryLength)
        {
            q = q[..SuiteDirectory.MaxQueryLength];
        }

        var token = await tokens.AccessTokenAsync(user, ct);
        if (token is null)
        {
            return DirectoryResult.Of(DirectoryState.SignIn);
        }

        var uri = new Uri($"{suite.DirectoryUrl}{SuiteDirectory.Path}?q={Uri.EscapeDataString(q)}&limit={Limit.ToString(CultureInfo.InvariantCulture)}");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(Localizer.CurrentLanguage));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(SuiteTokenStore.CallTimeout);
        try
        {
            using var response = await httpClients.CreateClient(PriceListCatalog.HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    break;
                case HttpStatusCode.Unauthorized:
                    // The token was just checked or renewed, so the other app most likely does not have the person in
                    // its audience; which app that is cannot be told from the address, so the person is told both.
                    return DirectoryResult.Of(DirectoryState.SignIn);
                case HttpStatusCode.Forbidden:
                    return DirectoryResult.Of(DirectoryState.NoAccess);
                case HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed:
                    return DirectoryResult.Of(DirectoryState.Unsupported);
                default:
                    LogUnexpected(logger, (int)response.StatusCode);
                    return DirectoryResult.Of(DirectoryState.Unavailable);
            }

            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                return DirectoryResult.Of(DirectoryState.Unavailable);
            }

            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, timeout.Token);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            if (Parse(document.RootElement) is not { } result)
            {
                LogMalformed(logger);
                return DirectoryResult.Of(DirectoryState.Unavailable);
            }

            return result;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            LogUnavailable(logger, e.GetType().Name);
            return DirectoryResult.Of(DirectoryState.Unavailable);
        }
    }

    /// <summary>
    /// Checks the shape of a directory answer (contract 1) and reads its entries. Returns null when the answer as a whole
    /// is not a directory; leaves out single entries that do not fit, and reads at most <see cref="SuiteDirectory.MaxLimit"/>.
    /// </summary>
    public static DirectoryResult? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("contract", out var contract) || contract.ValueKind != JsonValueKind.Number
            || !contract.TryGetInt32(out var version) || version != 1
            || Text(root, "app", 1, 40) is not { } app || !AppPattern().IsMatch(app)
            || !root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var name = SuiteApps.Known(app, Localizer.CurrentLanguage)
            ?? (Text(root, "name", 1, 100) is { } given && PriceListCatalog.Clean(given) is { Length: > 0 } clean ? clean : app);
        var entries = new List<DirectoryEntry>();
        foreach (var element in items.EnumerateArray().Take(SuiteDirectory.MaxLimit))
        {
            if (ParseEntry(element) is { } entry)
            {
                entries.Add(entry);
            }
        }

        return new DirectoryResult(DirectoryState.Ok, app, name, entries);
    }

    private static DirectoryEntry? ParseEntry(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object
            || Text(e, "id", 1, 80) is not { } id || !ContractLinks.ValidRef(id)
            || Text(e, "name", 1, 200) is not { } name || PriceListCatalog.Clean(name).Length == 0
            || Text(e, "url", 1, 500) is not { } url || !ContractLinks.ValidUrl(url))
        {
            return null;
        }

        string Optional(string property, int max) => Text(e, property, 0, max) is { } value ? PriceListCatalog.Clean(value) : string.Empty;
        var address = Text(e, "address", 0, 500) is { } a ? CleanLines(a) : string.Empty;
        return new DirectoryEntry(id, PriceListCatalog.Clean(name), Optional("businessId", 50), Optional("contactPerson", 150),
            Optional("email", 255), Optional("phone", 50), address, new Uri(url).AbsoluteUri);
    }

    /// <summary>A string property of the given length, or null.</summary>
    private static string? Text(JsonElement e, string name, int min, int max) =>
        e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } s
        && s.Length >= min && s.Length <= max
            ? s
            : null;

    /// <summary>An address keeps its lines; each line is cleaned, empty lines are dropped.</summary>
    private static string CleanLines(string text) =>
        string.Join('\n', text.Split('\n').Select(PriceListCatalog.Clean).Where(l => l.Length > 0));

    [GeneratedRegex("^[a-z0-9-]{1,40}$")]
    private static partial Regex AppPattern();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The directory app answered the search with {Status}")]
    private static partial void LogUnexpected(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The directory answer does not have the expected shape")]
    private static partial void LogMalformed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The directory app is not reachable: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}
