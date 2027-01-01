using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Suite;

/// <summary>What came of sending a draft to another app of the suite.</summary>
public enum DraftState
{
    /// <summary>The draft is there (also when an earlier try of the same request made it).</summary>
    Made,

    /// <summary>The person must sign in again: the session has no usable tokens, or the other app refused the token.</summary>
    SignIn,

    /// <summary>The person may not add such records in the other app.</summary>
    NoAccess,

    /// <summary>The other app's version has no such endpoint, or the integration is off.</summary>
    Unsupported,

    /// <summary>The other app did not answer, or answered something else than a draft. Nothing is lost: try again.</summary>
    Unavailable,

    /// <summary>The other app refused the details (400), or the key was used for another request (422).</summary>
    Refused,

    /// <summary>The other app has a record made from the same source already (409). The person may choose to make another.</summary>
    AlreadyThere,

    /// <summary>The quotation is not there, or not accepted.</summary>
    NotAccepted,

    /// <summary>The quotation has been saved after the person opened it, so what they checked is not what would be sent.</summary>
    Changed,

    /// <summary>A choice of the person is missing or out of range.</summary>
    Invalid,
}

/// <summary>A record in another app: its id, its name there (maybe empty), its address and its code when it has one.</summary>
public sealed record DraftRecord(string Ref, string Title, string Url, string? Code = null);

/// <param name="Draft">The record that was made, when the state is <see cref="DraftState.Made"/>.</param>
/// <param name="Detail">The other app's own explanation of a refusal: plain text, at most 500 characters.</param>
/// <param name="Existing">The records that the other app has already and the person may see, when it told them.</param>
/// <param name="Rows">The ids of the rows that are on an invoice already, when the other app told them.</param>
/// <param name="KeyReused">Refused because the Idempotency-Key was used for another request (422).</param>
public sealed record DraftResult(DraftState State, DraftRecord? Draft = null, string? Detail = null, IReadOnlyList<DraftRecord>? Existing = null, IReadOnlyList<string>? Rows = null,
    bool KeyReused = false)
{
    public static DraftResult Of(DraftState state) => new(state);
}

/// <summary>Checks of a link to a record of another app, from an answer or from an import document.</summary>
public static partial class ContractLinks
{
    /// <summary>An app id such as "contract-reminder".</summary>
    public static bool ValidApp(string? value) => value is not null && AppPattern().IsMatch(value);

    /// <summary>An id such as "contract:12".</summary>
    public static bool ValidRef(string? value) => value is not null && RefPattern().IsMatch(value);

    /// <summary>An absolute http or https address of at most 500 characters.</summary>
    public static bool ValidUrl(string? value) =>
        value is { Length: > 0 and <= 500 } && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    [GeneratedRegex(@"^[a-z0-9-]{1,40}\z")]
    private static partial Regex AppPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_.:-]{1,80}\z")]
    private static partial Regex RefPattern();
}

/// <summary>
/// Sends a draft to another app of the suite (a contract to Contract Reminder, a project to Project Management, an
/// invoice to Invoicing, a made project to Timesheet) as the signed-in person, from the server, with the person's own
/// access token and, where the contract has one, an Idempotency-Key. The other app applies the person's own role. Its answers are untrusted input: their size and shape
/// are checked.
/// </summary>
public sealed partial class SuiteDraftSender(SuiteTokenStore tokens, IHttpClientFactory httpClients, ILogger<SuiteDraftSender> logger)
{
    private const int MaxResponseBytes = 64 * 1024;
    private const int MaxListed = 20;
    private const int MaxDetail = 500;

