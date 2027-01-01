using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web;
using QuotationCalculator.Web.Auth;
using QuotationCalculator.Web.Components;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Endpoints;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;
using QuotationCalculator.Web.Suite;

var builder = WebApplication.CreateBuilder(args);
var options = builder.Configuration.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();
var suite = SuiteSettings.Load(builder.Configuration);
var dataDirectory = Path.GetFullPath(options.DataDirectory, builder.Environment.ContentRootPath);
Directory.CreateDirectory(dataDirectory);
if (!OperatingSystem.IsWindows())
{
    File.SetUnixFileMode(dataDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
}

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(suite);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContextFactory<AppDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? $"Data Source={Path.Combine(dataDirectory, "quotations.db")}"));

builder.Services.AddDataProtection()
    .SetApplicationName("quotation-calculator")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));

builder.Services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<UserService>();
builder.Services.AddSingleton<SetupCode>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<CustomerService>();
builder.Services.AddScoped<QuoteService>();
builder.Services.AddScoped<CostImportService>();
builder.Services.AddScoped<QuotationDraftService>();
builder.Services.AddSingleton<Localizer>();
builder.Services.AddScoped<CookieSessionEvents>();
builder.Services.AddSingleton<SuiteTokenStore>();
builder.Services.AddScoped<PriceListCatalog>();
builder.Services.AddScoped<SuiteDraftSender>();
builder.Services.AddScoped<ContractReminderDrafts>();
builder.Services.AddScoped<QuoteDrafts>();
builder.Services.AddScoped<SuiteDirectoryLookup>();
builder.Services.AddSingleton<SuiteBarClient>();
// Every HTTP client goes through the gate, which refuses in isolated mode.
builder.Services.ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(() => new OutboundGate(suite)));
// Calls to the other apps of the suite and to the dashboard's suite bar: no redirects (they would carry the person's token elsewhere) and no cookies.
builder.Services.AddHttpClient(PriceListCatalog.HttpClientName, c => c.Timeout = SuiteTokenStore.CallTimeout)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });

var authentication = builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "qc_auth";
        o.Cookie.HttpOnly = true;
        // With single sign-on the session starts on the provider's cross-site redirect back to the app, so the browser
        // would not send a Strict cookie on the first page after it.
        o.Cookie.SameSite = suite.Enabled ? SameSiteMode.Lax : SameSiteMode.Strict;
        o.Cookie.SecurePolicy = options.SecureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        o.LoginPath = "/login";
        o.AccessDeniedPath = "/";
        o.ReturnUrlParameter = "returnUrl";
        o.ExpireTimeSpan = SuiteTokenStore.SessionLifetime;
        o.SlidingExpiration = true;
        o.EventsType = typeof(CookieSessionEvents);
    });
if (suite.Enabled)
{
    authentication.AddSingleSignOn(suite, options.SecureCookies);
}

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, RevalidatingAuthStateProvider>();
builder.Services.AddAntiforgery(o =>
{
    o.Cookie.Name = "qc_af";
    o.Cookie.SecurePolicy = options.SecureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
});

// Sign-in and first-run setup attempts: 10 per minute per client address.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        HttpMethods.IsPost(context.Request.Method) && context.Request.Path.Value is "/login" or "/setup"
            ? RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
            : RateLimitPartition.GetNoLimiter(string.Empty));
});

builder.Services.Configure<RequestLocalizationOptions>(o =>
{
    var cultures = new[] { new CultureInfo("fi-FI"), new CultureInfo("en-GB") };
    o.DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture("fi-FI");
    o.SupportedCultures = cultures;
    o.SupportedUICultures = cultures;
    o.FallBackToParentCultures = true;
    o.FallBackToParentUICultures = true;
});

if (options.ForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });
}

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(o => o.DetailedErrors = builder.Environment.IsDevelopment());

var app = builder.Build();

await DatabaseInitializer.InitializeAsync(app.Services, options.SeedDemoData, options.DemoDataLanguage);

if (suite.Isolated)
{
    SetupCode.LogIsolated(app.Logger, suite.Ignored.Count > 0 ? string.Join(", ", suite.Ignored) : "none");
    await using var scope = app.Services.CreateAsyncScope();
    if (await scope.ServiceProvider.GetRequiredService<UserService>().SetupStateAsync(isolated: true) == SetupState.Code)
    {
        SetupCode.LogCode(app.Logger, app.Services.GetRequiredService<SetupCode>().Value);
    }
}

if (options.ForwardedHeaders)
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
    if (options.SecureCookies)
    {
        app.UseHsts();
    }
}

app.UseSecurityHeaders(suite.IssuerOrigin);
// Friendly 404 pages for page requests only. Re-executing a rejected POST would replay its form through the
// antiforgery check and turn a 400 into a 500.
app.UseWhen(
    context => HttpMethods.IsGet(context.Request.Method),
    branch => branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
app.UseRequestLocalization();
app.UseRateLimiter();
app.UseLocalLoginGuard(suite);
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapAppEndpoints();
app.MapSingleSignOn();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

await app.RunAsync();

/// <summary>Entry point, public for integration tests.</summary>
public partial class Program;
