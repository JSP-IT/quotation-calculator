using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>
/// One organization in an app's directory (integration contract 1): a customer here, a partner in Contract Reminder.
/// Missing details are empty strings. The last five are optional parts of the contract, which only some apps give.
/// </summary>
/// <param name="BillingAddress">The address for invoices, empty when it is the same as the address, or null when the app does not tell it.</param>
/// <param name="Kind">"organization" (also when missing) or "person".</param>
/// <param name="Archived">The record is archived. Only an answer to <c>ids</c> has such records.</param>
/// <param name="MergedFrom">The ids of records that were merged into this one.</param>
public sealed record DirectoryEntry(string Id, string Name, string BusinessId, string ContactPerson, string Email, string Phone, string Address, string Url,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BillingAddress = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Kind = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CustomerNumber = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Archived = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? MergedFrom = null);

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

    /// <summary>The most ids in one request.</summary>
    public const int MaxIds = 50;

    public static readonly string LimitProblem = $"limit must be a whole number from 1 to {MaxLimit}.";

    public static void MapSuiteDirectory(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, async (HttpContext http, SuiteSettings suite, UserService users, SettingsService settings, CustomerService customers,
            string? q, string? ids, string? limit, CancellationToken ct) =>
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

            var asked = ids?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
            if (asked is not null && (asked.Count is 0 or > MaxIds || !asked.All(ContractLinks.ValidRef)))
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "validation", $"ids must be 1 to {MaxIds} ids separated by commas.");
            }

            if (!TryGetLimit(limit, asked is null ? DefaultLimit : MaxLimit, out var count))
            {
                return SuiteSummary.Error(StatusCodes.Status400BadRequest, "validation", LimitProblem);
            }

            var all = await customers.AllAsync(ct);
            var items = asked is null
                ? Items(all, query, count, suite.PublicUrl)
                : Items(all.Where(c => asked.Contains(Ref(c.Id))), string.Empty, count, suite.PublicUrl);
            return Results.Json(new DirectoryResponse(1, SuiteSummary.App, Localizer.Get(language, "app.name"), items));
        }).AllowAnonymous();

    /// <summary>Reads the optional <c>limit</c>, a whole number from 1 to <see cref="MaxLimit"/>.</summary>
    public static bool TryGetLimit(string? value, int fallback, out int limit)
    {
        limit = fallback;
        return value is null || (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out limit) && limit is >= 1 and <= MaxLimit);
    }

    /// <summary>The id by which the other apps know a customer of this app.</summary>
    public static string Ref(int customerId) => $"customer:{customerId.ToString(CultureInfo.InvariantCulture)}";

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
                    Ref(c.Id),
                    SuiteFeed.Limit(c.Name, 200),
                    SuiteFeed.Limit(c.BusinessId ?? string.Empty, 50),
                    SuiteFeed.Limit(c.ContactPerson ?? string.Empty, 150),
                    c.Email?.Length is > 0 and <= 255 ? c.Email : string.Empty,
                    SuiteFeed.Limit(c.Phone ?? string.Empty, 50),
                    SuiteFeed.Limit(c.Address ?? string.Empty, 500),
                    $"{publicUrl}/customers?edit={c.Id.ToString(CultureInfo.InvariantCulture)}",
                    string.IsNullOrEmpty(c.BillingAddress) ? null : SuiteFeed.Limit(c.BillingAddress, 500))),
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

/// <param name="App">The other app's id, such as "contract-reminder", or empty when it did not answer and its address does not tell.</param>
/// <param name="AppName">The other app's name in the person's language, or its host name when nothing else tells it.</param>
public sealed record DirectoryResult(DirectoryState State, string App, string AppName, IReadOnlyList<DirectoryEntry> Items);

/// <summary>The current details of the record that a customer was copied from.</summary>
/// <param name="Entry">The record, or null when the app does not have it any more or the person may not see it.</param>
public sealed record DirectoryRecord(DirectoryState State, string AppName, DirectoryEntry? Entry = null);

/// <summary>An entry chosen from another app's directory, with the app it came from.</summary>
public sealed record DirectoryPick(DirectoryEntry Entry, string App, string AppName);