    /// <param name="app">The other app's id, which is also its client id at the provider.</param>
    /// <param name="key">The Idempotency-Key, or null when the other app needs none.</param>
    /// <param name="part">The property of the answer that has the record.</param>
    public async Task<DraftResult> PostAsync(ClaimsPrincipal user, string app, Uri address, JsonObject body, string? key, CancellationToken ct, string part = "draft")
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(body);
        var token = await tokens.AccessTokenAsync(user, ct);
        if (token is null)
        {
            return DraftResult.Of(DraftState.SignIn);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, address)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(Localizer.CurrentLanguage));
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(SuiteTokenStore.CallTimeout);
        try
        {
            using var response = await httpClients.CreateClient(PriceListCatalog.HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK or HttpStatusCode.Created:
                    break;
                case HttpStatusCode.Unauthorized:
                    // Keycloak puts an app into the token's audience only when the person has a role there.
                    return DraftResult.Of(PriceListCatalog.HasAudience(token, app) ? DraftState.SignIn : DraftState.NoAccess);
                case HttpStatusCode.Forbidden:
                    return DraftResult.Of(DraftState.NoAccess);
                case HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed:
                    return DraftResult.Of(DraftState.Unsupported);
                case HttpStatusCode.Conflict:
                    using (var conflict = await ReadAsync(response, timeout.Token))
                    {
                        return ParseConflict(conflict?.RootElement);
                    }

                case HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity:
                    LogRefused(logger, app, (int)response.StatusCode);
                    using (var refusal = await ReadAsync(response, timeout.Token))
                    {
                        return new DraftResult(DraftState.Refused, Detail: Message(refusal?.RootElement), KeyReused: response.StatusCode == HttpStatusCode.UnprocessableEntity);
                    }

                default:
                    LogUnexpected(logger, app, (int)response.StatusCode);
                    return DraftResult.Of(DraftState.Unavailable);
            }

            using var document = await ReadAsync(response, timeout.Token);
            if (document is null || Parse(document.RootElement, part) is not { } draft)
            {
                LogMalformed(logger, app);
                return DraftResult.Of(DraftState.Unavailable);
            }

            return new DraftResult(DraftState.Made, draft);
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            LogUnavailable(logger, app, e.GetType().Name);
            return DraftResult.Of(DraftState.Unavailable);
        }
    }

    /// <summary>
    /// Checks the shape of an answer (contract 1) and reads the record's id, name and address from its property
    /// <paramref name="part"/>. Returns null when it is not there or its address is not an http or https address.
    /// </summary>
    public static DraftRecord? Parse(JsonElement root, string part = "draft") =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty("contract", out var contract) && contract.ValueKind == JsonValueKind.Number
        && contract.TryGetInt32(out var version) && version == 1
        && root.TryGetProperty(part, out var draft)
            ? Record(draft)
            : null;

    /// <summary>A 409: what is there already. <c>existing</c> is one record (a project) or a list (invoices).</summary>
    private static DraftResult ParseConflict(JsonElement? root)
    {
        if (root is not { ValueKind: JsonValueKind.Object } body)
        {
            return DraftResult.Of(DraftState.AlreadyThere);
        }

        IEnumerable<JsonElement> existing = body.TryGetProperty("existing", out var given)
            ? given.ValueKind == JsonValueKind.Array ? given.EnumerateArray().Take(MaxListed) : [given]
            : [];
        IEnumerable<string> rows = body.TryGetProperty("rows", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? ids.EnumerateArray().Take(QuoteLinks.MaxRows).Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!).Where(ContractLinks.ValidRef)
            : [];
        return new DraftResult(DraftState.AlreadyThere, Existing: [.. existing.Select(Record).OfType<DraftRecord>()], Rows: [.. rows]);
    }

    private static DraftRecord? Record(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object
            || !e.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || !ContractLinks.ValidRef(id.GetString())
            || !e.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String || !ContractLinks.ValidUrl(url.GetString()))
        {
            return null;
        }

        var title = e.TryGetProperty("title", out var name) && name.ValueKind == JsonValueKind.String ? PriceListCatalog.Clean(name.GetString()!) : string.Empty;
        var code = e.TryGetProperty("code", out var given) && given.ValueKind == JsonValueKind.String ? PriceListCatalog.Clean(given.GetString()!) : null;
        return new DraftRecord(id.GetString()!, SuiteFeed.Limit(title, 200), new Uri(url.GetString()!).AbsoluteUri, QuoteLinks.ValidCode(code) ? code : null);
    }

    /// <summary>The body as JSON, or null when it is too large or not JSON.</summary>
    private static async Task<JsonDocument?> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > MaxResponseBytes)
        {
            return null;
        }

        try
        {
            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, ct);
            return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The <c>message</c> of an error answer (JSP-IT interoperability standard) and the first of its <c>issues</c>, as one
    /// line of plain text, or null.
    /// </summary>
    private static string? Message(JsonElement? root)
    {
        if (root is not { ValueKind: JsonValueKind.Object } body)
        {
            return null;
        }

        var parts = new List<string>();
        void Add(JsonElement owner)
        {
            if (owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                && PriceListCatalog.Clean(message.GetString()!) is { Length: > 0 } text && !parts.Contains(text))
            {
                parts.Add(text);
            }
        }

        Add(body);
        if (body.TryGetProperty("issues", out var issues) && issues.ValueKind == JsonValueKind.Array)
        {
            foreach (var issue in issues.EnumerateArray().Take(3))
            {
                Add(issue);
            }
        }

        return parts.Count > 0 ? SuiteFeed.Limit(string.Join(' ', parts), MaxDetail) : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{App} refused the draft with {Status}")]
    private static partial void LogRefused(ILogger logger, string app, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{App} answered the draft with {Status}")]
    private static partial void LogUnexpected(ILogger logger, string app, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The draft answer of {App} does not have the expected shape")]
    private static partial void LogMalformed(ILogger logger, string app);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{App} is not reachable: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string app, string reason);
}
