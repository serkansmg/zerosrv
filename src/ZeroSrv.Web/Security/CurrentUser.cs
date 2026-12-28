using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroSrv.Controller;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

public interface ICurrentUser
{
    /// <summary>Returns the signed-in user, or throws <see cref="ControllerError.Forbidden"/>.</summary>
    Task<AppUser> RequireAsync(UserRole minimum, CancellationToken ct = default);
}

/// <summary>
/// Reads the user from the database for every operation. A page can stay open for days, so the role in its
/// cookie may be long out of date.
/// </summary>
public sealed class CurrentUser(
    AuthenticationStateProvider authentication, IDbContextFactory<AppDbContext> databases, IOptions<IdentityOptions> options)
    : ICurrentUser
{
    public async Task<AppUser> RequireAsync(UserRole minimum, CancellationToken ct = default)
    {
        var principal = (await authentication.GetAuthenticationStateAsync()).User;
        if (principal.FindFirstValue(options.Value.ClaimsIdentity.UserIdClaimType) is not { } id) throw Forbidden();

        await using var db = await databases.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().Include(u => u.Networks).SingleOrDefaultAsync(u => u.Id == id, ct);
        var stamp = principal.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType);
        return user is { IsActive: true, MustChangePassword: false } && user.SecurityStamp == stamp && user.Role >= minimum
            ? user
            : throw Forbidden();
    }

    private static ControllerException Forbidden() => new(ControllerError.Forbidden);
}
