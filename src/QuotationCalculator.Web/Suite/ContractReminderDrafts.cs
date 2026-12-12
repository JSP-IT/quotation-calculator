using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Localization;

namespace QuotationCalculator.Web.Suite;

/// <summary>What came of making a contract draft in Contract Reminder.</summary>
public enum ContractDraftState
{
    /// <summary>The draft is there and linked to the quotation (also when it was there already).</summary>
    Linked,

    /// <summary>The person must sign in again: the session has no usable tokens, or Contract Reminder refused the token.</summary>
    SignIn,

    /// <summary>The person may not add contracts in Contract Reminder.</summary>
    NoAccess,

    /// <summary>The Contract Reminder version has no contract draft endpoint, or the integration is off.</summary>
    Unsupported,

    /// <summary>Contract Reminder did not answer, or answered something else than a draft. Nothing is lost: try again.</summary>
    Unavailable,

    /// <summary>Contract Reminder refused the details (400), or a draft was already made from the quotation with other details (422).</summary>
    Refused,

    /// <summary>The quotation is not there, or not accepted.</summary>
    NotAccepted,

    /// <summary>The start or end date is missing or out of order.</summary>
    InvalidDates,
}

/// <summary>The outcome, with Contract Reminder's own explanation of a refusal (plain text, at most 500 characters).</summary>
public sealed record ContractDraftResult(ContractDraftState State, string? Detail = null)
{
    public static ContractDraftResult Of(ContractDraftState state) => new(state);
}

/// <summary>Checks of a contract link from Contract Reminder or from an import document.</summary>
public static partial class ContractLinks
{
    /// <summary>An id such as "contract:12".</summary>
    public static bool ValidRef(string? value) => value is not null && RefPattern().IsMatch(value);

    /// <summary>An absolute http or https address of at most 500 characters.</summary>
    public static bool ValidUrl(string? value) =>
        value is { Length: > 0 and <= 500 } && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    [GeneratedRegex("^[A-Za-z0-9_.:-]{1,80}$")]
    private static partial Regex RefPattern();
}

