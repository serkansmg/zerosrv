using System.Net;
using System.Net.Sockets;

namespace ZeroSrv.Controller;

public sealed record NetworkDetail
{
    public const int MinMtu = 1280, MaxMtu = 10000;

    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public bool IsPrivate { get; init; } = true;
    public bool AutoAssignIpv4 { get; init; }
    public Ipv6Modes Ipv6 { get; init; } = new(false, false, false);
    public bool EnableBroadcast { get; init; } = true;
    public int Mtu { get; init; } = 2800;
    public IReadOnlyList<NetworkRoute> Routes { get; init; } = [];
    public IReadOnlyList<IpRange> Pools { get; init; } = [];
    public DnsSettings Dns { get; init; } = DnsSettings.None;

    /// <summary>The network's own IPv4 range: the first IPv4 route without a gateway.</summary>
    public NetworkRoute? Subnet => Routes.FirstOrDefault(r => r.IsLocal && r.IsIpv4);

    /// <summary>
    /// Members keep addresses outside every route in the controller's records, but never receive them.
    /// </summary>
    public bool IsUsable(string ip) =>
        IPAddress.TryParse(ip, out var address) && Routes.Any(r => r.Contains(address));

    /// <summary>
    /// Moves the network to another IPv4 range. Routes through a gateway, IPv6 and unrelated pools stay.
    /// </summary>
    public NetworkChanges MoveTo(Ipv4Subnet subnet)
    {
        var current = Subnet;
        var route = new NetworkRoute(subnet.ToString());
        return new NetworkChanges
        {
            AutoAssignIpv4 = true,
            Routes = [route, .. Routes.Where(r => r != current && r.Target != route.Target)],
            Pools =
            [
                new IpRange(subnet.FirstHost, subnet.LastHost),
                .. Pools.Where(p => current?.Contains(p.Start) != true && !route.Contains(p.Start))
            ]
        };
    }
}

/// <summary>Fields to change; null leaves a field as it is.</summary>
public sealed record NetworkChanges
{
    public string? Name { get; init; }
    public bool? IsPrivate { get; init; }
    public bool? AutoAssignIpv4 { get; init; }
    public Ipv6Modes? Ipv6 { get; init; }
    public bool? EnableBroadcast { get; init; }
    public int? Mtu { get; init; }
    public IReadOnlyList<NetworkRoute>? Routes { get; init; }
    public IReadOnlyList<IpRange>? Pools { get; init; }
    public DnsSettings? Dns { get; init; }
}

public sealed record Ipv6Modes(bool FromPool, bool Rfc4193, bool SixPlane);

public sealed record NetworkRoute(string Target, string? Via = null)
{
    public bool IsLocal => string.IsNullOrEmpty(Via);
    public bool IsIpv4 => !Target.Contains(':');

    public bool Contains(IPAddress address) => IPNetwork.TryParse(Target, out var network) && network.Contains(address);

    public static bool TryParse(string? target, string? via, out NetworkRoute route)
    {
        route = new NetworkRoute(target?.Trim() ?? "", string.IsNullOrWhiteSpace(via) ? null : via.Trim());
        // IPNetwork silently clears host bits, so compare with what was typed.
        if (!IPNetwork.TryParse(route.Target, out var network)
            || !string.Equals(network.ToString(), route.Target, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return route.Via is null
            || (IpRange.TryParseAddress(route.Via, out var gateway)
                && gateway.AddressFamily == network.BaseAddress.AddressFamily);
    }
}

public sealed record DnsSettings(string Domain, IReadOnlyList<string> Servers)
{
    /// <summary>Limits of the network configuration the controller sends to members.</summary>
    public const int MaxDomainLength = 127;
    public const int MaxServers = 4;

    public static DnsSettings None { get; } = new("", []);

    public static bool TryParse(string? domain, string? servers, out DnsSettings dns)
    {
        string[] list = (servers ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
        dns = new DnsSettings(domain?.Trim() ?? "", list);
        return list.Length <= MaxServers
            && list.All(s => IpRange.TryParseAddress(s, out _))
            && dns.Domain.Length <= MaxDomainLength
            && (dns.Domain.Length == 0) == (list.Length == 0)
            && (dns.Domain.Length == 0 || Uri.CheckHostName(dns.Domain) == UriHostNameType.Dns);
    }
}

public enum MemberConnection { Offline, Direct, Relayed }

public sealed record Member(
    string Id, string Name, bool IsAuthorized, bool IsBridge, IReadOnlyList<string> IpAddresses,
    MemberConnection Connection = MemberConnection.Offline, string? PhysicalAddress = null, string? Version = null)
{
    public IReadOnlyList<MemberTag> Tags { get; init; } = [];
    public IReadOnlyList<uint> Capabilities { get; init; } = [];

    /// <summary>Kept by the panel; the controller does not know bans.</summary>
    public bool IsBanned { get; init; }
}

/// <summary>A tag of the network's rules with this member's value.</summary>
public sealed record MemberTag(uint Id, uint Value);

/// <summary>Fields to change; null leaves a field as it is.</summary>
public sealed record MemberChanges
{
    public string? Name { get; init; }
    public bool? IsAuthorized { get; init; }
    public bool? IsBridge { get; init; }
    public IReadOnlyList<string>? IpAddresses { get; init; }
    public IReadOnlyList<MemberTag>? Tags { get; init; }
    public IReadOnlyList<uint>? Capabilities { get; init; }
}
