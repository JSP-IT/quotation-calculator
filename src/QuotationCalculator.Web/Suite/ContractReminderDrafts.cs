using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Data;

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

/// <summary>
/// Makes a contract draft of an accepted quotation in Contract Reminder (<c>POST /api/suite/contract-drafts</c>) as the
/// signed-in person, from the server, with the person's own access token, and links the quotation to it. The customer
/// becomes the partner there; the quotation's net total, currency and the chosen dates go with it, and the draft links
/// back to the quotation. The request is idempotent (one key per quotation), so trying again after a failure never
/// makes a second draft. Contract Reminder's answers are untrusted input: their shape is checked.
/// </summary>
public sealed partial class ContractReminderDrafts(SuiteSettings suite, SuiteDraftSender sender, IDbContextFactory<AppDbContext> dbFactory,
    TimeProvider clock)
{
    /// <summary>Contract Reminder's app id, which is also its client id at the provider.</summary>
    public const string App = "contract-reminder";

    public const string Path = "/api/suite/contract-drafts";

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

        var body = Body(quote, start, endDate, suite.PublicUrl);
        var address = new Uri(suite.ContractUrl + Path);
        var result = await sender.PostAsync(user, App, address, body, IdempotencyKey(quote.Id), ct);
        if (result.KeyReused && body["partner"] is JsonObject partner && partner.Remove("app") && partner.Remove("id"))
        {
            // An earlier version of this app may have made the draft without the partner's reference, and the answer was lost.
            // Without the reference it is the same request, and gives that draft.
            result = await sender.PostAsync(user, App, address, body, IdempotencyKey(quote.Id), ct);
        }

        switch (result)
        {
            case { State: DraftState.Made, Draft: { } draft }:
                await LinkAsync(quote.Id, draft.Ref, draft.Url, ct);
                return ContractDraftResult.Of(ContractDraftState.Linked);
            case { State: DraftState.SignIn }:
                return ContractDraftResult.Of(ContractDraftState.SignIn);
            case { State: DraftState.NoAccess }:
                return ContractDraftResult.Of(ContractDraftState.NoAccess);
            case { State: DraftState.Unsupported }:
                return ContractDraftResult.Of(ContractDraftState.Unsupported);
            case { State: DraftState.Refused }:
                return new ContractDraftResult(ContractDraftState.Refused, result.Detail);
            default:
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
            var partner = Reference(c);
            partner["name"] = Limit(PriceListCatalog.Clean(c.Name), 200);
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
            ["id"] = $"quote:{quote.Id.ToString(CultureInfo.InvariantCulture)}",
            ["title"] = Limit(PriceListCatalog.Clean($"{quote.Number} {quote.Title}"), 200),
        };
        if (publicUrl.Length > 0)
        {
            source["url"] = $"{publicUrl}/quotes/{quote.Id.ToString(CultureInfo.InvariantCulture)}";
        }

        body["source"] = source;
        return body;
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

    /// <summary>
    /// The start of a customer's details: the app and the id of the record that the customer was copied from, or of the
    /// customer here when it was typed in this app. The other app then finds the same customer again, whatever its name is,
    /// and Customer Management finds the new record for a customer that it knows by this one.
    /// </summary>
    internal static JsonObject Reference(Customer customer) =>
        customer is { SourceApp: { } app, SourceRef: { } id }
            ? new JsonObject { ["app"] = app, ["id"] = id }
            : new JsonObject { ["app"] = SuiteSettings.DefaultClientId, ["id"] = SuiteDirectory.Ref(customer.Id) };

    internal static void AddText(JsonObject target, string name, string? value, int max)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length > 0)
        {
            target[name] = Limit(text, max);
        }
    }

    internal static string Limit(string text, int max) => text.Length <= max ? text : text[..max];

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyPattern();
}
