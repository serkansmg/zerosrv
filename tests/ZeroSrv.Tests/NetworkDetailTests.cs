using System.Net;
using ZeroSrv.Controller;

namespace ZeroSrv.Tests;

public class NetworkDetailTests
{
    [Fact]
    public void Moving_replaces_only_the_networks_own_range()
    {
        var network = new NetworkDetail
        {
            Id = "ba82423eafabcdef",
            Routes = [new("10.1.0.0/24"), new("192.168.5.0/24", "10.1.0.9"), new("fd00::/64")],
            Pools = [Range("10.1.0.1", "10.1.0.100"), Range("10.1.0.150", "10.1.0.200"), Range("fd00::1", "fd00::ff")]
        };
        Assert.True(Ipv4Subnet.TryParse("10.2.0.0/23", out var subnet));

        var changes = network.MoveTo(subnet);

        Assert.True(changes.AutoAssignIpv4);
        Assert.Equal(["10.2.0.0/23", "192.168.5.0/24", "fd00::/64"], changes.Routes!.Select(r => r.Target));
        Assert.Equal([Range("10.2.0.1", "10.2.1.254"), Range("fd00::1", "fd00::ff")], changes.Pools!);
    }

    [Theory]
    [InlineData("192.168.1.0/24", "10.1.0.9", true)]
    [InlineData("192.168.1.0/24", "", true)]
    [InlineData("0.0.0.0/0", "10.1.0.9", true)]
    [InlineData("192.168.1.5/24", "", false)]
    [InlineData("192.168.1.0/24", "10.1", false)]
    [InlineData("192.168.1.0/24", "fd00::1", false)]
    public void Validates_routes(string target, string via, bool valid) =>
        Assert.Equal(valid, NetworkRoute.TryParse(target, via, out _));

    [Theory]
    [InlineData("10.1.0.1", "10.1.0.1", true)]
    [InlineData("10.1.0.9", "10.1.0.1", false)]
    [InlineData("10.1.0.1", "fd00::1", false)]
    [InlineData("10.1", "10.1.0.5", false)]
    public void Validates_pools(string start, string end, bool valid) =>
        Assert.Equal(valid, IpRange.TryParse(start, end, out _));

    [Theory]
    [InlineData("ofis.lan", "10.1.0.1, 10.1.0.2", true)]
    [InlineData("", "", true)]
    [InlineData("ofis.lan", "", false)]
    [InlineData("", "10.1.0.1", false)]
    [InlineData("ofis.lan", "1.1.1.1,2.2.2.2,3.3.3.3,4.4.4.4,5.5.5.5", false)]
    [InlineData("of is", "10.1.0.1", false)]
    public void Validates_dns(string domain, string servers, bool valid) =>
        Assert.Equal(valid, DnsSettings.TryParse(domain, servers, out _));

    private static IpRange Range(string start, string end) => new(IPAddress.Parse(start), IPAddress.Parse(end));
}
