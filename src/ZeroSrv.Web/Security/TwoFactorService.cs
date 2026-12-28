using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using QRCoder;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

/// <summary>Codes from an authenticator app (TOTP) as a second step after the password, with recovery codes.</summary>
public sealed class TwoFactorService(UserManager<AppUser> users, IUserStore<AppUser> store, IDataProtectionProvider protection, IMemoryCache used, AppDbContext db)
{
    private const string Scheme = "zerosrv-2fa", StampClaim = "stamp";
    private const int RecoveryCodeCount = 10;
    private static readonly Lock Gate = new();
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    private ITimeLimitedDataProtector Protector(AppUser user) =>
        protection.CreateProtector("ZeroSrv.TwoFactor.Setup", user.Id).ToTimeLimitedDataProtector();

    /// <summary>A new key. It travels in the form, sealed, and is saved only after the app has proved that it works.</summary>
    public (string Key, string Sealed) NewKey(AppUser user)
    {
        var key = users.GenerateNewAuthenticatorKey();
        return (key, Protector(user).Protect(key, TimeSpan.FromMinutes(30)));
    }

    public string? Unseal(AppUser user, string? sealedKey)
    {
        try { return Protector(user).Unprotect(sealedKey ?? ""); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    public static string QrCode(AppUser user, string key)
    {
        var uri = $"otpauth://totp/ZeroSrv:{Uri.EscapeDataString(user.UserName!)}?secret={key}&issuer=ZeroSrv&digits=6";
        using var data = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        using var qr = new SvgQRCode(data);
        return qr.GetGraphic(4, "#000000", "#ffffff", sizingMode: SvgQRCode.SizingMode.ViewBoxAttribute);
    }

    /// <summary>Turns the second step on and returns the recovery codes, or null when the code does not fit the key.</summary>
    public async Task<IReadOnlyList<string>?> EnableAsync(AppUser user, string key, string? code)
    {
        // Not saved unless the code is right: nothing below the check runs otherwise.
        await ((IUserAuthenticatorKeyStore<AppUser>)store).SetAuthenticatorKeyAsync(user, key, CancellationToken.None);
        if (!await VerifyAppCodeAsync(user, Digits(code))) return null;

        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        // Also changes the security stamp, which ends the user's other sessions.
        var result = await users.SetTwoFactorEnabledAsync(user, true);
        return result.Succeeded ? [.. codes!] : throw new InvalidOperationException(result.ToString());
    }

    /// <summary>Accepts a code from the app or a recovery code. Failures count towards the account lockout.</summary>
    public async Task<bool> VerifyAsync(AppUser user, string? code)
    {
        // The stamp the caller checked. A new one means the password, role or status changed meanwhile.
        var stamp = user.SecurityStamp;
        // Codes sent at the same moment would all see the same failure count, and most failures would not be saved.
        await OneAtATime.WaitAsync();
        try
        {
            await db.Entry(user).ReloadAsync();
            return user.SecurityStamp == stamp && user is { IsActive: true, TwoFactorEnabled: true } && await VerifyAndCountAsync(user, code);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task<bool> VerifyAndCountAsync(AppUser user, string? code)
    {
        if (await users.IsLockedOutAsync(user)) return false;
        var digits = Digits(code);
        var valid = digits.Length == 6
            ? await VerifyAppCodeAsync(user, digits)
            : (await users.RedeemTwoFactorRecoveryCodeAsync(user, (code ?? "").Trim().ToUpperInvariant())).Succeeded;
        if (valid)
        {
            await users.ResetAccessFailedCountAsync(user);
            return true;
        }

        // Something else, such as a password attempt, may have changed the account meanwhile. The failure must still count.
        for (var attempt = 0; attempt < 5 && !(await users.AccessFailedAsync(user)).Succeeded; attempt++)
            await db.Entry(user).ReloadAsync();
        return false;
    }

    /// <summary>Remembers for a few minutes that the password was right. This alone opens no page.</summary>
    public static Task BeginAsync(HttpContext context, AppUser user) =>
        context.SignInAsync(IdentityConstants.TwoFactorUserIdScheme, new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim(StampClaim, user.SecurityStamp!)], Scheme)));

    public async Task<AppUser?> PendingAsync(HttpContext context)
    {
        var principal = (await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme)).Principal;
        if (principal?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } id) return null;
        return await users.FindByIdAsync(id) is { IsActive: true, TwoFactorEnabled: true } user
            && user.SecurityStamp == principal.FindFirstValue(StampClaim) ? user : null;
    }

    private async Task<bool> VerifyAppCodeAsync(AppUser user, string code)
    {
        if (!await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code)) return false;
        // A code stays valid for a few minutes to allow for clock differences; whoever saw it must not use it again.
        lock (Gate)
        {
            var key = (nameof(TwoFactorService), user.Id, code);
            if (used.TryGetValue(key, out _)) return false;
            used.Set(key, true, TimeSpan.FromMinutes(10));
            return true;
        }
    }

    private static string Digits(string? code)
    {
        var text = string.Concat((code ?? "").Where(c => !char.IsWhiteSpace(c)));
        return text.All(char.IsAsciiDigit) ? text : "";
    }
}
