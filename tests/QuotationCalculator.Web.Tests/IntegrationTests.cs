using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

/// <summary>Runs the real application in memory with its own database directory.</summary>
public sealed class AppFactory : WebApplicationFactory<Program>
{
    private readonly string dataDirectory = Path.Combine(Path.GetTempPath(), "qc-app-" + Guid.NewGuid().ToString("N"));

    public bool SeedDemoData { get; init; } = true;

    /// <summary>More configuration, such as the single sign-on settings (OIDC_ISSUER and so on).</summary>
    public IDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>A fake single sign-on provider that answers the app's back-channel requests in memory.</summary>
    public FakeOidcProvider? Provider { get; init; }

    /// <summary>A fake for the other apps of the suite (Price List Builder), reached through the app's HTTP client.</summary>
    public HttpMessageHandler? SuiteApps { get; init; }

    /// <summary>More test services, such as a log.</summary>
    public Action<IServiceCollection>? TestServices { get; init; }

    /// <summary>The app's clock, to let tokens expire.</summary>
    public TimeProvider? Clock { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("QuotationCalculator:DataDirectory", dataDirectory);
        builder.UseSetting("QuotationCalculator:SeedDemoData", SeedDemoData ? "true" : "false");
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        if (Provider is { } provider)
        {
            builder.ConfigureTestServices(services =>
            {
                services.Configure<OpenIdConnectOptions>(SingleSignOn.Scheme, o => o.BackchannelHttpHandler = provider);
                services.Configure<JwtBearerOptions>(SingleSignOn.BearerScheme, o => o.BackchannelHttpHandler = provider);
            });
        }

        builder.ConfigureTestServices(services =>
        {
            if (SuiteApps is { } apps)
            {
                services.AddHttpClient(PriceListCatalog.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => apps);
            }

            if (Clock is { } clock)
            {
                services.AddSingleton(clock);
            }

            TestServices?.Invoke(services);
        });
    }

    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort on Windows, where a file can stay locked briefly.
        }
    }
}

internal static partial class Html
{
    /// <summary>Path and query of a redirect, which may be absolute ("http://localhost/x") or relative.</summary>
    public static string Location(HttpResponseMessage response)
    {
        var location = response.Headers.Location ?? throw new InvalidOperationException($"No redirect ({response.StatusCode})");
        if (location.IsAbsoluteUri)
        {
            Assert.Equal("localhost", location.Host);
            return location.PathAndQuery;
        }

        return location.OriginalString;
    }

    /// <summary>Hidden inputs of the page (antiforgery token, form handler name).</summary>
    public static Dictionary<string, string> HiddenFields(string html, string? formName = null)
    {
        if (formName is not null)
        {
            var start = html.IndexOf($"value=\"{formName}\"", StringComparison.Ordinal);
            var formStart = html.LastIndexOf("<form", start, StringComparison.Ordinal);
            var formEnd = html.IndexOf("</form>", start, StringComparison.Ordinal);
            html = html[formStart..formEnd];
        }

        var fields = new Dictionary<string, string>();
        foreach (Match input in HiddenInput().Matches(html))
        {
            var tag = input.Value;
            var name = Attribute("name").Match(tag).Groups[1].Value;
            fields[WebUtility.HtmlDecode(name)] = WebUtility.HtmlDecode(Attribute("value").Match(tag).Groups[1].Value);
        }

        return fields;
    }

    private static Regex Attribute(string name) => new($"\\b{name}=\"([^\"]*)\"");

    [GeneratedRegex("<input[^>]*type=\"hidden\"[^>]*>")]
    private static partial Regex HiddenInput();
}

