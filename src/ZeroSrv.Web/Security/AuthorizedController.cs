using Microsoft.EntityFrameworkCore;
using ZeroSrv.Controller;
using ZeroSrv.Controller.Rules;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Web.Security;

/// <summary>
/// The only controller that pages receive. Every operation checks the user's role and networks here, whatever the page
/// shows. To someone limited to certain networks, the others do not exist.
/// </summary>
public sealed class AuthorizedController(IZeroTierController inner, ICurrentUser user, IDbContextFactory<AppDbContext> databases) : IZeroTierController
{
    public async Task<ControllerStatus> GetStatusAsync(CancellationToken ct = default)
    {
        await user.RequireAsync(UserRole.Viewer, ct);
        return await inner.GetStatusAsync(ct);
    }

    public async Task<IReadOnlyList<NetworkSummary>> GetNetworksAsync(CancellationToken ct = default)
    {
        var current = await user.RequireAsync(UserRole.Viewer, ct);
        var networks = await inner.GetNetworksAsync(ct);
        await using var db = await databases.CreateDbContextAsync(ct);
        var bans = await db.Bans.GroupBy(b => b.NetworkId).ToDictionaryAsync(g => g.Key, g => g.Count(), ct);
        return [.. networks.Where(n => current.CanAccess(n.Id)).Select(n => n with { BannedCount = bans.GetValueOrDefault(n.Id) })];
    }

    public async Task<NetworkSummary> CreateNetworkAsync(string name, Ipv4Subnet subnet, CancellationToken ct = default)
    {
        var current = await user.RequireAsync(UserRole.Operator, ct);
        if (current is { Role: not UserRole.Admin, IsLimited: true }) throw new ControllerException(ControllerError.Forbidden);
        return await inner.CreateNetworkAsync(name, subnet, ct);
    }

    public async Task<NetworkDetail> GetNetworkAsync(string networkId, CancellationToken ct = default) =>
        await inner.GetNetworkAsync(await RequireAsync(UserRole.Viewer, networkId, ct), ct);

    public async Task<NetworkRules> GetRulesAsync(string networkId, CancellationToken ct = default) =>
        await inner.GetRulesAsync(await RequireAsync(UserRole.Viewer, networkId, ct), ct);

    public async Task UpdateRulesAsync(string networkId, NetworkRules content, CancellationToken ct = default) =>
        await inner.UpdateRulesAsync(await RequireAsync(UserRole.Operator, networkId, ct), content, ct);

    public async Task<IReadOnlyList<Member>> GetMembersAsync(string networkId, CancellationToken ct = default)
    {
        networkId = await RequireAsync(UserRole.Viewer, networkId, ct);
        var members = await inner.GetMembersAsync(networkId, ct);
        await using var db = await databases.CreateDbContextAsync(ct);
        var bans = await db.Bans.Where(b => b.NetworkId == networkId).Select(b => b.MemberId).ToHashSetAsync(ct);
        return bans.Count == 0 ? members : [.. members.Select(m => bans.Contains(m.Id) ? m with { IsBanned = true } : m)];
    }

    public async Task UpdateNetworkAsync(string networkId, NetworkChanges changes, CancellationToken ct = default)
    {
        networkId = await RequireAsync(UserRole.Operator, networkId, ct);
        if (changes.IsPrivate != false)
        {
            await inner.UpdateNetworkAsync(networkId, changes, ct);
            return;
        }
        await BanService.Gate.WaitAsync(ct);
        try
        {
            // Would quietly let every banned device in.
            await using var db = await databases.CreateDbContextAsync(ct);
            if (await db.Bans.AnyAsync(b => b.NetworkId == networkId, ct)) throw new ControllerException(ControllerError.HasBans);
            await inner.UpdateNetworkAsync(networkId, changes, ct);
        }
        finally { BanService.Gate.Release(); }
    }

    public Task AddMemberAsync(string networkId, string memberId, MemberChanges content, CancellationToken ct = default) =>
        UnlessBannedAsync(networkId, memberId, (network, member) => inner.AddMemberAsync(network, member, content, ct), ct);

    public async Task UpdateMemberAsync(string networkId, string memberId, MemberChanges changes, CancellationToken ct = default)
    {
        if (changes.IsAuthorized == true)
            await UnlessBannedAsync(networkId, memberId, (network, member) => inner.UpdateMemberAsync(network, member, changes, ct), ct);
        else
            await inner.UpdateMemberAsync(await RequireAsync(UserRole.Operator, networkId, ct), memberId.ToLowerInvariant(), changes, ct);
    }

    public Task RemoveMemberAsync(string networkId, string memberId, CancellationToken ct = default) =>
        UnlessBannedAsync(networkId, memberId, (network, member) => inner.RemoveMemberAsync(network, member, ct), ct);

    public async Task DeleteNetworkAsync(string networkId, CancellationToken ct = default)
    {
        networkId = await RequireAsync(UserRole.Admin, networkId, ct);
        await inner.DeleteNetworkAsync(networkId, ct);
        await using var db = await databases.CreateDbContextAsync(ct);
        await db.Bans.Where(b => b.NetworkId == networkId).ExecuteDeleteAsync(ct);
        await db.UserNetworks.Where(n => n.NetworkId == networkId).ExecuteDeleteAsync(ct);
    }

    private async Task UnlessBannedAsync(string networkId, string memberId, Func<string, string, Task> change, CancellationToken ct)
    {
        networkId = await RequireAsync(UserRole.Operator, networkId, ct);
        memberId = memberId.ToLowerInvariant();
        await BanService.Gate.WaitAsync(ct);
        try
        {
            await using var db = await databases.CreateDbContextAsync(ct);
            if (await db.Bans.AnyAsync(b => b.NetworkId == networkId && b.MemberId == memberId, ct))
                throw new ControllerException(ControllerError.Banned);
            await change(networkId, memberId);
        }
        finally { BanService.Gate.Release(); }
    }

    /// <summary>Returns the ID as the database and the controller write it; ZeroTier also accepts capitals.</summary>
    private async Task<string> RequireAsync(UserRole role, string networkId, CancellationToken ct)
    {
        var current = await user.RequireAsync(role, ct);
        networkId = networkId.ToLowerInvariant();
        return current.CanAccess(networkId) ? networkId : throw new ControllerException(ControllerError.NotFound);
    }
}
