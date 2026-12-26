using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using QuotationCalculator.Web.Services;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Auth;

/// <summary>
/// Signs out cookies whose user was deactivated, whose password or role changed or whose session the single sign-on
/// provider has ended, and discards the session's tokens
/// for the other apps of the suite.
/// </summary>
public sealed class CookieSessionEvents(UserService users, SuiteTokenStore tokens) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        BackchannelLogout.NameSession(principal, context.Properties);
        if (principal is null || await users.ValidateSessionAsync(principal) is null)
        {
            tokens.Remove(principal);
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}

/// <summary>Re-checks the signed-in user of an open interactive session every minute.</summary>
public sealed class RevalidatingAuthStateProvider(ILoggerFactory loggerFactory, IServiceScopeFactory scopeFactory, SuiteTokenStore tokens)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        var principal = authenticationState.User;
        await using var scope = scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        if (await users.ValidateSessionAsync(principal, cancellationToken) is null)
        {
            tokens.Remove(principal);
            return false;
        }

        return true;
    }
}
