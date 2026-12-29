using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace ZeroSrv.Controller;

/// <summary>An IPv4 subnet usable for a ZeroTier network (/8 to /30), with its assignable range.</summary>
public sealed record Ipv4Subnet
{
    private readonly uint _network;

    private Ipv4Subnet(uint network, int prefix) => (_network, Prefix) = (network, prefix);

    public int Prefix { get; }
    public IPAddress FirstHost => ToAddress(_network + 1);
    public IPAddress LastHost => ToAddress((_network | (uint.MaxValue >> Prefix)) - 1);

    public int HostCount => (int)((uint.MaxValue >> Prefix) - 1);

    public bool Overlaps(Ipv4Subnet other)
    {
        var mask = uint.MaxValue << (32 - Math.Min(Prefix, other.Prefix));
        return (_network & mask) == (other._network & mask);
    }

    /// <summary>False when the range reaches addresses that belong to others on the internet, such as 110.0.0.0/8.</summary>
    public bool IsPrivate => PrivateRanges.Any(p =>
        Prefix >= p.Prefix && (_network & (uint.MaxValue << (32 - p.Prefix))) == p.Network);

    // RFC 1918, and the shared range of RFC 6598 (100.64.0.0/10).
    private static readonly (uint Network, int Prefix)[] PrivateRanges =
        [(0x0A000000, 8), (0xAC100000, 12), (0xC0A80000, 16), (0x64400000, 10)];

    /// <summary>The range of the given size that contains this one's first address.</summary>
    public Ipv4Subnet Resize(int prefix)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prefix, 8);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefix, 30);
        return new Ipv4Subnet(_network & (uint.MaxValue << (32 - prefix)), prefix);
    }

    /// <summary>
    /// The range that was probably meant when the address is not where a range of that size starts:
    /// 10.233.225.0/21 gives 10.233.224.0/21. Null when the text is already right or cannot be read.
    /// </summary>
    public static Ipv4Subnet? Suggest(string? text)
    {
        var parts = text?.Trim().Split('/') ?? [];
        return parts.Length == 2
            && IPAddress.TryParse(parts[0], out var address)
            && address.AddressFamily == AddressFamily.InterNetwork
            && address.ToString() == parts[0]
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefix)
            && prefix is >= 8 and <= 30
            && !TryParse(text, out _)
                ? new Ipv4Subnet(BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()), 30).Resize(prefix)
                : null;
    }

    /// <summary>Picks a random range inside 10.0.0.0/8 that avoids the given ones when possible.</summary>
    public static Ipv4Subnet Random(int prefix, IReadOnlyCollection<Ipv4Subnet> avoid)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prefix, 9);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefix, 30);

        Ipv4Subnet candidate;
        var attempts = 0;
        do
        {
            var index = (uint)RandomNumberGenerator.GetInt32(1 << (prefix - 8));
            candidate = new Ipv4Subnet((10u << 24) | (index << (32 - prefix)), prefix);
        }
        while (++attempts < 100 && avoid.Any(candidate.Overlaps));
        return candidate;
    }

    public static bool TryParse(string? text, [NotNullWhen(true)] out Ipv4Subnet? subnet)
    {
        subnet = null;
        text = text?.Trim();
        // IPNetwork silently clears host bits; 10.0.0.5/24 must be an error, not become 10.0.0.0/24.
        if (!IPNetwork.TryParse(text, out var parsed)
            || parsed.ToString() != text
            || parsed.BaseAddress.AddressFamily != AddressFamily.InterNetwork
            || parsed.PrefixLength is < 8 or > 30)
        {
            return false;
        }

        subnet = new Ipv4Subnet(
            BinaryPrimitives.ReadUInt32BigEndian(parsed.BaseAddress.GetAddressBytes()), parsed.PrefixLength);
        return true;
    }

    public override string ToString() => $"{ToAddress(_network)}/{Prefix}";

    private static IPAddress ToAddress(uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return new IPAddress(bytes);
    }
}
