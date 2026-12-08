using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using QuotationCalculator.Web.Auth;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Endpoints;
using QuotationCalculator.Web.Localization;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Suite;

/// <summary>
/// Sign-in through an OpenID Connect provider such as the Keycloak of JSP-IT Business Suite: authorization code flow
/// with PKCE, state and nonce. The provider's person is linked to a local user, who then gets the same cookie session
/// as after a password sign-in.
/// </summary>
public static partial class SingleSignOn
{
    /// <summary>The OpenID Connect sign-in scheme.</summary>
    public const string Scheme = "oidc";

    /// <summary>The bearer scheme for the provider's access tokens, used only by the suite endpoints (summary, feed, agenda, demo).</summary>
    public const string BearerScheme = "suite-bearer";

    public const string LoginPath = "/auth/oidc/login";
    public const string CallbackPath = "/auth/oidc/callback";

    /// <summary>Set for a minute when the sign-in page has sent the browser to single sign-on by itself.</summary>
    public const string AutoRedirectCookie = "qc_sso_auto";

    private const string IdTokenName = "id_token";

    public static AuthenticationBuilder AddSingleSignOn(this AuthenticationBuilder builder, SuiteSettings suite, bool secureCookies)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(suite);
        // A local suite may run its provider on plain http; metadata over http is allowed only then.
        var httpsMetadata = suite.Issuer.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        var cookieSecurity = secureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;

        builder.AddOpenIdConnect(Scheme, o =>
        {
            o.Authority = suite.Issuer;
            o.RequireHttpsMetadata = httpsMetadata;
            o.ClientId = suite.ClientId;
            o.ClientSecret = suite.ClientSecret;
            o.ResponseType = OpenIdConnectResponseType.Code;
            // The code comes back in the query string of a top-level GET: a cross-site form post (the default
            // form_post mode) would not carry the SameSite=Lax correlation and nonce cookies.
            o.ResponseMode = OpenIdConnectResponseMode.Query;
            o.UsePkce = true;
            o.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
            o.Scope.Clear();
            o.Scope.Add("openid");
            o.Scope.Add("profile");
            o.Scope.Add("email");
            o.CallbackPath = CallbackPath;
            o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            o.SaveTokens = false;
            o.GetClaimsFromUserInfoEndpoint = false;
            o.MapInboundClaims = false;
            o.DisableTelemetry = true;
            o.TokenValidationParameters.NameClaimType = "name";

            // State, nonce and PKCE verifier live for ten minutes in HttpOnly cookies. They must be SameSite=Lax:
            // the callback is a cross-site navigation from the provider.
            o.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(10);
            o.ProtocolValidator.NonceLifetime = TimeSpan.FromMinutes(10);
            o.CorrelationCookie.Name = "qc_oidc_state.";
            o.CorrelationCookie.SameSite = SameSiteMode.Lax;
            o.CorrelationCookie.SecurePolicy = cookieSecurity;
            o.NonceCookie.Name = "qc_oidc_nonce.";
            o.NonceCookie.SameSite = SameSiteMode.Lax;
            o.NonceCookie.SecurePolicy = cookieSecurity;

            o.Events = new OpenIdConnectEvents
            {
                // The redirect URI comes from the configured public URL, never from request headers.
                OnRedirectToIdentityProvider = context =>
                {
                    context.ProtocolMessage.RedirectUri = suite.RedirectUri;
                    return Task.CompletedTask;
                },
                OnTokenValidated = KeepIdToken,
                OnTicketReceived = TicketReceivedAsync,
                OnRemoteFailure = RemoteFailureAsync,
            };
        });

