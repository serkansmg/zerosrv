using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ZeroSrv.Controller.Rules;

namespace ZeroSrv.Controller;

/// <summary>
/// Client for the ZeroTier controller API (1.16). The HttpClient must carry the base address
/// and the <c>X-ZT1-Auth</c> header.
/// </summary>
public sealed class ZeroTierControllerClient(HttpClient http) : IZeroTierController
{
    public const string AuthHeader = "X-ZT1-Auth";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ControllerStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var status = await SendAsync<StatusDto>(HttpMethod.Get, "status", null, ct);
        return new ControllerStatus(status.Address, status.Version, status.Online);
    }

    public async Task<IReadOnlyList<NetworkSummary>> GetNetworksAsync(CancellationToken ct = default)
    {
        // One request for every network and its member counts, instead of one per network.
        var list = await SendAsync<NetworkListDto>(HttpMethod.Get, "unstable/controller/network", null, ct);
        return [.. list.Data.Select(ToSummary)];
    }

    public async Task<NetworkSummary> CreateNetworkAsync(string name, Ipv4Subnet subnet, CancellationToken ct = default)
    {
        var status = await GetStatusAsync(ct);
        var body = new
        {
            name,
            @private = true,
            v4AssignMode = new { zt = true },
            routes = new[] { new { target = subnet.ToString() } },
            ipAssignmentPools = new[]
            {
                new { ipRangeStart = subnet.FirstHost.ToString(), ipRangeEnd = subnet.LastHost.ToString() }
            }
        };
        // Six underscores ask the controller to pick a free network ID.
        return ToSummary(await SendAsync<NetworkDto>(
            HttpMethod.Post, $"controller/network/{status.Address}______", body, ct));
    }

    public async Task<NetworkDetail> GetNetworkAsync(string networkId, CancellationToken ct = default)
    {
        var n = await SendAsync<NetworkDto>(HttpMethod.Get, NetworkPath(networkId), null, ct);
        return new NetworkDetail
        {
            Id = n.Id,
            Name = n.Name ?? "",
            IsPrivate = n.Private,
            AutoAssignIpv4 = n.V4AssignMode?.Zt ?? false,
            Ipv6 = new Ipv6Modes(
                n.V6AssignMode?.Zt ?? false, n.V6AssignMode?.Rfc4193 ?? false, n.V6AssignMode?.SixPlane ?? false),
            EnableBroadcast = n.EnableBroadcast,
            Mtu = n.Mtu,
            Routes = [.. (n.Routes ?? []).Where(r => r.Target is not null).Select(r => new NetworkRoute(r.Target!, r.Via))],
            Pools = [.. (n.IpAssignmentPools ?? []).Select(p => IpRange.TryParse(p.IpRangeStart, p.IpRangeEnd, out var range) ? range : null).OfType<IpRange>()],
            Dns = ReadDns(n.Dns)
        };
    }

    public async Task UpdateNetworkAsync(string networkId, NetworkChanges changes, CancellationToken ct = default)
    {
        // Only the fields present in the body change. The controller replaces lists and v6AssignMode as a whole.
        var body = new Dictionary<string, object>();
        if (changes.Name is { } name) body["name"] = name;
        if (changes.IsPrivate is { } isPrivate) body["private"] = isPrivate;
        if (changes.EnableBroadcast is { } broadcast) body["enableBroadcast"] = broadcast;
        if (changes.Mtu is { } mtu) body["mtu"] = mtu;
        if (changes.AutoAssignIpv4 is { } v4) body["v4AssignMode"] = new { zt = v4 };
        if (changes.Ipv6 is { } v6) body["v6AssignMode"] = new Ipv6Dto(v6.FromPool, v6.Rfc4193, v6.SixPlane);
        if (changes.Routes is { } routes) body["routes"] = routes.Select(r => new { target = r.Target, via = r.Via });
        if (changes.Pools is { } pools)
        {
            body["ipAssignmentPools"] = pools.Select(p =>
                new { ipRangeStart = p.Start.ToString(), ipRangeEnd = p.End.ToString() });
        }
        // An empty object clears DNS; the controller ignores null.
        if (changes.Dns is { } dns)
            body["dns"] = dns.Servers.Count == 0 ? new { } : new { domain = dns.Domain, servers = dns.Servers };

        // A POST to an unknown ID would create that network, so make sure it still exists.
        await SendAsync<JsonElement>(HttpMethod.Get, NetworkPath(networkId), null, ct);
        await SendAsync<JsonElement>(HttpMethod.Post, NetworkPath(networkId), body, ct);
    }

    public Task DeleteNetworkAsync(string networkId, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Delete, NetworkPath(networkId), null, ct);

    public async Task<NetworkRules> GetRulesAsync(string networkId, CancellationToken ct = default)
    {
        var network = await SendAsync<JsonObject>(HttpMethod.Get, NetworkPath(networkId), null, ct);
        return new NetworkRules(List("rules"), List("capabilities"), List("tags"));

        JsonArray List(string name) => (network[name] as JsonArray)?.DeepClone().AsArray() ?? [];
    }

    public async Task UpdateRulesAsync(string networkId, NetworkRules content, CancellationToken ct = default)
    {
        // "rulesSource" would be ignored; the controller applies only these three lists.
        var body = new JsonObject
        {
            ["rules"] = content.Rules.DeepClone(),
            ["capabilities"] = content.Capabilities.DeepClone(),
            ["tags"] = content.Tags.DeepClone()
        };
        await SendAsync<JsonElement>(HttpMethod.Get, NetworkPath(networkId), null, ct);
        await SendAsync<JsonElement>(HttpMethod.Post, NetworkPath(networkId), body, ct);
    }

    public async Task<IReadOnlyList<Member>> GetMembersAsync(string networkId, CancellationToken ct = default)
    {
        var members = SendAsync<MemberListDto>(HttpMethod.Get, $"unstable/{NetworkPath(networkId)}/member", null, ct);
        var peers = SendAsync<List<PeerDto>>(HttpMethod.Get, "peer", null, ct);
        await Task.WhenAll(members, peers);

        var peerById = (await peers).ToDictionary(p => p.Address);
        return [.. (await members).Data.Select(m => ToMember(m, peerById.GetValueOrDefault(m.Id)))];
    }

    public async Task AddMemberAsync(string networkId, string memberId, MemberChanges content, CancellationToken ct = default)
    {
        // A POST would also create an unknown network, and overwrite a member that joined meanwhile.
        await SendAsync<JsonElement>(HttpMethod.Get, NetworkPath(networkId), null, ct);
        var path = MemberPath(networkId, memberId);
        try { await SendAsync<JsonElement>(HttpMethod.Get, path, null, ct); }
        catch (ControllerException ex) when (ex.Error == ControllerError.NotFound)
        {
            await SendAsync<JsonElement>(HttpMethod.Post, path, ToBody(content), ct);
            return;
        }
        throw new ControllerException(ControllerError.AlreadyExists);
    }

    public async Task UpdateMemberAsync(
        string networkId, string memberId, MemberChanges changes, CancellationToken ct = default)
    {
        // A POST would create an unknown member, bringing a removed device back with access.
        await SendAsync<JsonElement>(HttpMethod.Get, MemberPath(networkId, memberId), null, ct);
        await SendAsync<JsonElement>(HttpMethod.Post, MemberPath(networkId, memberId), ToBody(changes), ct);
    }

    private static Dictionary<string, object> ToBody(MemberChanges changes)
    {
        var body = new Dictionary<string, object>();
        if (changes.Name is { } name) body["name"] = name;
        if (changes.IsAuthorized is { } authorized) body["authorized"] = authorized;
        if (changes.IsBridge is { } bridge) body["activeBridge"] = bridge;
        if (changes.IpAddresses is { } ips) body["ipAssignments"] = ips;
        if (changes.Tags is { } tags) body["tags"] = tags.Select(t => new[] { t.Id, t.Value });
        if (changes.Capabilities is { } capabilities) body["capabilities"] = capabilities;
        return body;
    }

    public Task RemoveMemberAsync(string networkId, string memberId, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Delete, MemberPath(networkId, memberId), null, ct);

    // IDs reach this class from the address bar; anything but a plain ID must not become part of a path.
    private static string NetworkPath(string networkId) => $"controller/network/{RequireHex(networkId, 16)}";

    private static string MemberPath(string networkId, string memberId) =>
        $"{NetworkPath(networkId)}/member/{RequireHex(memberId, 10)}";

    private static string RequireHex(string id, int length) =>
        id.Length == length && id.All(char.IsAsciiHexDigit) ? id : throw new ControllerException(ControllerError.NotFound);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);

        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new ControllerException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ControllerError.Unauthorized,
                    HttpStatusCode.NotFound => ControllerError.NotFound,
                    _ => ControllerError.Failed
                });
            }

            return await response.Content.ReadFromJsonAsync<T>(Json, ct)
                ?? throw new ControllerException(ControllerError.Failed);
        }
        catch (HttpRequestException ex)
        {
            throw new ControllerException(ControllerError.Unreachable, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ControllerException(ControllerError.Unreachable, ex);
        }
        catch (JsonException ex)
        {
            throw new ControllerException(ControllerError.Failed, ex);
        }
    }

    private static NetworkSummary ToSummary(NetworkDto n) => new(
        n.Id, n.Name ?? "", n.Private,
        n.Routes?.FirstOrDefault(r => string.IsNullOrEmpty(r.Via))?.Target,
        n.Meta?.AuthorizedMemberCount ?? 0, n.Meta?.TotalMemberCount ?? 0);

    private static Member ToMember(MemberDto m, PeerDto? peer)
    {
        var path = peer?.Paths?.Where(p => p is { Active: true, Expired: false }).OrderByDescending(p => p.Preferred).FirstOrDefault();
        // ZeroTier removes silent peers from the list, so a listed peer without any path is reached through a relay
        // (a new member starts this way). Paths that all went quiet mean the device was there and left.
        var connection = path is not null ? MemberConnection.Direct
            : peer is null or { Paths.Count: > 0 } ? MemberConnection.Offline
            : MemberConnection.Relayed;
        var version = peer is { VersionMajor: >= 0 } ? peer.Version
            : m.VMajor >= 0 ? $"{m.VMajor}.{m.VMinor}.{m.VRev}" : null;
        // Physical addresses arrive as "ip/port".
        return new Member(m.Id, m.Name ?? "", m.Authorized, m.ActiveBridge, m.IpAssignments ?? [],
            connection, path?.Address?.Split('/')[0], version)
        {
            Tags = [.. (m.Tags ?? []).Where(t => t.Length == 2).Select(t => new MemberTag(t[0], t[1]))],
            Capabilities = m.Capabilities ?? []
        };
    }

    // The controller returns [], {"domain":null} or a full object, depending on the network's history.
    private static DnsSettings ReadDns(JsonElement dns)
    {
        if (dns.ValueKind != JsonValueKind.Object) return DnsSettings.None;
        var domain = dns.TryGetProperty("domain", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()! : "";
        string[] servers = dns.TryGetProperty("servers", out var s) && s.ValueKind == JsonValueKind.Array
            ? [.. s.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!)]
            : [];
        return new DnsSettings(domain, servers);
    }

    private sealed record StatusDto(string Address, string Version, bool Online);
    private sealed record NetworkListDto(List<NetworkDto> Data);
    private sealed record NetworkDto(
        string Id, string? Name, bool Private, bool EnableBroadcast, int Mtu, List<RouteDto>? Routes,
        List<PoolDto>? IpAssignmentPools, Ipv4Dto? V4AssignMode, Ipv6Dto? V6AssignMode, JsonElement Dns, MetaDto? Meta);
    private sealed record RouteDto(string? Target, string? Via);
    private sealed record PoolDto(string? IpRangeStart, string? IpRangeEnd);
    private sealed record Ipv4Dto(bool Zt);
    private sealed record Ipv6Dto(bool Zt, bool Rfc4193, [property: JsonPropertyName("6plane")] bool SixPlane);
    private sealed record MetaDto(int AuthorizedMemberCount, int TotalMemberCount);
    private sealed record MemberListDto(List<MemberDto> Data);
    private sealed record MemberDto(
        string Id, string? Name, bool Authorized, bool ActiveBridge, List<string>? IpAssignments,
        List<uint[]>? Tags, List<uint>? Capabilities, int VMajor, int VMinor, int VRev);
    private sealed record PeerDto(string Address, string? Version, int VersionMajor, List<PathDto>? Paths);
    private sealed record PathDto(bool Active, bool Expired, bool Preferred, string? Address);
}
