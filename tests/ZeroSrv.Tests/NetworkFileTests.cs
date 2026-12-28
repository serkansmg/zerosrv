using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using ZeroSrv.Controller;
using ZeroSrv.Web.Data;
using ZeroSrv.Web.Transfer;

namespace ZeroSrv.Tests;

public sealed class NetworkFileTests : IDisposable
{
    private const string Network = "a1b2c3d4e50a1b2c";
    private readonly PanelFactory _panel = new();

    public void Dispose() => _panel.Dispose();

    [Fact]
    public void Everything_comes_back_except_the_id()
    {
        var network = new NetworkDetail
        {
            Id = Network,
            Name = "Ofis & Şube",
            IsPrivate = false,
            AutoAssignIpv4 = true,
            EnableBroadcast = false,
            Mtu = 1500,
            Ipv6 = new(true, false, true),
            Routes = [new("10.1.0.0/16"), new("192.168.5.0/24", "10.1.0.9")],
            Pools = [new(IPAddress.Parse("10.1.0.10"), IPAddress.Parse("10.1.0.99"))],
            Dns = new("ofis.example", ["10.1.0.2"])
        };

        var bytes = NetworkFile.From(network, "# not\naccept;").ToBytes();
        var file = NetworkFile.Parse(bytes)!;
        var changes = file.ToChanges();

        Assert.Contains("Ofis & Şube", Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain(Network, Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain("isLocal", Encoding.UTF8.GetString(bytes));
        Assert.Equal("# not\naccept;", file.Rules);
        Assert.Null(changes.Name);
        Assert.Equal((false, true, false, 1500), (changes.IsPrivate!.Value, changes.AutoAssignIpv4!.Value, changes.EnableBroadcast!.Value, changes.Mtu!.Value));
        Assert.Equal(network.Ipv6, changes.Ipv6);
        Assert.Equal(network.Routes, changes.Routes);
        Assert.Equal(network.Pools, changes.Pools);
        Assert.Equal((network.Dns.Domain, "10.1.0.2"), (changes.Dns!.Domain, Assert.Single(changes.Dns.Servers)));
        // Editors on Windows add a byte order mark.
        Assert.NotNull(NetworkFile.Parse([0xEF, 0xBB, 0xBF, .. bytes]));
    }

    [Theory]
    [InlineData("\"mtu\": 2800", "\"mtu\": 100")]
    [InlineData("\"version\": 1", "\"version\": 2")]
    [InlineData("zerosrv-network", "other")]
    [InlineData("10.1.0.0/16", "10.1.0.5/16")]
    [InlineData("\"10.1.0.99\"", "\"10.1.0.1\"")]
    [InlineData("\"target\": \"10.1.0.0/16\"", "\"target\": null")]
    [InlineData("accept;", "accpt;")]
    [InlineData("\"private\": true,", "")]
    [InlineData("\"servers\": []", "\"servers\": [null]")]
    [InlineData("\"routes\": [", "\"routes\": [null, ")]
    [InlineData("{", "")]
    public void A_file_with_a_mistake_is_refused(string valid, string broken)
    {
        var text = Encoding.UTF8.GetString(NetworkFile.From(new NetworkDetail
        {
            Id = Network,
            Routes = [new("10.1.0.0/16")],
            Pools = [new(IPAddress.Parse("10.1.0.10"), IPAddress.Parse("10.1.0.99"))]
        }, "accept;").ToBytes());
        Assert.NotNull(NetworkFile.Parse(Encoding.UTF8.GetBytes(text)));

        var changed = text.Replace(valid, broken);
        Assert.NotEqual(text, changed);
        Assert.Null(NetworkFile.Parse(Encoding.UTF8.GetBytes(changed)));
    }

    [Fact]
    public async Task Only_those_who_see_the_network_can_export_it()
    {
        var path = $"/networks/{Network}/export";
        await PanelFactory.SetUpAsync(_panel.Browser());
        var admin = (await _panel.FindByNameAsync("serkan"))!;
        var viewer = await _panel.AddUserAsync("viewer", UserRole.Viewer);
        Assert.NotEqual(HttpStatusCode.OK, (await _panel.Browser().GetAsync(path)).StatusCode);

        var browser = _panel.Browser();
        await PanelFactory.SignInAsync(browser, "viewer", PanelFactory.Password);
        var response = await browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Network, response.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.NotNull(NetworkFile.Parse(await response.Content.ReadAsByteArrayAsync()));

        Assert.Equal(Web.Security.UserError.None, await _panel.UsersAs(admin).SetNetworksAsync(viewer.Id, []));
        browser = _panel.Browser();
        await PanelFactory.SignInAsync(browser, "viewer", PanelFactory.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(path)).StatusCode);
    }
}
