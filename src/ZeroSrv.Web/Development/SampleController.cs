using System.Net;
using System.Security.Cryptography;
using ZeroSrv.Controller;
using ZeroSrv.Controller.Rules;

namespace ZeroSrv.Web.Development;

/// <summary>In-memory controller with sample data, for working on the interface without ZeroTier.</summary>
public sealed class SampleController : IZeroTierController
{
    private const string Address = "a1b2c3d4e5";
    private static readonly string[] Devices =
        ["MacBook Pro", "iPhone", "Muhasebe PC", "NAS", "Yazıcı", "Depo tablet", "Kamera kayıt", "Toplantı odası", "Test sunucusu", "Yönlendirici"];

    private readonly Lock _lock = new();
    private readonly Dictionary<string, NetworkRules> _rules = [];
    private readonly Dictionary<string, (NetworkDetail Detail, List<Member> Members)> _networks = [];

    public SampleController()
    {
        Add("0a1b2c", "Ofis", true, "10.147.17.0/24", 26, 2);
        Add("3d4e5f", "Sunucular", true, "10.20.0.0/24", 12, 0);
        Add("77aa01", "Ev", true, "192.168.192.0/24", 10, 1);
        Add("5c00de", "Saha cihazları", true, "172.27.0.0/16", 318, 0);
        Add("be0042", "Misafir", false, "10.99.0.0/24", 3, 0);
    }

    public Task<ControllerStatus> GetStatusAsync(CancellationToken ct = default) =>
        Task.FromResult(new ControllerStatus(Address, "1.16.2", true));

    public Task<IReadOnlyList<NetworkSummary>> GetNetworksAsync(CancellationToken ct = default)
    {
        lock (_lock)
            return Task.FromResult<IReadOnlyList<NetworkSummary>>([.. _networks.Values.Select(n => ToSummary(n.Detail, n.Members))]);
    }

    public Task<NetworkDetail> GetNetworkAsync(string networkId, CancellationToken ct = default)
    {
        lock (_lock) return Task.FromResult(Find(networkId).Detail);
    }

    public Task<NetworkSummary> CreateNetworkAsync(string name, Ipv4Subnet subnet, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var id = Add(RandomNumberGenerator.GetHexString(6, lowercase: true), name, true, subnet.ToString(), 0, 0);
            return Task.FromResult(ToSummary(_networks[id].Detail, []));
        }
    }

    public Task UpdateNetworkAsync(string networkId, NetworkChanges c, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var (d, members) = Find(networkId);
            _networks[networkId] = (d with
            {
                Name = c.Name ?? d.Name,
                IsPrivate = c.IsPrivate ?? d.IsPrivate,
                AutoAssignIpv4 = c.AutoAssignIpv4 ?? d.AutoAssignIpv4,
                Ipv6 = c.Ipv6 ?? d.Ipv6,
                EnableBroadcast = c.EnableBroadcast ?? d.EnableBroadcast,
                Mtu = c.Mtu ?? d.Mtu,
                Routes = c.Routes ?? d.Routes,
                Pools = c.Pools ?? d.Pools,
                Dns = c.Dns ?? d.Dns
            }, members);
        }
        return Task.CompletedTask;
    }

    public Task<NetworkRules> GetRulesAsync(string networkId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            Find(networkId);
            return Task.FromResult(_rules.GetValueOrDefault(networkId) ?? RuleCompiler.Compile("accept;").Network);
        }
    }

    public Task UpdateRulesAsync(string networkId, NetworkRules content, CancellationToken ct = default)
    {
        lock (_lock)
        {
            Find(networkId);
            _rules[networkId] = content;
        }
        return Task.CompletedTask;
    }

    public Task DeleteNetworkAsync(string networkId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            Find(networkId);
            _networks.Remove(networkId);
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Member>> GetMembersAsync(string networkId, CancellationToken ct = default)
    {
        lock (_lock) return Task.FromResult<IReadOnlyList<Member>>([.. Find(networkId).Members]);
    }

    public Task AddMemberAsync(string networkId, string memberId, MemberChanges content, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var members = Find(networkId).Members;
            if (members.Exists(m => m.Id == memberId)) throw new ControllerException(ControllerError.AlreadyExists);
            members.Add(new Member(memberId, "", false, false, [], MemberConnection.Offline, null, null));
            return UpdateMemberAsync(networkId, memberId, content, ct);
        }
    }

    public Task UpdateMemberAsync(string networkId, string memberId, MemberChanges c, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var (members, i) = FindMember(networkId, memberId);
            var m = members[i];
            members[i] = m with
            {
                Name = c.Name ?? m.Name,
                IsAuthorized = c.IsAuthorized ?? m.IsAuthorized,
                IsBridge = c.IsBridge ?? m.IsBridge,
                IpAddresses = c.IpAddresses ?? m.IpAddresses,
                Tags = c.Tags ?? m.Tags,
                Capabilities = c.Capabilities ?? m.Capabilities
            };
        }
        return Task.CompletedTask;
    }

    public Task RemoveMemberAsync(string networkId, string memberId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var (members, i) = FindMember(networkId, memberId);
            members.RemoveAt(i);
        }
        return Task.CompletedTask;
    }

    private (NetworkDetail Detail, List<Member> Members) Find(string networkId) =>
        _networks.TryGetValue(networkId, out var n) ? n : throw new ControllerException(ControllerError.NotFound);

    private (List<Member> Members, int Index) FindMember(string networkId, string memberId)
    {
        var members = Find(networkId).Members;
        var index = members.FindIndex(m => m.Id == memberId);
        return index >= 0 ? (members, index) : throw new ControllerException(ControllerError.NotFound);
    }

    private string Add(string suffix, string name, bool isPrivate, string range, int memberCount, int pending)
    {
        if (!Ipv4Subnet.TryParse(range, out var subnet)) throw new ArgumentException(range);
        var empty = new NetworkDetail { Id = Address + suffix, Name = name, IsPrivate = isPrivate };
        var move = empty.MoveTo(subnet);
        var first = subnet.FirstHost.GetAddressBytes();
        var members = Enumerable.Range(0, memberCount).Select(i =>
        {
            var waiting = i < pending;
            var connection = waiting || i % 5 == 4 ? MemberConnection.Offline
                : i % 7 == 3 ? MemberConnection.Relayed : MemberConnection.Direct;
            var ip = new IPAddress([first[0], first[1], (byte)(first[2] + i / 250), (byte)(i % 250 + 1)]);
            return new Member(
                $"{0x3f1c0000L + i * 7919L:x10}",
                waiting ? "" : i < Devices.Length ? Devices[i] : $"{Devices[i % Devices.Length]} {i / Devices.Length + 1}",
                !waiting, false, waiting ? [] : [ip.ToString()], connection,
                connection == MemberConnection.Direct ? $"203.0.113.{i % 250 + 1}" : null,
                waiting ? null : i % 3 == 0 ? "1.14.2" : "1.16.2");
        }).ToList();
        _networks[empty.Id] = (empty with { AutoAssignIpv4 = true, Routes = move.Routes!, Pools = move.Pools! }, members);
        return empty.Id;
    }

    private static NetworkSummary ToSummary(NetworkDetail d, List<Member> members) =>
        new(d.Id, d.Name, d.IsPrivate, d.Subnet?.Target, members.Count(m => m.IsAuthorized), members.Count);
}