/// <summary>
/// Makes a contract draft of an accepted quotation in Contract Reminder (<c>POST /api/suite/contract-drafts</c>) as the
/// signed-in person, from the server, with the person's own access token, and links the quotation to it. The customer
/// becomes the partner there; the quotation's net total, currency and the chosen dates go with it, and the draft links
/// back to the quotation. The request is idempotent (one key per quotation), so trying again after a failure never
/// makes a second draft. Contract Reminder's answers are untrusted input: their shape is checked.
/// </summary>
public sealed partial class ContractReminderDrafts(SuiteSettings suite, SuiteTokenStore tokens, IHttpClientFactory httpClients,
    IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, ILogger<ContractReminderDrafts> logger)
{
    /// <summary>Contract Reminder's app id, which is also its client id at the provider.</summary>
    public const string App = "contract-reminder";

    public const string Path = "/api/suite/contract-drafts";

    private const int MaxResponseBytes = 64 * 1024;

    /// <summary>The action is available: SUITE_CONTRACT_URL is set and single sign-on is on.</summary>
    public bool Enabled => suite.ContractsEnabled;

    /// <summary>The Idempotency-Key of a quotation's draft: the same for every try, so one quotation makes one draft.</summary>
    public static string IdempotencyKey(int quoteId) =>
        $"{SuiteSettings.DefaultClientId}:quote:{quoteId.ToString(CultureInfo.InvariantCulture)}:contract";

    public async Task<ContractDraftResult> CreateAsync(ClaimsPrincipal user, int quoteId, DateOnly? startDate, DateOnly? endDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!Enabled)
        {
            return ContractDraftResult.Of(ContractDraftState.Unsupported);
        }

        Quotation? quote;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            quote = await db.Quotations.AsNoTracking().Include(q => q.Customer).SingleOrDefaultAsync(q => q.Id == quoteId, ct);
        }

        if (quote is null || quote.Status != QuoteStatus.Accepted)
        {
            return ContractDraftResult.Of(ContractDraftState.NotAccepted);
        }

        if (quote.ContractUrl is not null)
        {
            return ContractDraftResult.Of(ContractDraftState.Linked);
        }

        if (startDate is not { } start || start.Year is < 1900 or > 2199 || (endDate is { } end && (end < start || end.Year > 2199)))
        {
            return ContractDraftResult.Of(ContractDraftState.InvalidDates);
        }

        var token = await tokens.AccessTokenAsync(user, ct);
        if (token is null)
        {
            return ContractDraftResult.Of(ContractDraftState.SignIn);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(suite.ContractUrl + Path))
        {
            Content = new StringContent(Body(quote, start, endDate, suite.PublicUrl).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(Localizer.CurrentLanguage));
        request.Headers.Add("Idempotency-Key", IdempotencyKey(quote.Id));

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
                    return ContractDraftResult.Of(PriceListCatalog.HasAudience(token, App) ? ContractDraftState.SignIn : ContractDraftState.NoAccess);
                case HttpStatusCode.Forbidden:
                    return ContractDraftResult.Of(ContractDraftState.NoAccess);
                case HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed:
                    return ContractDraftResult.Of(ContractDraftState.Unsupported);
                case HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity:
                    LogRefused(logger, (int)response.StatusCode);
                    return new ContractDraftResult(ContractDraftState.Refused, await MessageAsync(response, timeout.Token));
                default:
                    LogUnexpected(logger, (int)response.StatusCode);
                    return ContractDraftResult.Of(ContractDraftState.Unavailable);
            }

            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                return ContractDraftResult.Of(ContractDraftState.Unavailable);
            }

            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, timeout.Token);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            if (Parse(document.RootElement) is not { } link)
            {
                LogMalformed(logger);
                return ContractDraftResult.Of(ContractDraftState.Unavailable);
            }

            await LinkAsync(quote.Id, link.Ref, link.Url, ct);
            return ContractDraftResult.Of(ContractDraftState.Linked);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            LogUnavailable(logger, e.GetType().Name);
            return ContractDraftResult.Of(ContractDraftState.Unavailable);
        }
    }

    /// <summary>
    /// The request body: the quotation's title and number, the customer as the partner, the dates, the net total as a
    /// decimal string with two decimals, and a link back to the quotation.
    /// </summary>
    public static JsonObject Body(Quotation quote, DateOnly start, DateOnly? end, string publicUrl)
    {
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(publicUrl);
        var body = new JsonObject
        {
            ["title"] = Limit(PriceListCatalog.Clean(quote.Title), 200),
            ["reference"] = Limit(quote.Number, 100),
            ["startDate"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["endDate"] = end?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };

        if (quote.Customer is { } c && !string.IsNullOrWhiteSpace(c.Name))
        {
            var partner = new JsonObject { ["name"] = Limit(PriceListCatalog.Clean(c.Name), 200) };
            AddText(partner, "businessId", c.BusinessId, 50);
            AddText(partner, "contactPerson", c.ContactPerson, 150);
            AddText(partner, "email", c.Email, 255);
            AddText(partner, "phone", c.Phone, 50);
            AddText(partner, "address", c.Address, 500);
            body["partner"] = partner;
        }

        // The value only when Contract Reminder can take it as it is: at most two decimals and twelve digits, not negative.
        var amount = Math.Round(quote.NetTotal, 2, MidpointRounding.AwayFromZero);
        if (amount >= 0m && amount < 1_000_000_000_000m && CurrencyPattern().IsMatch(quote.CurrencyCode))
        {
            body["value"] = new JsonObject
            {
                ["amount"] = amount.ToString("0.00", CultureInfo.InvariantCulture),
                ["currency"] = quote.CurrencyCode,
                ["period"] = "one_time",
            };
        }

        var source = new JsonObject
        {
            ["app"] = SuiteSettings.DefaultClientId,
            ["title"] = Limit(PriceListCatalog.Clean($"{quote.Number} {quote.Title}"), 200),
        };
        if (publicUrl.Length > 0)
        {
            source["url"] = $"{publicUrl}/quotes/{quote.Id.ToString(CultureInfo.InvariantCulture)}";
        }

        body["source"] = source;
        return body;
    }

    /// <summary>
    /// Checks the shape of an answer (contract 1) and reads the draft's id and address. Returns null when it is not a
    /// draft or its address is not an http or https address.
    /// </summary>
    public static (string Ref, string Url)? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("contract", out var contract) || contract.ValueKind != JsonValueKind.Number
            || !contract.TryGetInt32(out var version) || version != 1
            || !root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.Object
            || !draft.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || !ContractLinks.ValidRef(id.GetString())
            || !draft.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String || !ContractLinks.ValidUrl(url.GetString()))
        {
            return null;
        }

        return (id.GetString()!, new Uri(url.GetString()!).AbsoluteUri);
    }

    /// <summary>Stores the link, unless the quotation was linked meanwhile. The quotation's edit stamp is left alone.</summary>
    private async Task LinkAsync(int quoteId, string contractRef, string url, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        await db.Quotations.Where(q => q.Id == quoteId && q.ContractUrl == null).ExecuteUpdateAsync(s => s
            .SetProperty(q => q.ContractRef, contractRef)
            .SetProperty(q => q.ContractUrl, url)
            .SetProperty(q => q.ContractLinkedAt, now), ct);
    }

    /// <summary>The <c>message</c> of an error answer (JSP-IT interoperability standard), as one line of plain text, or null.</summary>
    private static async Task<string?> MessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                return null;
            }

            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, ct);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                && PriceListCatalog.Clean(message.GetString()!) is { Length: > 0 } text
                    ? Limit(text, 500)
                    : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            return null;
        }
    }

    private static void AddText(JsonObject target, string name, string? value, int max)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length > 0)
        {
            target[name] = Limit(text, max);
        }
    }

    private static string Limit(string text, int max) => text.Length <= max ? text : text[..max];

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyPattern();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Contract Reminder refused the contract draft with {Status}")]
    private static partial void LogRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Contract Reminder answered the contract draft with {Status}")]
    private static partial void LogUnexpected(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Contract Reminder's contract draft answer does not have the expected shape")]
    private static partial void LogMalformed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Contract Reminder is not reachable: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}