/// <summary>
/// Searches the directories of the apps in SUITE_DIRECTORY_URL (<c>GET /api/suite/directory</c>), such as Customer
/// Management's customers and Contract Reminder's partners, as the signed-in person, from the server, with the person's
/// own access token. Every app applies the person's own role, and one that does not answer does not hide the others.
/// The answers are untrusted input: their shape is checked and entries that do not fit are left out.
/// </summary>
public sealed partial class SuiteDirectoryLookup(SuiteSettings suite, SuiteTokenStore tokens, IHttpClientFactory httpClients,
    ILogger<SuiteDirectoryLookup> logger)
{
    public const int Limit = 20;
    private const int MaxResponseBytes = 1024 * 1024;

    /// <summary>The search is available: SUITE_DIRECTORY_URL is set and single sign-on is on.</summary>
    public bool Enabled => suite.DirectoryEnabled;

    /// <summary>
    /// Asks every app at the same time. The results are in the order of the setting, one for each app; without usable
    /// tokens there is one result that tells to sign in.
    /// </summary>
    public async Task<IReadOnlyList<DirectoryResult>> SearchAsync(ClaimsPrincipal user, string? query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        var q = (query ?? string.Empty).Trim();
        if (q.Length > SuiteDirectory.MaxQueryLength)
        {
            q = q[..SuiteDirectory.MaxQueryLength];
        }

        return await AskAsync(user, suite.DirectoryUrls, $"?q={Uri.EscapeDataString(q)}&limit={Limit.ToString(CultureInfo.InvariantCulture)}", ct);
    }

    /// <summary>
    /// The current details of a record by its id (<c>ids</c>), for comparing a customer with the record it was copied
    /// from. A record that was merged into another gives the remaining one.
    /// </summary>
    public async Task<DirectoryRecord> FindAsync(ClaimsPrincipal user, string app, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        var name = SuiteApps.Name(app, Localizer.CurrentLanguage);

        // An address whose host name tells another app is not asked.
        var urls = suite.DirectoryUrls.Where(u => SuiteApps.FromAddress(u) is not { } known || known == app).ToList();
        var results = await AskAsync(user, urls, $"?ids={Uri.EscapeDataString(id)}", ct);
        if (results.FirstOrDefault(r => r.State == DirectoryState.Ok && r.App == app) is { } answer)
        {
            // An older version ignores the ids and answers with other records too.
            return answer.Items.All(e => Is(e, id))
                ? new DirectoryRecord(DirectoryState.Ok, answer.AppName, answer.Items.FirstOrDefault(e => e.Id == id) ?? (answer.Items.Count > 0 ? answer.Items[0] : null))
                : new DirectoryRecord(DirectoryState.Unsupported, answer.AppName);
        }

        // Without an answer of the app: the reason of the address that is the app, or may be.
        var failed = results.FirstOrDefault(r => r.State != DirectoryState.Ok && r.App == app) ?? results.FirstOrDefault(r => r.State != DirectoryState.Ok);
        return new DirectoryRecord(failed?.State ?? DirectoryState.Unsupported, name);

        static bool Is(DirectoryEntry entry, string id) => entry.Id == id || entry.MergedFrom?.Contains(id, StringComparer.Ordinal) == true;
    }

    private async Task<IReadOnlyList<DirectoryResult>> AskAsync(ClaimsPrincipal user, IReadOnlyList<string> urls, string query, CancellationToken ct)
    {
        if (!Enabled)
        {
            return [];
        }

        var token = await tokens.AccessTokenAsync(user, ct);
        return token is null
            ? [new DirectoryResult(DirectoryState.SignIn, string.Empty, string.Empty, [])]
            : await Task.WhenAll(urls.Select(u => AskOneAsync(u, query, token, ct)));
    }

    private async Task<DirectoryResult> AskOneAsync(string url, string query, string token, CancellationToken ct)
    {
        var known = SuiteApps.FromAddress(url);
        DirectoryResult Failed(DirectoryState state) =>
            new(state, known ?? string.Empty, known is null ? new Uri(url).Host : SuiteApps.Name(known, Localizer.CurrentLanguage), []);

        var uri = new Uri(url + SuiteDirectory.Path + query);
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
                    return Failed(DirectoryState.SignIn);
                case HttpStatusCode.Forbidden:
                    return Failed(DirectoryState.NoAccess);
                case HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed:
                    return Failed(DirectoryState.Unsupported);
                default:
                    LogUnexpected(logger, (int)response.StatusCode);
                    return Failed(DirectoryState.Unavailable);
            }

            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                return Failed(DirectoryState.Unavailable);
            }

            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, timeout.Token);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            if (Parse(document.RootElement) is not { } result)
            {
                LogMalformed(logger);
                return Failed(DirectoryState.Unavailable);
            }

            return result;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            LogUnavailable(logger, e.GetType().Name);
            return Failed(DirectoryState.Unavailable);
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
            || Text(root, "app", 1, 40) is not { } app || !ContractLinks.ValidApp(app)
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
        var billing = Text(e, "billingAddress", 0, 500) is { } b ? CleanLines(b) is var lines && lines != address ? lines : string.Empty : null;
        var merged = e.TryGetProperty("mergedFrom", out var from) && from.ValueKind == JsonValueKind.Array
            ? from.EnumerateArray().Take(SuiteDirectory.MaxIds).Where(m => m.ValueKind == JsonValueKind.String).Select(m => m.GetString()!).Where(ContractLinks.ValidRef).ToList()
            : [];
        return new DirectoryEntry(id, PriceListCatalog.Clean(name), Optional("businessId", 50), Optional("contactPerson", 150),
            Optional("email", 255), Optional("phone", 50), address, new Uri(url).AbsoluteUri,
            billing,
            Text(e, "kind", 1, 20) == "person" ? "person" : null,
            Optional("customerNumber", 40) is { Length: > 0 } number ? number : null,
            e.TryGetProperty("archived", out var archived) && archived.ValueKind == JsonValueKind.True ? true : null,
            merged.Count > 0 ? merged : null);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The directory app answered the search with {Status}")]
    private static partial void LogUnexpected(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The directory answer does not have the expected shape")]
    private static partial void LogMalformed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The directory app is not reachable: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}
