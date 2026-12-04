using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using QuotationCalculator.Web.Services;

namespace QuotationCalculator.Web.Auth;

/// <summary>Signs out cookies whose user was deactivated or whose password or role changed.</summary>
public sealed class CookieSessionEvents(UserService users) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var id = principal?.UserId();
        if (id is null || await users.ValidateSessionAsync(id.Value, principal!.FindFirst(AppClaims.SecurityStamp)?.Value) is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}

/// <summary>Re-checks the signed-in user of an open interactive session every minute.</summary>
public sealed class RevalidatingAuthStateProvider(ILoggerFactory loggerFactory, IServiceScopeFactory scopeFactory)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        var principal = authenticationState.User;
        var id = principal.UserId();
        if (id is null)
        {
            return false;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        return await users.ValidateSessionAsync(id.Value, principal.FindFirst(AppClaims.SecurityStamp)?.Value, cancellationToken) is not null;
    }
}
