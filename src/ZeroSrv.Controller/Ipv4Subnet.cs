using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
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
