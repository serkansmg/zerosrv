using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

/// <summary>Signs open pages out when the account was disabled, deleted, or its password or role changed.</summary>
public sealed class RevalidatingAuthentication(
    ILoggerFactory loggers, IDbContextFactory<AppDbContext> databases, IOptions<IdentityOptions> options)
    : RevalidatingServerAuthenticationStateProvider(loggers)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromSeconds(30);

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken ct)
    {
        var claims = options.Value.ClaimsIdentity;
        var id = state.User.FindFirstValue(claims.UserIdClaimType);
        var stamp = state.User.FindFirstValue(claims.SecurityStampClaimType);
        await using var db = await databases.CreateDbContextAsync(ct);
        return await db.Users.AnyAsync(u => u.Id == id && u.SecurityStamp == stamp && u.IsActive, ct);
    }
}
