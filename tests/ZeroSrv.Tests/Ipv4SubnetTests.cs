using ZeroSrv.Controller;

namespace ZeroSrv.Tests;

public class Ipv4SubnetTests
{
    [Theory]
    [InlineData("10.147.20.0/24", "10.147.20.1", "10.147.20.254")]
    [InlineData("172.27.0.0/16", "172.27.0.1", "172.27.255.254")]
    [InlineData("192.168.1.4/30", "192.168.1.5", "192.168.1.6")]
    [InlineData(" 10.0.0.0/8 ", "10.0.0.1", "10.255.255.254")]
    public void Computes_assignable_range(string text, string first, string last)
    {
        Assert.True(Ipv4Subnet.TryParse(text, out var subnet));
        Assert.Equal(text.Trim(), subnet.ToString());
        Assert.Equal(first, subnet.FirstHost.ToString());
        Assert.Equal(last, subnet.LastHost.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("10.0.0.0")]
    [InlineData("10.0.0.5/24")]
    [InlineData("10.0.0.0/7")]
    [InlineData("10.0.0.0/31")]
    [InlineData("999.0.0.0/24")]
    [InlineData("fd00::/64")]
    public void Rejects_unusable_input(string? text) => Assert.False(Ipv4Subnet.TryParse(text, out _));

    [Fact]
    public void Random_range_is_aligned_and_avoids_taken_ranges()
    {
        // Everything in 10.0.0.0/8 except its last quarter is taken.
        Ipv4Subnet[] taken = [Parse("10.0.0.0/9"), Parse("10.128.0.0/10")];
        for (var i = 0; i < 200; i++)
        {
            var subnet = Ipv4Subnet.Random(22, taken);
            Assert.True(Ipv4Subnet.TryParse(subnet.ToString(), out _));
            Assert.StartsWith("10.", subnet.ToString());
            Assert.DoesNotContain(taken, subnet.Overlaps);
            Assert.Equal(1022, subnet.HostCount);
        }
    }

    [Theory]
    [InlineData("10.1.0.0/16", "10.1.5.0/24", true)]
    [InlineData("10.1.0.0/24", "10.1.1.0/24", false)]
    public void Detects_overlap(string a, string b, bool expected)
    {
        Assert.Equal(expected, Parse(a).Overlaps(Parse(b)));
        Assert.Equal(expected, Parse(b).Overlaps(Parse(a)));
    }

    private static Ipv4Subnet Parse(string text) =>
        Ipv4Subnet.TryParse(text, out var subnet) ? subnet : throw new ArgumentException(text);
}
