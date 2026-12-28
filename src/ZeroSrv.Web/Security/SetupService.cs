using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

/// <summary>
/// First run: the administrator comes from the configuration, or whoever reads the one-time code in the log creates it.
/// Without the code, a stranger who finds the address first could take the panel over.
/// </summary>
public sealed class SetupService(IServiceScopeFactory scopes, IConfiguration configuration, IHostEnvironment environment, ILogger<SetupService> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private byte[]? _code;

    public bool IsNeeded => _code is not null;

    public async Task InitializeAsync()
    {
        await using var scope = scopes.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AnyAsync()) return;
        if (await CreateFromConfigurationAsync(scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>())) return;

        var fixedCode = environment.IsDevelopment() ? configuration["Setup:Code"] : null;
        var code = fixedCode ?? RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 12);
        _code = Encoding.UTF8.GetBytes(Normalize(code));
        logger.LogWarning("ZeroSrv setup code: {Code}  Open the panel and create the administrator.", string.Join('-', code.Chunk(4).Select(c => new string(c))));
    }

    /// <summary>Used once, on an empty database. Later changes to these settings have no effect.</summary>
    private async Task<bool> CreateFromConfigurationAsync(UserManager<AppUser> users)
    {
        var (name, password) = (Setting("AdminUser", "ADMIN_USER")?.Trim(), Setting("AdminPassword", "ADMIN_PASSWORD"));
        if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(password)) return false;

        var result = string.IsNullOrEmpty(name) || string.IsNullOrEmpty(password)
            ? IdentityResult.Failed(new IdentityError { Description = "Both the user name and the password are needed." })
            : await users.CreateAsync(new AppUser { UserName = name, Role = UserRole.Admin }, password);
        if (result.Succeeded) logger.LogInformation("Administrator {User} created from the configuration.", name);
        else logger.LogError("The administrator from the configuration was not created: {Reason} Use the setup code instead.",
            string.Join(' ', result.Errors.Select(e => e.Description)));
        return result.Succeeded;
    }

    // The long names are from the compose files of 2.0 and 2.1.
    private string? Setting(string name, string variable) => configuration[$"Setup:{name}"] ?? configuration[variable];

    /// <summary>Null when the code is wrong or setup is already done.</summary>
    public async Task<(IdentityResult Result, AppUser User)?> CreateAdminAsync(string? code, string name, string password)
    {
        await _gate.WaitAsync();
        try
        {
            if (_code is null || !CryptographicOperations.FixedTimeEquals(_code, Encoding.UTF8.GetBytes(Normalize(code)))) return null;

            await using var scope = scopes.CreateAsyncScope();
            var user = new AppUser { UserName = name.Trim(), Role = UserRole.Admin, LastSignInAt = DateTime.UtcNow };
            var result = await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().CreateAsync(user, password);
            if (result.Succeeded) _code = null;
            return (result, user);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string Normalize(string? code) =>
        new([.. (code ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
}
