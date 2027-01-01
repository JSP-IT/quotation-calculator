using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace QuotationCalculator.Web.Tests;

/// <summary>A request that a fake app saw.</summary>
public sealed record SuiteRequest(string Host, string Path, string? Token, string? Key, string? Language, JsonElement Body, string Text);

/// <summary>
/// The other apps of the suite for tests, reached through the app's HTTP client for them, so there is no network. Each
/// host answers with its own function; a host without one is down.
/// </summary>
public sealed class FakeSuite : HttpMessageHandler
{
    public const string Customers = "customers";
    public const string Contracts = "contracts";
    public const string Projects = "projects";
    public const string Invoices = "invoices";
    public const string Timesheet = "timesheet";

    public Dictionary<string, Func<SuiteRequest, HttpResponseMessage>> Hosts { get; } = new(StringComparer.Ordinal);

    public ConcurrentQueue<SuiteRequest> Requests { get; } = new();

    public static string Address(string host) => $"http://{host}:8080";

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>An app that makes drafts like the real ones: the same key gives the same draft, another a new one.</summary>
    public static Func<SuiteRequest, HttpResponseMessage> Drafts(string kind, string page)
    {
        var made = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var next = 4;
        return request =>
        {
            var replay = made.ContainsKey(request.Key!);
            var id = made.GetOrAdd(request.Key!, _ => ++next);
            return Json($$"""{"contract":1,"app":"x","draft":{"id":"{{kind}}:{{id}}","code":"P-2027-00{{id}}","title":"Club room {{id}}","status":"draft","url":"{{page}}/{{id}}"} }""",
                replay ? HttpStatusCode.OK : HttpStatusCode.Created);
        };
    }

    /// <summary>Timesheet as the contract describes it: each project of Project Management has one project there.</summary>
    public static Func<SuiteRequest, HttpResponseMessage> TimeProjects()
    {
        var opened = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var next = 7;
        return request =>
        {
            var project = request.Body.GetProperty("project");
            var known = opened.ContainsKey(project.GetProperty("id").GetString()!);
            var id = opened.GetOrAdd(project.GetProperty("id").GetString()!, _ => ++next);
            return Json($$"""{"contract":1,"app":"timesheet","project":{"id":"timesheet-project:{{id}}","title":"{{project.GetProperty("name").GetString()}}","url":"https://timesheet.example.test/projects/{{id}}"} }""",
                known ? HttpStatusCode.OK : HttpStatusCode.Created);
        };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var text = request.Content is null ? "null" : await request.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(text);
        var seen = new SuiteRequest(
            request.RequestUri!.Host,
            request.RequestUri.PathAndQuery,
            request.Headers.Authorization is { Scheme: "Bearer" } auth ? auth.Parameter : null,
            request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null,
            request.Headers.AcceptLanguage.FirstOrDefault()?.Value,
            document.RootElement.Clone(),
            text);
        Requests.Enqueue(seen);
        return Hosts.TryGetValue(seen.Host, out var answer) ? answer(seen) : throw new HttpRequestException($"{seen.Host} is down.");
    }
}
