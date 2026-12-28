using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Numerics;

namespace ZeroSrv.Controller;

/// <summary>An inclusive range of addresses the controller may hand out.</summary>
public sealed record IpRange(IPAddress Start, IPAddress End)
{
    public BigInteger Count => ToNumber(End) - ToNumber(Start) + 1;

    public static bool TryParse(string? start, string? end, [NotNullWhen(true)] out IpRange? range)
    {
        range = TryParseAddress(start, out var first) && TryParseAddress(end, out var last)
            && first.AddressFamily == last.AddressFamily && ToNumber(first) <= ToNumber(last)
            ? new IpRange(first, last)
            : null;
        return range is not null;
    }

    /// <summary>Unlike IPAddress.TryParse, rejects shorthand such as "10.1", which means 10.0.0.1.</summary>
    public static bool TryParseAddress(string? text, [NotNullWhen(true)] out IPAddress? address) =>
        IPAddress.TryParse(text?.Trim(), out address)
        && (address.AddressFamily == AddressFamily.InterNetworkV6 || address.ToString() == text!.Trim());

    private static BigInteger ToNumber(IPAddress address) =>
        new(address.GetAddressBytes(), isUnsigned: true, isBigEndian: true);
}
