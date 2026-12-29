using SMG.BlazorComponents.Grid;
using ZeroSrv.Web.Components;

namespace ZeroSrv.Tests;

public class ListSortTests
{
    [Theory]
    [InlineData(SmgSortDirection.Ascending, new[] { "10.0.0.9", "10.0.0.10", "192.168.1.0/24", "fd00::1", "" })]
    [InlineData(SmgSortDirection.Descending, new[] { "fd00::1", "192.168.1.0/24", "10.0.0.10", "10.0.0.9", "" })]
    public void Addresses_sort_as_numbers_and_empty_ones_come_last(SmgSortDirection direction, string[] expected) =>
        Assert.Equal(expected, new[] { "", "10.0.0.10", "fd00::1", "10.0.0.9", "192.168.1.0/24" }.SortBy(ListSort.Address, direction));
}
