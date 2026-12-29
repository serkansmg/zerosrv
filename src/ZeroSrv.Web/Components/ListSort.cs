using System.Net;
using System.Net.Sockets;
using SMG.BlazorComponents.Grid;

namespace ZeroSrv.Web.Components;

/// <summary>Sorts lists by the value a column shows.</summary>
public static class ListSort
{
    private static readonly Comparer<IComparable?> Values = Comparer<IComparable?>.Create((a, b) => (a, b) switch
    {
        (null, _) or (_, null) => 0, // Kept apart below.
        (string x, string y) => string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase),
        _ => a.CompareTo(b)
    });

    /// <summary>Rows without a value come last in both directions; equal ones keep their order.</summary>
    public static IOrderedEnumerable<T> SortBy<T>(this IEnumerable<T> items, Func<T, IComparable?> key, SmgSortDirection direction)
    {
        var filled = items.OrderBy(i => key(i) is null);
        return direction == SmgSortDirection.Descending ? filled.ThenByDescending(key, Values) : filled.ThenBy(key, Values);
    }

    /// <summary>Puts 10.0.0.9 before 10.0.0.10, and IPv4 before IPv6. Accepts a range such as 10.0.0.0/24 too.</summary>
    public static IComparable? Address(string? text) =>
        IPAddress.TryParse(text?.Split('/')[0], out var address)
            ? (address.AddressFamily == AddressFamily.InterNetwork ? "4" : "6") + Convert.ToHexString(address.GetAddressBytes())
            : null;
}
