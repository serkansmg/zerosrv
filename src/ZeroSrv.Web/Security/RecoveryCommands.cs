using Microsoft.AspNetCore.Identity;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

/// <summary>
/// Way back in for an administrator who is locked out, run inside the container:
/// docker compose exec web zerosrv reset-2fa NAME. Whoever can do that already owns the database.
/// </summary>
public static class RecoveryCommands
{
    private const string TwoFactor = "reset-2fa", Password = "reset-password";

    public static bool Matches(string[] args) => args is [TwoFactor or Password, ..];

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        if (args is not [var command, var name])
        {
            await output.WriteLineAsync($"Usage: {args[0]} USERNAME");
            return 2;
        }

        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (await users.FindByNameAsync(name) is not { } user)
        {
            await output.WriteLineAsync($"No user named {name}.");
            return 1;
        }

        string? password = null;
        if (command == TwoFactor)
        {
            user.TwoFactorEnabled = false;
        }
        else
        {
            password = UserService.GeneratePassword();
            user.PasswordHash = users.PasswordHasher.HashPassword(user, password);
            user.MustChangePassword = true;
        }
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;

        // The new stamp ends the user's open sessions, also in the running panel.
        var result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
        {
            await output.WriteLineAsync($"Not changed: {result}. Try again.");
            return 1;
        }

        await output.WriteLineAsync(password is null
            ? $"Two-step sign-in is off for {user.UserName}."
            : $"Temporary password for {user.UserName}: {password}\nIt must be changed at the next sign-in. Two-step sign-in is unchanged.");
        return 0;
    }
}
