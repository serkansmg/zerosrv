using Microsoft.EntityFrameworkCore;
using ZeroSrv.Controller;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

/// <summary>
/// Bans devices from a network. A device that keeps asking cannot be stopped from asking, and the controller lists it
/// again after every removal, so its record is kept without access and out of sight. <see cref="AuthorizedController"/>
/// refuses to give a banned device access. Permission is checked by the controller this class calls.
/// </summary>
public sealed class BanService(IZeroTierController controller, IDbContextFactory<AppDbContext> databases)
{
    /// <summary>Held while access is given or a device is banned, so that the two cannot cross.</summary>
    internal static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task BanAsync(string networkId, string memberId)
    {
        (networkId, memberId) = (networkId.ToLowerInvariant(), memberId.ToLowerInvariant());
        await Gate.WaitAsync();
        try
        {
            // A public network lets everyone in, whatever a member's record says.
            if (!(await controller.GetNetworkAsync(networkId)).IsPrivate) throw new ControllerException(ControllerError.PublicNetwork);
            await controller.UpdateMemberAsync(networkId, memberId, new MemberChanges { IsAuthorized = false });
            await using var db = await databases.CreateDbContextAsync();
            if (await db.Bans.FindAsync(networkId, memberId) is not null) return;
            db.Bans.Add(new BannedMember { NetworkId = networkId, MemberId = memberId });
            await db.SaveChangesAsync();
        }
        finally { Gate.Release(); }
    }

    /// <summary>The device goes back to waiting for approval.</summary>
    public async Task UnbanAsync(string networkId, string memberId)
    {
        (networkId, memberId) = (networkId.ToLowerInvariant(), memberId.ToLowerInvariant());
        // Changes nothing, but fails for anyone who may not edit this network.
        await controller.UpdateMemberAsync(networkId, memberId, new MemberChanges { IsAuthorized = false });
        await using var db = await databases.CreateDbContextAsync();
        await db.Bans.Where(b => b.NetworkId == networkId && b.MemberId == memberId).ExecuteDeleteAsync();
    }
}
