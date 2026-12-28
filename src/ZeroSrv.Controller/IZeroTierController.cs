using ZeroSrv.Controller.Rules;

namespace ZeroSrv.Controller;

public interface IZeroTierController
{
    Task<ControllerStatus> GetStatusAsync(CancellationToken ct = default);

    Task<IReadOnlyList<NetworkSummary>> GetNetworksAsync(CancellationToken ct = default);
    Task<NetworkDetail> GetNetworkAsync(string networkId, CancellationToken ct = default);
    Task<NetworkSummary> CreateNetworkAsync(string name, Ipv4Subnet subnet, CancellationToken ct = default);
    Task UpdateNetworkAsync(string networkId, NetworkChanges changes, CancellationToken ct = default);
    Task DeleteNetworkAsync(string networkId, CancellationToken ct = default);

    Task<NetworkRules> GetRulesAsync(string networkId, CancellationToken ct = default);
    Task UpdateRulesAsync(string networkId, NetworkRules content, CancellationToken ct = default);

    Task<IReadOnlyList<Member>> GetMembersAsync(string networkId, CancellationToken ct = default);
    /// <summary>Adds a device before it joins. Fails with <see cref="ControllerError.AlreadyExists"/> when it is on the network.</summary>
    Task AddMemberAsync(string networkId, string memberId, MemberChanges content, CancellationToken ct = default);
    Task UpdateMemberAsync(string networkId, string memberId, MemberChanges changes, CancellationToken ct = default);
    Task RemoveMemberAsync(string networkId, string memberId, CancellationToken ct = default);
}

public sealed record ControllerStatus(string Address, string Version, bool Online);

public sealed record NetworkSummary(
    string Id, string Name, bool IsPrivate, string? Subnet, int AuthorizedCount, int MemberCount)
{
    public int BannedCount { get; init; }

    public int PendingCount => Math.Max(0, MemberCount - AuthorizedCount - BannedCount);
}

public enum ControllerError { Unreachable, Unauthorized, NotFound, AlreadyExists, Forbidden, Banned, HasBans, PublicNetwork, Failed }

public sealed class ControllerException(ControllerError error, Exception? inner = null)
    : Exception($"ZeroTier controller: {error}", inner)
{
    public ControllerError Error { get; } = error;
}
