using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace QuotationCalculator.Web.Tests;

/// <summary>
/// A fake Price List Builder for tests: <c>GET /api/suite/catalog</c> with a few fictitious price list rows, reached
/// through the app's HTTP client for the suite apps, so there is no network.
/// </summary>
public sealed class FakePriceListBuilder : HttpMessageHandler
{
    public const string BaseUrl = "http://pricelists.internal.test";

    /// <summary>The bearer token that the fake accepts; null accepts any token.</summary>
    public Func<string?>? ValidToken { get; set; }

    /// <summary>When set, the fake answers this status with an empty problem body instead of the catalog.</summary>
    public HttpStatusCode? Status { get; set; }

    /// <summary>When set, the fake answers 200 with this body instead of the catalog.</summary>
    public string? Body { get; set; }

    /// <summary>When true, the request fails as if the app were down.</summary>
    public bool Unreachable { get; set; }

    /// <summary>The items of the price lists now; <see cref="Items"/> unless a test changes them.</summary>
    public object[] Catalog { get; set; } = Items;

    /// <summary>When true, the fake is an older version that ignores <c>ids</c> and answers as a search.</summary>
    public bool WithoutLookup { get; set; }

    /// <summary>The requests seen: path and query, bearer token and Accept-Language.</summary>
    public ConcurrentQueue<(string PathAndQuery, string? Token, string? Language)> Requests { get; } = new();

    public static readonly object[] Items =
    [
        new
        {
            id = "list-7:row-42",
            list = new { id = "list-7", name = "Cleaning services 2027" },
            name = "Office cleaning",
            description = "Weekly, up to 200 m²",
            unit = "h",
            price = "42.50",
            currency = "EUR",
            vatRate = "25.5",
            vatIncluded = false,
            url = "https://pricelists.example.test/#/lists/list-7",
        },
        new
        {
            id = "list-8:row-3",
            list = new { id = "list-8", name = "Consumer prices" },
            name = "Window cleaning",
            description = "",
            unit = "m²",
            price = "4.90",
            currency = "EUR",
            vatRate = "25.5",
            vatIncluded = true,
            url = "https://pricelists.example.test/#/lists/list-8",
        },
        new
        {
            id = "list-9:row-1",
            list = new { id = "list-9", name = "Sweden 2027" },
            name = "Carpet wash",
            description = "",
            unit = "pcs",
            price = "120.00",
            currency = "SEK",
            vatRate = "25",
            vatIncluded = false,
            url = "https://pricelists.example.test/#/lists/list-9",
        },
    ];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Yield();
        var token = request.Headers.Authorization is { Scheme: "Bearer" } auth ? auth.Parameter : null;
        Requests.Enqueue((request.RequestUri!.PathAndQuery, token, request.Headers.AcceptLanguage.FirstOrDefault()?.Value));
        if (Unreachable)
        {
            throw new HttpRequestException("Price List Builder is down.");
        }

        if (request.RequestUri.GetLeftPart(UriPartial.Path) != BaseUrl + "/api/suite/catalog")
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (Status is { } status)
        {
            return new HttpResponseMessage(status) { Content = new StringContent("{}", Encoding.UTF8, "application/problem+json") };
        }

        if (token is null || (ValidToken?.Invoke() is { } valid && token != valid))
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        if (Body is { } body)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }

        var query = QueryHelpers.ParseQuery(request.RequestUri.Query);
        var q = query.TryGetValue("q", out var value) ? value.ToString() : string.Empty;
        var items = Catalog.Where(i => JsonSerializer.Serialize(i).Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (!WithoutLookup && query.TryGetValue("ids", out var ids))
        {
            var asked = ids.ToString().Split(',').ToHashSet(StringComparer.Ordinal);
            items = [.. Catalog.Where(i => asked.Contains(JsonSerializer.SerializeToElement(i).GetProperty("id").GetString()!))];
        }

        var json = JsonSerializer.Serialize(new { contract = 1, app = "price-list-builder", items });
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
