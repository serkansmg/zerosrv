using System.Text.Encodings.Web;
using System.Text.Json;
using ZeroSrv.Controller;
using ZeroSrv.Controller.Rules;

namespace ZeroSrv.Web.Transfer;

/// <summary>
/// One network's settings as a readable JSON file, to keep or to use on another network. Has no members and no
/// secrets. For moving whole networks there is the backup.
/// </summary>
public sealed record NetworkFile
{
    public const long MaxSize = 1024 * 1024;
    private const string FormatName = "zerosrv-network";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        IgnoreReadOnlyProperties = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public required string Format { get; init; }
    public required int Version { get; init; }

    /// <summary>Only tells people which network the file came from.</summary>
    public string Name { get; init; } = "";
    public required bool Private { get; init; }
    public required bool Broadcast { get; init; }
    public required int Mtu { get; init; }
    public required bool AutoAssignIpv4 { get; init; }
    public required Ipv6Modes Ipv6 { get; init; }
    public required IReadOnlyList<NetworkRoute> Routes { get; init; }
    public required IReadOnlyList<Pool> Pools { get; init; }
    public required DnsSettings Dns { get; init; }

    /// <summary>Null when the rules could not be written as text; importing then leaves the rules as they are.</summary>
    public string? Rules { get; init; }

    public sealed record Pool(string Start, string End);

    public static NetworkFile From(NetworkDetail n, string? rules) => new()
    {
        Format = FormatName,
        Version = 1,
        Name = n.Name,
        Private = n.IsPrivate,
        Broadcast = n.EnableBroadcast,
        Mtu = n.Mtu,
        AutoAssignIpv4 = n.AutoAssignIpv4,
        Ipv6 = n.Ipv6,
        Routes = n.Routes,
        Pools = [.. n.Pools.Select(p => new Pool(p.Start.ToString(), p.End.ToString()))],
        Dns = n.Dns,
        Rules = rules
    };

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    /// <summary>Null unless everything in the file can be applied, so that nothing is applied by halves.</summary>
    public static NetworkFile? Parse(ReadOnlySpan<byte> content)
    {
        try
        {
            if (content.StartsWith("\uFEFF"u8)) content = content[3..];
            var file = JsonSerializer.Deserialize<NetworkFile>(content, Json);
            if (file is not { Format: FormatName, Version: 1, Mtu: >= NetworkDetail.MinMtu and <= NetworkDetail.MaxMtu }
                || !file.Routes.All(r => r is { Target: not null } && NetworkRoute.TryParse(r.Target, r.Via, out _))
                || !file.Pools.All(p => p is not null && IpRange.TryParse(p.Start, p.End, out _))
                || file.Dns.Servers.Any(s => s is null)
                || !DnsSettings.TryParse(file.Dns.Domain, string.Join(' ', file.Dns.Servers), out _)) return null;
            if (file.Rules is not null) RuleCompiler.Compile(file.Rules);
            return file;
        }
        catch (Exception ex) when (ex is JsonException or RuleException) { return null; }
    }

    /// <summary>Everything except the name and the rules.</summary>
    public NetworkChanges ToChanges() => new()
    {
        IsPrivate = Private,
        EnableBroadcast = Broadcast,
        Mtu = Mtu,
        AutoAssignIpv4 = AutoAssignIpv4,
        Ipv6 = Ipv6,
        Routes = Routes,
        Pools = [.. Pools.Select(p => IpRange.TryParse(p.Start, p.End, out var range) ? range : throw new InvalidDataException(p.Start))],
        Dns = Dns
    };
}
