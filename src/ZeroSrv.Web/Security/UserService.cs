using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

public enum UserError { None, InvalidName, NameTaken, WeakPassword, OwnAccount, NotFound }

/// <param name="Networks">Null when the user may use every network.</param>
public sealed record UserRow(string Id, string Name, UserRole Role, bool IsActive, DateTime CreatedAt, DateTime? LastSignInAt, bool TwoFactorEnabled,
    IReadOnlyList<string>? Networks);

/// <summary>User administration. Every method requires the administrator role.</summary>
public sealed class UserService(IServiceScopeFactory scopes, ICurrentUser current, IOptions<IdentityOptions> options)
{
    // Nobody can change their own account here, so the caller always remains as an administrator. One change at a
    // time, or two administrators could remove each other at the same moment.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<IReadOnlyList<UserRow>> ListAsync(CancellationToken ct = default)
    {
        await current.RequireAsync(UserRole.Admin, ct);
        await using var scope = scopes.CreateAsyncScope();
        var users = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking()
            .Include(u => u.Networks).OrderBy(u => u.NormalizedUserName).ToListAsync(ct);
        return [.. users.Select(u => new UserRow(u.Id, u.UserName!, u.Role, u.IsActive, u.CreatedAt, u.LastSignInAt, u.TwoFactorEnabled,
            u.IsLimited ? [.. u.Networks.Select(n => n.NetworkId)] : null))];
    }

    /// <summary>Creates a user. Without a password a strong one is generated and returned, to be shown once.</summary>
    /// <param name="networks">The only networks the user may use, or null for all.</param>
    public async Task<(UserError Error, string? Generated)> CreateAsync(
        string name, UserRole role, string? password = null, bool mustChange = true, IReadOnlyCollection<string>? networks = null)
    {
        await current.RequireAsync(UserRole.Admin);
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var generated = string.IsNullOrEmpty(password) ? GeneratePassword() : null;
        var user = new AppUser { UserName = name.Trim(), Role = role, MustChangePassword = mustChange, IsLimited = networks is not null };
        user.Networks.AddRange((networks ?? []).Select(n => new UserNetwork { UserId = user.Id, NetworkId = n }));
        var result = await users.CreateAsync(user, generated ?? password!);
        if (result.Succeeded) return (UserError.None, generated);
        return (result.Errors.First().Code switch
        {
            nameof(IdentityErrorDescriber.DuplicateUserName) => UserError.NameTaken,
            nameof(IdentityErrorDescriber.InvalidUserName) => UserError.InvalidName,
            _ => UserError.WeakPassword
        }, null);
    }

    public Task<UserError> SetRoleAsync(string id, UserRole role) =>
        ChangeAsync(id, (_, user) =>
        {
            user.Role = role;
            return Task.CompletedTask;
        });

    /// <param name="networks">The only networks the user may use, or null for all.</param>
    public Task<UserError> SetNetworksAsync(string id, IReadOnlyCollection<string>? networks) =>
        ChangeAsync(id, (_, user) =>
        {
            user.IsLimited = networks is not null;
            user.Networks.RemoveAll(n => networks?.Contains(n.NetworkId) != true);
            user.Networks.AddRange((networks ?? []).Except(user.Networks.Select(n => n.NetworkId))
                .Select(n => new UserNetwork { UserId = id, NetworkId = n }).ToList());
            return Task.CompletedTask;
        });

    public Task<UserError> SetActiveAsync(string id, bool active) =>
        ChangeAsync(id, (_, user) =>
        {
            user.IsActive = active;
            return Task.CompletedTask;
        });

    public Task<UserError> DeleteAsync(string id) =>
        ChangeAsync(id, (users, user) => users.DeleteAsync(user), deletes: true);

    /// <summary>For someone who lost both the phone and the recovery codes.</summary>
    public Task<UserError> DisableTwoFactorAsync(string id) =>
        ChangeAsync(id, (_, user) =>
        {
            user.TwoFactorEnabled = false;
            return Task.CompletedTask;
        });

    public async Task<(UserError Error, string? Generated)> ResetPasswordAsync(string id, string? password = null, bool mustChange = true)
    {
        var generated = string.IsNullOrEmpty(password) ? GeneratePassword() : null;
        if ((generated ?? password!).Length < options.Value.Password.RequiredLength) return (UserError.WeakPassword, null);
        var error = await ChangeAsync(id, (users, user) =>
        {
            user.PasswordHash = users.PasswordHasher.HashPassword(user, generated ?? password!);
            user.MustChangePassword = mustChange;
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
            return Task.CompletedTask;
        });
        return (error, error == UserError.None ? generated : null);
    }

    private async Task<UserError> ChangeAsync(
        string id, Func<UserManager<AppUser>, AppUser, Task> change, bool deletes = false)
    {
        await Gate.WaitAsync();
        try
        {
            // Checked inside the gate: the caller may have been demoted while waiting.
            var me = await current.RequireAsync(UserRole.Admin);
            if (me.Id == id) return UserError.OwnAccount;

            await using var scope = scopes.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            if (await users.FindByIdAsync(id) is not { } user) return UserError.NotFound;
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Entry(user).Collection(u => u.Networks).LoadAsync();

            await change(users, user);
            // Before Identity marks everything it finds as changed, which would miss new networks.
            db.ChangeTracker.DetectChanges();
            // A new stamp ends the user's open sessions and saves the changes.
            if (!deletes) Ensure(await users.UpdateSecurityStampAsync(user));
            return UserError.None;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Code)));
    }

    // Without look-alike characters, because it is often read out or typed by hand. 16 of 56 is over 90 bits.
    internal static string GeneratePassword() =>
        RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 16);
}
