using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QuotationCalculator.Web.Auth;
using QuotationCalculator.Web.Data;
using QuotationCalculator.Web.Suite;

namespace QuotationCalculator.Web.Services;

public enum SignInOutcome
{
    Success,
    InvalidCredentials,
    LockedOut,
}

public sealed record SignInResult(SignInOutcome Outcome, AppUser? User);

public sealed record UserInput(string Email, string DisplayName, UserRole Role, string Password);

public enum SsoLinkOutcome
{
    Success,

    /// <summary>A user has the email address, but the provider has not verified it, so it cannot be linked.</summary>
    EmailUnverified,

    /// <summary>The user with the email address is linked to another single sign-on account, or is a demo user.</summary>
    EmailLinkedToOther,

    /// <summary>The user is deactivated in the app.</summary>
    Inactive,
}

public sealed record SsoLinkResult(SsoLinkOutcome Outcome, AppUser? User);

public sealed class UserService(IDbContextFactory<AppDbContext> dbFactory, IPasswordHasher<AppUser> hasher, TimeProvider clock)
{
    public const int MinPasswordLength = 10;
    public const int MaxPasswordLength = 128;
    public const int MaxFailedSignIns = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    // Verifying against a fixed hash when the user does not exist keeps response times similar.
    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<AppUser>().HashPassword(new AppUser(), "not-a-real-password"));

    public async Task<bool> AnyUsersAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Users.AnyAsync(ct);
    }

    /// <summary>Whether the page that creates the first administrator is open, and whether it asks for the <see cref="SetupCode"/>.</summary>
    public async Task<SetupState> SetupStateAsync(bool isolated, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return !await db.Users.AnyAsync(ct) ? SetupState.First
            : isolated && !await db.Users.AnyAsync(u => u.Role == UserRole.Admin && u.IsActive && !u.IsDemo && u.PasswordHash != "", ct) ? SetupState.Code
            : SetupState.Done;
    }

    public async Task<SignInResult> SignInAsync(string? email, string? password, CancellationToken ct = default)
    {
        var normalized = Normalize(email);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = normalized.Length == 0 ? null : await db.Users.SingleOrDefaultAsync(u => u.Email == normalized, ct);
        if (user is null || !user.IsActive || !user.HasPassword || user.IsDemo)
        {
            hasher.VerifyHashedPassword(new AppUser(), DummyHash.Value, password ?? string.Empty);
            return new(SignInOutcome.InvalidCredentials, null);
        }

        var now = clock.GetUtcNow();
        if (user.LockedUntil > now)
        {
            return new(SignInOutcome.LockedOut, null);
        }

        var verified = hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? string.Empty);
        if (verified == PasswordVerificationResult.Failed)
        {
            user.FailedSignIns++;
            if (user.FailedSignIns >= MaxFailedSignIns)
            {
                user.FailedSignIns = 0;
                user.LockedUntil = now + LockoutDuration;
            }

            await db.SaveChangesAsync(ct);
            return new(user.LockedUntil > now ? SignInOutcome.LockedOut : SignInOutcome.InvalidCredentials, null);
        }

        if (verified == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, password!);
        }

        user.FailedSignIns = 0;
        user.LockedUntil = null;
        user.LastSignInAt = now;
        await db.SaveChangesAsync(ct);
        return new(SignInOutcome.Success, user);
    }

    /// <summary>Returns the user if the account is active and its security stamp still matches the session.</summary>
    public async Task<AppUser?> ValidateSessionAsync(int userId, string? stamp, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        return user is { IsActive: true } && user.SecurityStamp == stamp ? user : null;
    }

    /// <summary>The same for a signed-in person, and null also when the single sign-on provider has ended the session.</summary>
    public async Task<AppUser?> ValidateSessionAsync(ClaimsPrincipal principal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.UserId() is not { } id || await ValidateSessionAsync(id, principal.FindFirstValue(AppClaims.SecurityStamp), ct) is not { } user)
        {
            return null;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await BackchannelLogout.HasEndedAsync(db, principal, ct) ? null : user;
    }

    public async Task<AppUser?> FindAsync(int userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
    }

    /// <summary>
    /// Finds or creates the local user of a single sign-on identity and brings their name, email address and role up
    /// to date: (1) the user linked to the subject; (2) otherwise the user with the email address, if the provider
    /// has verified it, which then gets linked; (3) otherwise a new user without a password. The provider decides
    /// the role, so the last-administrator rule does not apply. A deactivated user stays deactivated.
    /// </summary>
    public async Task<SsoLinkResult> LinkSingleSignOnAsync(string subject, string email, bool emailVerified, string? name, UserRole role,
        bool signIn, CancellationToken ct = default)
    {
        try
        {
            return await LinkOnceAsync(subject, email, emailVerified, name, role, signIn, ct);
        }
        catch (DbUpdateException)
        {
            // The dashboard asks for several things at once, so a new person's first requests may all try to add the
            // user. The others find the user that the first one added.
            return await LinkOnceAsync(subject, email, emailVerified, name, role, signIn, ct);
        }
    }

    private async Task<SsoLinkResult> LinkOnceAsync(string subject, string email, bool emailVerified, string? name, UserRole role,
        bool signIn, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        email = Normalize(email);
        ArgumentException.ThrowIfNullOrEmpty(email);
        name = string.IsNullOrWhiteSpace(name) ? email : name.Trim();
        if (name.Length > 100)
        {
            name = name[..100];
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.OidcSubject == subject, ct);
        if (user is not null)
        {
            // Take a changed address only if no other user has it.
            if (user.Email != email && !await db.Users.AnyAsync(u => u.Email == email && u.Id != user.Id, ct))
            {
                user.Email = email;
            }
        }
        else
        {
            // A request at the same moment may have added or linked this very person since the question above.
            user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);
            if (user is null)
            {
                user = new AppUser { Email = email, OidcSubject = subject, Role = role, CreatedAt = now };
                db.Users.Add(user);
            }
            else if (user.IsDemo || (user.OidcSubject is not null && user.OidcSubject != subject))
            {
                // A demo user of the suite's example data is never a real person.
                return new(SsoLinkOutcome.EmailLinkedToOther, null);
            }
            else if (user.OidcSubject is null && !emailVerified)
            {
                return new(SsoLinkOutcome.EmailUnverified, null);
            }
            else
            {
                user.OidcSubject = subject;
            }
        }

        if (!user.IsActive)
        {
            return new(SsoLinkOutcome.Inactive, null);
        }

        if (user.Role != role)
        {
            // Like a role change by an administrator, this signs out the user's other sessions.
            user.Role = role;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        user.DisplayName = name;
        if (signIn)
        {
            user.LastSignInAt = now;
        }

        await db.SaveChangesAsync(ct);
        return new(SsoLinkOutcome.Success, user);
    }

    public async Task<List<AppUser>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Users.AsNoTracking().OrderBy(u => u.DisplayName).ToListAsync(ct);
    }

    public async Task<ServiceResult<AppUser>> CreateAsync(UserInput input, CancellationToken ct = default)
    {
        var errors = new List<FieldError>();
        Check.Email(errors, nameof(UserInput.Email), input.Email, required: true);
        Check.Required(errors, nameof(UserInput.DisplayName), input.DisplayName, 100);
        ValidatePassword(errors, nameof(UserInput.Password), input.Password);
        if (!Enum.IsDefined(input.Role))
        {
            errors.Add(new(nameof(UserInput.Role), ErrorCodes.OutOfRange));
        }

        if (errors.Count > 0)
        {
            return ServiceResult<AppUser>.Fail(errors);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var email = Normalize(input.Email);
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return ServiceResult<AppUser>.Fail(nameof(UserInput.Email), ErrorCodes.Duplicate);
        }

        var user = new AppUser
        {
            Email = email,
            DisplayName = input.DisplayName.Trim(),
            Role = input.Role,
            CreatedAt = clock.GetUtcNow(),
        };
        user.PasswordHash = hasher.HashPassword(user, input.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return ServiceResult<AppUser>.Success(user);
    }

    /// <summary>Creates the first administrator. Fails if any user already exists.</summary>
    public async Task<ServiceResult<AppUser>> CreateFirstAdminAsync(UserInput input, CancellationToken ct = default)
    {
        if (await AnyUsersAsync(ct))
        {
            return ServiceResult<AppUser>.Fail(string.Empty, ErrorCodes.Duplicate);
        }

        return await CreateAsync(input with { Role = UserRole.Admin }, ct);
    }

    /// <summary>
    /// For isolated mode when everybody has used single sign-on: gives the user with the email address a password and the
    /// administrator's role, or creates the user. The caller has checked the <see cref="SetupCode"/>. Fails when an
    /// administrator can already sign in.
    /// </summary>
    public async Task<ServiceResult<AppUser>> CreateIsolatedAdminAsync(UserInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await SetupStateAsync(isolated: true, ct) != SetupState.Code)
        {
            return ServiceResult<AppUser>.Fail(string.Empty, ErrorCodes.Duplicate);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var email = Normalize(input.Email);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email && !u.IsDemo, ct);
        if (user is null)
        {
            return await CreateAsync(input with { Role = UserRole.Admin }, ct);
        }

        var errors = new List<FieldError>();
        ValidatePassword(errors, nameof(UserInput.Password), input.Password);
        if (errors.Count > 0)
        {
            return ServiceResult<AppUser>.Fail(errors);
        }

        user.Role = UserRole.Admin;
        user.IsActive = true;
        user.PasswordHash = hasher.HashPassword(user, input.Password);
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        return ServiceResult<AppUser>.Success(user);
    }

    public Task<ServiceResult> SetRoleAsync(int userId, UserRole role, CancellationToken ct = default) =>
        UpdateAsync(userId, u => u.Role = role, removesAdmin: role != UserRole.Admin, ct);

    public Task<ServiceResult> SetActiveAsync(int userId, bool active, CancellationToken ct = default) =>
        UpdateAsync(userId, u => u.IsActive = active, removesAdmin: !active, ct);

    public async Task<ServiceResult> ResetPasswordAsync(int userId, string newPassword, CancellationToken ct = default)
    {
        var errors = new List<FieldError>();
        ValidatePassword(errors, "Password", newPassword);
        if (errors.Count > 0)
        {
            return new ServiceResult(errors);
        }

        return await UpdateAsync(userId, u =>
        {
            u.PasswordHash = hasher.HashPassword(u, newPassword);
            u.FailedSignIns = 0;
            u.LockedUntil = null;
        }, removesAdmin: false, ct);
    }

    public async Task<ServiceResult> ChangePasswordAsync(int userId, string currentPassword, string newPassword, string confirmation, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || !user.HasPassword)
        {
            return ServiceResult.Fail(string.Empty, ErrorCodes.NotFound);
        }

        if (hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword ?? string.Empty) == PasswordVerificationResult.Failed)
        {
            return ServiceResult.Fail("CurrentPassword", ErrorCodes.WrongPassword);
        }

        var errors = new List<FieldError>();
        ValidatePassword(errors, "NewPassword", newPassword);
        if (newPassword != confirmation)
        {
            errors.Add(new("Confirmation", ErrorCodes.PasswordMismatch));
        }

        if (errors.Count > 0)
        {
            return new ServiceResult(errors);
        }

        user.PasswordHash = hasher.HashPassword(user, newPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok;
    }

    public static void ValidatePassword(List<FieldError> errors, string field, string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
        {
            errors.Add(new(field, ErrorCodes.PasswordTooShort));
        }
        else if (password.Length > MaxPasswordLength)
        {
            errors.Add(new(field, ErrorCodes.PasswordTooLong));
        }
    }

    public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    private async Task<ServiceResult> UpdateAsync(int userId, Action<AppUser> change, bool removesAdmin, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return ServiceResult.Fail(string.Empty, ErrorCodes.NotFound);
        }

        if (removesAdmin && user.Role == UserRole.Admin && user.IsActive
            && !await db.Users.AnyAsync(u => u.Id != userId && u.Role == UserRole.Admin && u.IsActive, ct))
        {
            return ServiceResult.Fail(string.Empty, ErrorCodes.LastAdmin);
        }

        change(user);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok;
    }
}
