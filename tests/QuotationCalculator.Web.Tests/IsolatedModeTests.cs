using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuotationCalculator.Web.Auth;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Tests;

public sealed class IsolatedModeTests
{
    private const string Password = "a long enough password";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Page(string path) => new(path, UriKind.Relative);

    /// <summary>Every setting that would connect out, and single sign-on as the only way in.</summary>
    private static Dictionary<string, string> Everything(string value = "true")
    {
        var settings = FakeOidcProvider.Settings(localLogin: false);
        settings["SUITE_INTERNAL_URL"] = "http://portal.example.test";
        settings["SUITE_CATALOG_URL"] = "http://prices.example.test";
        settings["SUITE_CONTRACT_URL"] = "http://contracts.example.test";
        settings["SUITE_PROJECT_DRAFT_URL"] = "http://projects.example.test";
        settings["SUITE_TIME_PROJECT_URL"] = "http://timesheet.example.test";
        settings["SUITE_INVOICE_DRAFT_URL"] = "http://invoices.example.test";
        settings["SUITE_DIRECTORY_URL"] = "http://customers.example.test,http://directory.example.test";
        settings["ISOLATED_MODE"] = value;
        settings["Logging:LogLevel:Default"] = "Information";
        return settings;
    }

    private static SuiteSettings Load(Dictionary<string, string> settings) =>
        SuiteSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(settings!).Build());

    private static async Task<HttpClient> SignInAsync(AppFactory app, string email, string password)
    {
        var client = app.Client();
        var form = Html.HiddenFields(await client.GetStringAsync(Page("/login"), Ct), "login");
        form["Input.Email"] = email;
        form["Input.Password"] = password;
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync(Page("/login"), new FormUrlEncodedContent(form), Ct)).StatusCode);
        return client;
    }

    [Fact]
    public void Isolated_mode_wins_over_the_other_settings_and_false_changes_nothing()
    {
        var on = Load(Everything());
        Assert.Equal((true, false, true, false, false), (on.Isolated, on.Enabled, on.LocalLogin, on.SuiteBarEnabled, on.KeepsTokens));
        Assert.Equal((false, false, false, ""), (on.CatalogEnabled, on.ContractsEnabled, on.DirectoryEnabled, on.SuiteUrl));
        Assert.Equal((false, false, false, 0), (on.ProjectsEnabled, on.TimeProjectsEnabled, on.InvoicesEnabled, on.DirectoryUrls.Count));
        Assert.Equal(
        [
            "AUTH_LOCAL_LOGIN", "OIDC_CLIENT_SECRET", "OIDC_ISSUER", "OIDC_PROVIDER_NAME", "SUITE_CATALOG_URL",
            "SUITE_CONTRACT_URL", "SUITE_DIRECTORY_URL", "SUITE_INTERNAL_URL", "SUITE_INVOICE_DRAFT_URL", "SUITE_PROJECT_DRAFT_URL", "SUITE_TIME_PROJECT_URL", "SUITE_URL",
        ], on.Ignored.Order(StringComparer.Ordinal));

        var off = Load(Everything("false"));
        Assert.Equal((false, true, false, true, true), (off.Isolated, off.Enabled, off.LocalLogin, off.SuiteBarEnabled, off.CatalogEnabled));
        Assert.Empty(off.Ignored);
        Assert.False(Load([]).Isolated);
        Assert.Contains("ISOLATED_MODE must be true or false", Assert.Throws<InvalidOperationException>(() => Load(Everything("ture"))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_app_works_alone_with_every_outbound_setting_given()
    {
        var log = new Lines();
        await using var app = new AppFactory { Settings = Everything(), TestServices = s => s.AddLogging(l => l.AddProvider(log)) };
        var anonymous = app.Client();
        var login = await anonymous.GetStringAsync(Page("/login"), Ct);
        Assert.Contains("type=\"password\"", login, StringComparison.Ordinal);
        Assert.DoesNotContain("auth/oidc/login", login, StringComparison.Ordinal);
        foreach (var path in new[] { "/auth/oidc/login", "/api/suite/summary", "/api/suite/feed", "/api/suite/agenda", "/api/suite/notifications", "/api/suite/cashflow", "/api/suite/directory", "/api/suite/customer-records?customer=customer:1", "/api/suite/demo", "/api/suite/export" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(Page(path), Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.PostAsync(Page(BackchannelLogout.Path), null, Ct)).StatusCode);

        // The log has the names of the ignored settings, never their values.
        var ignored = Assert.Single(log.All, l => l.StartsWith("Isolated mode", StringComparison.Ordinal));
        Assert.Contains("OIDC_ISSUER", ignored, StringComparison.Ordinal);
        Assert.DoesNotContain("example.test", ignored, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeOidcProvider.ClientSecret, ignored, StringComparison.Ordinal);

        // Administrators see the badge on every page and the reason in the settings.
        var admin = await SignInAsync(app, DemoData.AdminEmail, DemoData.AdminPassword);
        await admin.GetAsync(Page("/culture/en?returnUrl=/"), Ct);
        var settings = await admin.GetStringAsync(Page("/settings"), Ct);
        Assert.Contains("isolated-badge\">Isolated<", settings, StringComparison.Ordinal);
        Assert.Contains("this app makes no outbound connections", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("suite.example.test", settings, StringComparison.Ordinal);
        Assert.Contains("isolated-badge", await admin.GetStringAsync(Page("/quotes"), Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.GetAsync(Page("/suite-bar"), Ct)).StatusCode);

        await admin.GetAsync(Page("/culture/fi?returnUrl=/"), Ct);
        settings = WebUtility.HtmlDecode(await admin.GetStringAsync(Page("/settings"), Ct));
        Assert.Contains("isolated-badge\">Eristetty<", settings, StringComparison.Ordinal);
        Assert.Contains("ei avaa yhteyksiä ulospäin", settings, StringComparison.Ordinal);

        using (var scope = app.Services.CreateScope())
        {
            var created = await scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync(new UserInput("plain@example.com", "Plain", UserRole.User, Password), Ct);
            Assert.True(created.Succeeded);
        }

        var plain = await SignInAsync(app, "plain@example.com", Password);
        Assert.DoesNotContain("isolated-badge", await plain.GetStringAsync(Page("/quotes"), Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_connects_out_not_even_a_client_added_later()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var address = new Uri($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/");
        await using var app = new AppFactory { Settings = Everything() };
        var clients = app.Services.GetRequiredService<IHttpClientFactory>();
        foreach (var name in new[] { PriceListCatalog.HttpClientName, "a client added later" })
        {
            using var client = clients.CreateClient(name);
            var refused = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(address, Ct));
            Assert.Contains("Isolated mode", refused.Message, StringComparison.Ordinal);
        }

        Assert.False(server.Pending());

        // The sign-in handlers have clients of their own, so they do not exist at all.
        Assert.Equal(["Cookies"], (await app.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync()).Select(s => s.Name));
    }

    [Fact]
    public async Task When_everybody_used_single_sign_on_the_code_in_the_log_opens_the_setup()
    {
        await using var app = new AppFactory { Settings = Everything() };
        var client = app.Client();
        Assert.StartsWith("/login", Html.Location(await client.GetAsync(Page("/setup"), Ct)), StringComparison.Ordinal);

        // The only administrator came from single sign-on, so nobody has a password that opens the settings.
        AppUser ada;
        var databases = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            await db.Users.Where(u => u.Role == UserRole.Admin).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.User), Ct);
            var settings = await db.Settings.SingleAsync(Ct);
            settings.CompanyName = "Real Company Oy";
            ada = new AppUser { DisplayName = "Ada", Email = "ada@example.com", Role = UserRole.Admin, OidcSubject = "sub-ada" };
            db.Users.Add(ada);
            await db.SaveChangesAsync(Ct);
        }

        Assert.Equal("/setup", Html.Location(await client.GetAsync(Page("/login"), Ct)));
        await client.GetAsync(Page("/culture/en?returnUrl=/"), Ct);

        async Task<HttpResponseMessage> SetUpAsync(string code)
        {
            var page = await client.GetStringAsync(Page("/setup"), Ct);
            Assert.DoesNotContain("id=\"company\"", page, StringComparison.Ordinal);
            var form = Html.HiddenFields(page, "setup");
            form["Input.Code"] = code;
            form["Input.DisplayName"] = "Somebody";
            form["Input.Email"] = "ADA@example.com";
            form["Input.Password"] = Password;
            form["Input.Confirmation"] = Password;
            return await client.PostAsync(Page("/setup"), new FormUrlEncodedContent(form), Ct);
        }

        foreach (var wrong in new[] { "", "0123456789abcdef01234567" })
        {
            var refused = await SetUpAsync(wrong);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("Code: is not correct", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            Assert.False((await db.Users.SingleAsync(u => u.Id == ada.Id, Ct)).HasPassword);
        }

        // The code is in the log at the start of an app in this state.
        var log = new Lines();
        await using (var restarted = app.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddLogging(l => l.AddProvider(log)))))
        {
            var code = restarted.Services.GetRequiredService<SetupCode>().Value;
            Assert.Single(log.All, l => l.Contains(code, StringComparison.Ordinal));
        }

        Assert.Equal(HttpStatusCode.Redirect, (await SetUpAsync(app.Services.GetRequiredService<SetupCode>().Value)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Page("/settings"), Ct)).StatusCode);
        await using (var db = await databases.CreateDbContextAsync(Ct))
        {
            var user = await db.Users.SingleAsync(u => u.Email == "ada@example.com", Ct);
            Assert.Equal((ada.Id, "Ada", "sub-ada", true), (user.Id, user.DisplayName, user.OidcSubject, user.HasPassword));
            Assert.Equal("Real Company Oy", (await db.Settings.SingleAsync(Ct)).CompanyName);
        }

        // Now there is an administrator, so the page is closed.
        Assert.StartsWith("/login", Html.Location(await app.Client().GetAsync(Page("/setup"), Ct)), StringComparison.Ordinal);
    }

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> All { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            All.Enqueue(formatter(state, exception));

        public void Dispose()
        {
        }
    }
}