public sealed class FirstRunTests
{
    [Fact]
    public async Task First_run_setup_creates_the_administrator_and_then_closes()
    {
        await using var app = new AppFactory { SeedDemoData = false };
        var client = app.Client();
        var ct = TestContext.Current.CancellationToken;

        var start = await client.GetAsync(new Uri("/", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        Assert.StartsWith("/login", Html.Location(start), StringComparison.Ordinal);

        var login = await client.GetAsync(new Uri("/login", UriKind.Relative), ct);
        Assert.Equal("/setup", Html.Location(login));

        var page = await client.GetStringAsync(new Uri("/setup", UriKind.Relative), ct);
        var form = Html.HiddenFields(page, "setup");

        // A mismatching confirmation is rejected and nothing is created.
        var bad = await client.PostAsync(new Uri("/setup", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>(form)
        {
            ["Input.CompanyName"] = "Testi Oy",
            ["Input.DisplayName"] = "Tiina Testaaja",
            ["Input.Email"] = "tiina@example.com",
            ["Input.Password"] = "a long enough password",
            ["Input.Confirmation"] = "something else",
            ["Input.Language"] = "en",
        }), ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        page = await client.GetStringAsync(new Uri("/setup", UriKind.Relative), ct);
        form = Html.HiddenFields(page, "setup");
        var created = await client.PostAsync(new Uri("/setup", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>(form)
        {
            ["Input.CompanyName"] = "Testi Oy",
            ["Input.DisplayName"] = "Tiina Testaaja",
            ["Input.Email"] = "tiina@example.com",
            ["Input.Password"] = "a long enough password",
            ["Input.Confirmation"] = "a long enough password",
            ["Input.Language"] = "en",
            ["Input.SampleData"] = "true",
        }), ct);
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        // Signed in as the new administrator, with sample data but no demo users.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/settings", UriKind.Relative), ct)).StatusCode);
        var users = app.Services.CreateScope().ServiceProvider.GetRequiredService<UserService>();
        var admin = Assert.Single(await users.ListAsync(ct));
        Assert.Equal(("tiina@example.com", UserRole.Admin), (admin.Email, admin.Role));
        var settings = await app.Services.CreateScope().ServiceProvider.GetRequiredService<SettingsService>().GetAsync(ct);
        Assert.Equal(("Testi Oy", "en"), (settings.CompanyName, settings.DefaultLanguage));
        Assert.Equal(3, (await app.Services.CreateScope().ServiceProvider.GetRequiredService<QuoteService>().ListAsync(ct: ct)).Count);

        // Setup is closed for everyone from now on.
        var anonymous = app.Client();
        var again = await anonymous.GetAsync(new Uri("/setup", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        Assert.StartsWith("/login", Html.Location(again), StringComparison.Ordinal);
    }
}

public sealed class IntegrationTests(AppFactoryFixture fixture) : IClassFixture<AppFactoryFixture>
{
    private readonly AppFactory app = fixture.App;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string email = DemoData.AdminEmail, string password = DemoData.AdminPassword)
    {
        var client = app.Client();
        var response = await PostLoginAsync(client, email, password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    internal static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password, string returnUrl = "/")
    {
        var page = await client.GetStringAsync(new Uri("/login", UriKind.Relative), Ct);
        var form = new Dictionary<string, string>(Html.HiddenFields(page, "login"))
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["Input.ReturnUrl"] = returnUrl,
        };
        return await client.PostAsync(new Uri("/login", UriKind.Relative), new FormUrlEncodedContent(form), Ct);
    }

    [Fact]
    public async Task Health_endpoint_and_security_headers()
    {
        var response = await app.Client().GetAsync(new Uri("/health", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", await response.Content.ReadAsStringAsync(Ct));
        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("script-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe", csp, StringComparison.Ordinal);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/quotes")]
    [InlineData("/quotes/from-file")]
    [InlineData("/quotes/1/pdf")]
    [InlineData("/branding/logo")]
    [InlineData("/settings")]
    [InlineData("/settings/export")]
    public async Task Anonymous_requests_are_sent_to_the_login_page(string path)
    {
        var response = await app.Client().GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/login?returnUrl=", Html.Location(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wrong_password_is_rejected_without_revealing_whether_the_user_exists()
    {
        var client = app.Client();
        var wrongPassword = await PostLoginAsync(client, DemoData.UserEmail, "not the password");
        var unknownUser = await PostLoginAsync(client, "nobody@example.com", "not the password");

        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownUser.StatusCode);
        var a = await wrongPassword.Content.ReadAsStringAsync(Ct);
        var b = await unknownUser.Content.ReadAsStringAsync(Ct);
        Assert.Contains("alert-error", a, StringComparison.Ordinal);
        Assert.Equal(Regex.Match(a, "role=\"alert\">([^<]*)<").Groups[1].Value, Regex.Match(b, "role=\"alert\">([^<]*)<").Groups[1].Value);
    }

    [Fact]
    public async Task Sign_in_redirects_only_to_local_addresses()
    {
        var local = await PostLoginAsync(app.Client(), DemoData.AdminEmail, DemoData.AdminPassword, "/customers");
        Assert.Equal("/customers", Html.Location(local));

        var external = await PostLoginAsync(app.Client(), DemoData.AdminEmail, DemoData.AdminPassword, "https://evil.example/");
        Assert.Equal("/", Html.Location(external));

        var protocolRelative = await PostLoginAsync(app.Client(), DemoData.AdminEmail, DemoData.AdminPassword, "//evil.example/");
        Assert.Equal("/", Html.Location(protocolRelative));
    }

    [Fact]
    public async Task Login_requires_the_antiforgery_token()
    {
        var client = app.Client();
        var response = await client.PostAsync(new Uri("/login", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["Input.Email"] = DemoData.AdminEmail,
            ["Input.Password"] = DemoData.AdminPassword,
        }), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(response.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [], c => c.StartsWith("qc_auth", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Signed_in_users_can_open_the_pages_and_download_pdfs()
    {
        var client = await SignedInAsync();
        foreach (var path in new[] { "/", "/quotes", "/quotes/new", "/quotes/from-file", "/quotes/1", "/customers", "/settings", "/users", "/account" })
        {
            var page = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {page.StatusCode}");
        }

        var pdf = await client.GetAsync(new Uri("/quotes/1/pdf?lang=fi", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.Equal("%PDF-"u8.ToArray(), (await pdf.Content.ReadAsByteArrayAsync(Ct))[..5]);

        var download = await client.GetAsync(new Uri("/quotes/1/pdf?download=true", UriKind.Relative), Ct);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Matches("^Q-\\d{4}-0001\\.pdf$", download.Content.Headers.ContentDisposition.FileNameStar ?? download.Content.Headers.ContentDisposition.FileName!.Trim('"'));

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/quotes/9999/pdf", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task An_administrator_downloads_the_data_as_a_file_without_single_sign_on()
    {
        var client = await SignedInAsync();
        Assert.Contains("href=\"settings/export\" download", await client.GetStringAsync(new Uri("/settings", UriKind.Relative), Ct), StringComparison.Ordinal);

        var file = await client.GetAsync(new Uri("/settings/export", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("application/json", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", file.Headers.CacheControl!.ToString());
        Assert.Equal("attachment", file.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Matches("^quotation-calculator-[0-9]{4}-[0-9]{2}-[0-9]{2}\\.json$", file.Content.Headers.ContentDisposition.FileNameStar!);

        // What Cashflow Planner needs of the file (docs/integrations.md there).
        var document = JsonNode.Parse(await file.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(("quotation-calculator-suite-export", 1), ((string)document["format"]!, (int)document["formatVersion"]!));
        var customers = document["data"]!["customers"]!.AsArray().ToDictionary(c => (int)c!["id"]!, c => (string)c!["name"]!);
        var accepted = document["data"]!["quotations"]!.AsArray().Single(q => (string)q!["status"]! == "accepted")!;
        Assert.Equal("Leipomo Ruiskukka Oy", customers[(int)accepted["customerId"]!]);
        Assert.Matches("^Q-[0-9]{4}-0002$", (string)accepted["number"]!);
        Assert.Equal("EUR", (string)accepted["currencyCode"]!);
        Assert.Matches("^[0-9]{1,13}(\\.[0-9]{1,28})?$", (string)accepted["totalIncludingVat"]!);
        Assert.All(new[] { "issueDate", "validUntil" }, d => Assert.Matches("^[0-9]{4}-[0-9]{2}-[0-9]{2}$", (string)accepted[d]!));

        // The costs are there, as the page tells.
        Assert.NotNull(accepted["lines"]![0]!["unitCost"]);
    }

    [Fact]
    public async Task Regular_users_cannot_open_administration_pages()
    {
        var client = await SignedInAsync(DemoData.UserEmail, DemoData.UserPassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct)).StatusCode);
        foreach (var path in new[] { "/settings", "/settings/export", "/users" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.DoesNotContain("/login", Html.Location(response), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Sign_out_requires_the_antiforgery_token_and_ends_the_session()
    {
        var client = await SignedInAsync();
        var forged = await client.PostAsync(new Uri("/account/logout", UriKind.Relative), new FormUrlEncodedContent([]), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);

        var page = await client.GetStringAsync(new Uri("/quotes", UriKind.Relative), Ct);
        var token = Html.HiddenFields(page)["__RequestVerificationToken"];
        var signedOut = await client.PostAsync(new Uri("/account/logout", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }), Ct);
        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);

        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task A_password_reset_signs_out_existing_sessions()
    {
        await using var isolated = new AppFactory();
        var client = isolated.Client();
        var page = await client.GetStringAsync(new Uri("/login", UriKind.Relative), Ct);
        var form = new Dictionary<string, string>(Html.HiddenFields(page, "login")) { ["Input.Email"] = DemoData.UserEmail, ["Input.Password"] = DemoData.UserPassword };
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync(new Uri("/login", UriKind.Relative), new FormUrlEncodedContent(form), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct)).StatusCode);

        using var scope = isolated.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        var user = (await users.ListAsync(Ct)).Single(u => u.Email == DemoData.UserEmail);
        Assert.True((await users.ResetPasswordAsync(user.Id, "a brand new password", Ct)).Succeeded);

        var after = await client.GetAsync(new Uri("/quotes", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.StartsWith("/login", Html.Location(after), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Language_switch_sets_a_cookie_and_ignores_external_return_addresses()
    {
        var client = app.Client();
        var response = await client.GetAsync(new Uri("/culture/en?returnUrl=https%3A%2F%2Fevil.example%2F", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", Html.Location(response));
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".AspNetCore.Culture=c%3Den-GB", StringComparison.Ordinal));

        var login = await client.GetStringAsync(new Uri("/login", UriKind.Relative), Ct);
        Assert.Contains("<html lang=\"en\"", login, StringComparison.Ordinal);
        Assert.Contains("Sign in", login, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(new Uri("/culture/sv", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task The_default_language_is_finnish()
    {
        var login = await app.Client().GetStringAsync(new Uri("/login", UriKind.Relative), Ct);
        Assert.Contains("<html lang=\"fi\"", login, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Theme_stylesheet_uses_the_configured_accent_colour()
    {
        var response = await app.Client().GetAsync(new Uri("/branding/theme.css", UriKind.Relative), Ct);
        Assert.Equal("text/css", response.Content.Headers.ContentType!.MediaType);
        Assert.Matches("^:root\\{--accent:#[0-9a-f]{6};\\}", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Sign_in_attempts_are_rate_limited()
    {
        await using var isolated = new AppFactory();
        var client = isolated.Client();
        var page = await client.GetStringAsync(new Uri("/login", UriKind.Relative), Ct);
        var form = new Dictionary<string, string>(Html.HiddenFields(page, "login")) { ["Input.Email"] = "x@example.com", ["Input.Password"] = "wrong password" };
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 12; i++)
        {
            statuses.Add((await client.PostAsync(new Uri("/login", UriKind.Relative), new FormUrlEncodedContent(form), Ct)).StatusCode);
        }

        Assert.All(statuses.Take(10), s => Assert.Equal(HttpStatusCode.BadRequest, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }
}

public sealed class AppFactoryFixture : IAsyncDisposable
{
    public AppFactory App { get; } = new();

    public ValueTask DisposeAsync() => App.DisposeAsync();
}