        builder.AddJwtBearer(BearerScheme, o =>
        {
            o.Authority = suite.Issuer;
            o.RequireHttpsMetadata = httpsMetadata;
            o.Audience = suite.ClientId;
            o.MapInboundClaims = false;
            o.TokenValidationParameters.ValidateIssuer = true;
            o.TokenValidationParameters.ValidateAudience = true;
            o.TokenValidationParameters.ValidateLifetime = true;
            o.TokenValidationParameters.ValidateIssuerSigningKey = true;
            o.TokenValidationParameters.RequireExpirationTime = true;
            o.TokenValidationParameters.NameClaimType = "name";
        });
        return builder;
    }

    public static void MapSingleSignOn(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // GET /auth/oidc/login?next=/path starts single sign-on.
        app.MapGet(LoginPath, async (HttpContext http, SuiteSettings suite, Localizer l, ILoggerFactory loggers, string? next) =>
        {
            if (!suite.Enabled)
            {
                return Results.NotFound();
            }

            try
            {
                await http.ChallengeAsync(Scheme, new AuthenticationProperties { RedirectUri = AppEndpoints.SafeReturnUrl(next) });
            }
            catch (Exception e) when (IsUnavailable(e))
            {
                LogUnavailable(loggers.CreateLogger(typeof(SingleSignOn)), e);
                await SsoErrorPage.WriteAsync(http, StatusCodes.Status503ServiceUnavailable, l["sso.unavailable"]);
            }

            return Results.Empty;
        }).AllowAnonymous();

        app.MapSuiteSummary();
        app.MapSuiteFeed();
        app.MapSuiteAgenda();
        app.MapSuiteDemo();
    }

    /// <summary>
    /// With single sign-on only, the sign-in page has nothing to offer but the single sign-on button, so it starts single
    /// sign-on by itself: a person who has a session at the provider gets in without a click. Returns the address to
    /// go to, or null to show the page: password sign-in is on, or the page already did this within the last minute
    /// (which stops a loop if the session cookie is not kept). The caller leaves out the pages with a message.
    /// </summary>
    public static string? AutomaticSignInUrl(HttpContext http, SuiteSettings suite, AppOptions options, string? returnUrl)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(suite);
        if (suite.LocalLogin || http.Request.Cookies.ContainsKey(AutoRedirectCookie))
        {
            return null;
        }

        http.Response.Cookies.Append(AutoRedirectCookie, "1", AppEndpoints.FlashCookie(http, options, TimeSpan.FromSeconds(60)));
        return LoginPath + "?next=" + Uri.EscapeDataString(AppEndpoints.SafeReturnUrl(returnUrl));
    }

    /// <summary>
    /// Where the browser goes after the local session has ended: the provider's end-session endpoint for a session
    /// that came from single sign-on, or null.
    /// </summary>
    public static async Task<string?> EndSessionUrlAsync(HttpContext http, SuiteSettings suite, string? idToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(suite);
        if (!suite.Enabled || string.IsNullOrEmpty(idToken))
        {
            return null;
        }

        var options = http.RequestServices.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(Scheme);
        try
        {
            var configuration = await options.ConfigurationManager!.GetConfigurationAsync(http.RequestAborted);
            return string.IsNullOrEmpty(configuration.EndSessionEndpoint)
                ? null
                : QueryHelpers.AddQueryString(configuration.EndSessionEndpoint, new Dictionary<string, string?>
                {
                    ["client_id"] = suite.ClientId,
                    ["post_logout_redirect_uri"] = suite.PostLogoutRedirectUri,
                    ["id_token_hint"] = idToken,
                });
        }
        catch (Exception e) when (IsUnavailable(e))
        {
            LogUnavailable(http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SingleSignOn)), e);
            return null;
        }
    }

    /// <summary>The ID token kept with a single sign-on session, for signing out at the provider.</summary>
    public static async Task<string?> SessionIdTokenAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var session = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return session.Properties?.GetTokenValue(IdTokenName);
    }

    /// <summary>
    /// Maps a verified identity to an active local user. On failure returns the HTTP status and the message key to
    /// show instead.
    /// </summary>
    public static async Task<(AppUser? User, int Status, string Message)> ResolveAsync(UserService users, SsoIdentity identity, bool signIn,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(identity);
        if (identity.Role is not { } role)
        {
            return (null, StatusCodes.Status403Forbidden, "sso.noAccess");
        }

        if (UserService.Normalize(identity.Email).Length == 0)
        {
            return (null, StatusCodes.Status403Forbidden, "sso.noEmail");
        }

        var result = await users.LinkSingleSignOnAsync(identity.Subject, identity.Email, identity.EmailVerified, identity.Name, role, signIn, ct);
        return result.Outcome switch
        {
            SsoLinkOutcome.Success => (result.User, StatusCodes.Status200OK, string.Empty),
            SsoLinkOutcome.Inactive => (null, StatusCodes.Status403Forbidden, "sso.inactive"),
            _ => (null, StatusCodes.Status403Forbidden, "sso.emailConflict"),
        };
    }

    /// <summary>The provider could not be reached (discovery, key set or token endpoint).</summary>
    public static bool IsUnavailable(Exception e)
    {
        for (var inner = e; inner is not null; inner = inner.InnerException)
        {
            if (inner is HttpRequestException or TaskCanceledException
                || (inner is InvalidOperationException && inner.Message.Contains("IDX20803", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Keeps the ID token with the session, for signing out at the provider.</summary>
    private static Task KeepIdToken(TokenValidatedContext context)
    {
        var idToken = context.TokenEndpointResponse?.IdToken ?? context.ProtocolMessage?.IdToken;
        if (!string.IsNullOrEmpty(idToken))
        {
            context.Properties ??= new AuthenticationProperties();
            context.Properties.StoreTokens([new AuthenticationToken { Name = IdTokenName, Value = idToken }]);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Links the person to a local user once the response has passed every check, the nonce included (the handler
    /// checks the nonce only after the TokenValidated event), and replaces the provider's claims with the app's own.
    /// </summary>
    private static async Task TicketReceivedAsync(TicketReceivedContext context)
    {
        var http = context.HttpContext;
        var suite = http.RequestServices.GetRequiredService<SuiteSettings>();
        var l = http.RequestServices.GetRequiredService<Localizer>();
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SingleSignOn));
        var identity = context.Principal is null ? null : SsoIdentity.FromClaims(context.Principal, suite.ClientId);
        if (identity is null)
        {
            await SsoErrorPage.WriteAsync(http, StatusCodes.Status400BadRequest, l["sso.failed"]);
            context.HandleResponse();
            return;
        }

        var (user, status, message) = await ResolveAsync(http.RequestServices.GetRequiredService<UserService>(), identity, signIn: true, http.RequestAborted);
        if (user is null)
        {
            LogRefused(logger, message);
            await SsoErrorPage.WriteAsync(http, status, l[message]);
            context.HandleResponse();
            return;
        }

        // The same session as after a password sign-in, with the ID token kept above.
        context.Principal = AppClaims.CreatePrincipal(user);
        context.Properties ??= new AuthenticationProperties();
        context.Properties.IsPersistent = false;
    }

    private static async Task RemoteFailureAsync(RemoteFailureContext context)
    {
        var http = context.HttpContext;
        var l = http.RequestServices.GetRequiredService<Localizer>();
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SingleSignOn));
        var unavailable = context.Failure is not null && IsUnavailable(context.Failure);
        LogFailed(logger, context.Failure?.Message ?? "unknown error");
        await SsoErrorPage.WriteAsync(http, unavailable ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status400BadRequest,
            unavailable ? l["sso.unavailable"] : l["sso.failed"]);
        context.HandleResponse();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Single sign-on provider is not reachable")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Single sign-on failed: {Reason}")]
    private static partial void LogFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Single sign-on refused: {Reason}")]
    private static partial void LogRefused(ILogger logger, string reason);
}
