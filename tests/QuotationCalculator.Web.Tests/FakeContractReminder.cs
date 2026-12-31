using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace QuotationCalculator.Web.Tests;

/// <summary>
/// A fake Contract Reminder for tests: <c>POST /api/suite/contract-drafts</c>, reached through the app's HTTP client for
/// the suite apps, so there is no network. Like the real one, the same Idempotency-Key gives the same draft.
/// </summary>
public sealed class FakeContractReminder : HttpMessageHandler
{
    public const string BaseUrl = "http://contracts.internal.test";

    /// <summary>When set, the fake answers this status with an error body of the interoperability standard.</summary>
    public HttpStatusCode? Status { get; set; }

    /// <summary>The <c>message</c> of that error body.</summary>
    public string Message { get; set; } = "The contract draft has missing or invalid details.";

    /// <summary>When it is true of the body, the key was used for another request (422).</summary>
    public Func<JsonElement, bool>? Refuses { get; set; }

    /// <summary>When set, the fake answers 201 with this body instead of a draft.</summary>
    public string? Body { get; set; }

    /// <summary>When true, the request fails as if the app were down.</summary>
    public bool Unreachable { get; set; }

    /// <summary>The requests seen: path, bearer token, Idempotency-Key, Accept-Language and the JSON body.</summary>
    public ConcurrentQueue<(string Path, string? Token, string? Key, string? Language, JsonElement Body)> Requests { get; } = new();

    private readonly ConcurrentDictionary<string, int> drafts = new(StringComparer.Ordinal);
    private int next = 11;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = request.Headers.Authorization is { Scheme: "Bearer" } auth ? auth.Parameter : null;
        var key = request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null;
        var text = request.Content is null ? "null" : await request.Content.ReadAsStringAsync(cancellationToken);
        using (var document = JsonDocument.Parse(text))
        {
            Requests.Enqueue((request.RequestUri!.PathAndQuery, token, key, request.Headers.AcceptLanguage.FirstOrDefault()?.Value, document.RootElement.Clone()));
        }

        if (Unreachable)
        {
            throw new HttpRequestException("Contract Reminder is down.");
        }

        if (request.Method == HttpMethod.Get && request.RequestUri.GetLeftPart(UriPartial.Path) == BaseUrl + "/api/suite/directory")
        {
            return Directory(request, token);
        }

        if (request.Method != HttpMethod.Post || request.RequestUri.GetLeftPart(UriPartial.Path) != BaseUrl + "/api/suite/contract-drafts")
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (Status is { } status)
        {
            var error = JsonSerializer.Serialize(new { error = "validation", message = Message });
            return new HttpResponseMessage(status) { Content = new StringContent(error, Encoding.UTF8, "application/json") };
        }

        if (Refuses?.Invoke(Requests.Last().Body) == true)
        {
            return new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
            {
                Content = new StringContent("""{"error":"idempotency_key_reused","message":"The key was used for another request."}""", Encoding.UTF8, "application/json"),
            };
        }

        if (Body is { } body)
        {
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }

        var replay = key is not null && drafts.ContainsKey(key);
        var id = key is null ? Interlocked.Increment(ref next) : drafts.GetOrAdd(key, _ => Interlocked.Increment(ref next));
        var json = JsonSerializer.Serialize(new
        {
            contract = 1,
            app = "contract-reminder",
            draft = new { id = $"contract:{id}", title = "x", status = "draft", url = $"https://contracts.example.test/contracts/{id}", partner = (object?)null },
        });
        return new HttpResponseMessage(replay ? HttpStatusCode.OK : HttpStatusCode.Created) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    /// <summary>The partners of the fake's directory: fictitious organizations.</summary>
    public static readonly object[] Partners =
    [
        new
        {
            id = "partner:4",
            name = "Northwind Facilities Oy",
            businessId = "1234567-8",
            contactPerson = "Kaisa Lind",
            email = "kaisa.lind@northwind.example.com",
            phone = "+358 40 123 4567",
            address = "Rantakatu 5\n00100 Helsinki",
            url = "https://contracts.example.test/partners/4",
        },
        new
        {
            id = "partner:9",
            name = "Pine Valley Cleaning",
            businessId = "",
            contactPerson = "",
            email = "",
            phone = "",
            address = "",
            url = "https://contracts.example.test/partners/9",
        },
    ];

    /// <summary>When set, the directory answers 200 with this body instead of the partners.</summary>
    public string? DirectoryBody { get; set; }

    private HttpResponseMessage Directory(HttpRequestMessage request, string? token)
    {
        if (Status is { } status)
        {
            var error = JsonSerializer.Serialize(new { error = "forbidden", message = Message });
            return new HttpResponseMessage(status) { Content = new StringContent(error, Encoding.UTF8, "application/json") };
        }

        if (token is null)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        var body = DirectoryBody;
        if (body is null)
        {
            var q = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.RequestUri!.Query).TryGetValue("q", out var value) ? value.ToString() : string.Empty;
            var items = Partners.Where(p => JsonSerializer.Serialize(p).Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
            var fi = request.Headers.AcceptLanguage.FirstOrDefault()?.Value == "fi";
            body = JsonSerializer.Serialize(new { contract = 1, app = "contract-reminder", name = fi ? "Sopimusmuistuttaja" : "Contract Reminder", items });
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
