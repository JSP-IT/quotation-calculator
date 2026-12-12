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

        if (request.Method != HttpMethod.Post || request.RequestUri.GetLeftPart(UriPartial.Path) != BaseUrl + "/api/suite/contract-drafts")
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (Status is { } status)
        {
            var error = JsonSerializer.Serialize(new { error = "validation", message = Message });
            return new HttpResponseMessage(status) { Content = new StringContent(error, Encoding.UTF8, "application/json") };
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
}
