using ZeroSrv.Controller;
using ZeroSrv.Controller.Rules;

namespace ZeroSrv.Tests;

/// <summary>
/// Runs against a disposable zerotier-one container, never a live controller: it creates and deletes networks.
/// Set ZEROSRV_TEST_CONTROLLER (base URL) and ZEROSRV_TEST_TOKEN to enable.
/// </summary>
public class RealControllerTests
{
    [RealControllerFact]
    public async Task Full_network_life_cycle()
    {
        using var http = new HttpClient { BaseAddress = new Uri(RealControllerFact.Url!) };
        http.DefaultRequestHeaders.Add(ZeroTierControllerClient.AuthHeader, Environment.GetEnvironmentVariable("ZEROSRV_TEST_TOKEN"));
        var client = new ZeroTierControllerClient(http);
        Assert.True(Ipv4Subnet.TryParse("10.147.20.0/24", out var first));
        Assert.True(Ipv4Subnet.TryParse("10.50.0.0/22", out var second));

        var id = (await client.CreateNetworkAsync("deneme", first)).Id;
        var network = await client.GetNetworkAsync(id);
        Assert.Equal(("deneme", "10.147.20.0/24", true, true), (network.Name, network.Subnet?.Target, network.IsPrivate, network.AutoAssignIpv4));

        await client.UpdateNetworkAsync(id, network.MoveTo(second));
        await client.UpdateNetworkAsync(id, new NetworkChanges
        {
            Name = "Yeni ad",
            Mtu = 1400,
            EnableBroadcast = false,
            Ipv6 = new Ipv6Modes(false, true, true),
            Dns = new DnsSettings("ofis.lan", ["10.50.0.1"])
        });
        network = await client.GetNetworkAsync(id);
        Assert.Equal(("Yeni ad", "10.50.0.0/22", 1400, false), (network.Name, network.Subnet?.Target, network.Mtu, network.EnableBroadcast));
        Assert.Equal("10.50.3.254", Assert.Single(network.Pools).End.ToString());
        Assert.Equal(new Ipv6Modes(false, true, true), network.Ipv6);
        Assert.Equal(["10.50.0.1"], network.Dns.Servers);

        await client.UpdateNetworkAsync(id, new NetworkChanges { Dns = DnsSettings.None });
        Assert.Empty((await client.GetNetworkAsync(id)).Dns.Servers);

        var unknown = await Assert.ThrowsAsync<ControllerException>(() => client.UpdateMemberAsync(id, "1122334455", new MemberChanges { IsAuthorized = true }));
        Assert.Equal(ControllerError.NotFound, unknown.Error);
        Assert.Empty(await client.GetMembersAsync(id));

        var kasa = new MemberChanges { Name = "Kasa", IsAuthorized = true, IpAddresses = ["10.50.0.7"] };
        await client.AddMemberAsync(id, "1122334455", kasa);
        var twice = await Assert.ThrowsAsync<ControllerException>(() => client.AddMemberAsync(id, "1122334455", new MemberChanges { Name = "x" }));
        Assert.Equal(ControllerError.AlreadyExists, twice.Error);
        var nowhere = await Assert.ThrowsAsync<ControllerException>(() => client.AddMemberAsync(id[..10] + "ffffff", "1122334455", kasa));
        Assert.Equal(ControllerError.NotFound, nowhere.Error);
        var member = Assert.Single(await client.GetMembersAsync(id));
        Assert.Equal(("Kasa", true, "10.50.0.7"), (member.Name, member.IsAuthorized, Assert.Single(member.IpAddresses)));

        // Every rule type survives the controller unchanged.
        var rules = RuleCompiler.Compile(await File.ReadAllTextAsync("Rules/every-word.rules")).Network;
        await client.UpdateRulesAsync(id, rules);
        Assert.True(RuleWriter.TryWrite(rules, out var sent));
        Assert.True(RuleWriter.TryWrite(await client.GetRulesAsync(id), out var applied));
        Assert.Equal(sent, applied);

        await client.UpdateMemberAsync(id, "1122334455", new MemberChanges { Tags = [new(1000, 200), new(1, 17)], Capabilities = [1000] });
        member = Assert.Single(await client.GetMembersAsync(id));
        Assert.Equal([new MemberTag(1, 17), new MemberTag(1000, 200)], member.Tags.OrderBy(t => t.Id));
        Assert.Equal([1000u], member.Capabilities);
        Assert.Equal("Kasa", member.Name);

        await client.RemoveMemberAsync(id, "1122334455");
        Assert.Empty(await client.GetMembersAsync(id));

        await client.DeleteNetworkAsync(id);
        var gone = await Assert.ThrowsAsync<ControllerException>(() => client.UpdateNetworkAsync(id, new NetworkChanges { Name = "x" }));
        Assert.Equal(ControllerError.NotFound, gone.Error);
        Assert.DoesNotContain(await client.GetNetworksAsync(), n => n.Id == id);
    }

    private sealed class RealControllerFact : FactAttribute
    {
        public static string? Url { get; } = Environment.GetEnvironmentVariable("ZEROSRV_TEST_CONTROLLER");

        public RealControllerFact()
        {
            if (Url is null) Skip = "ZEROSRV_TEST_CONTROLLER is not set.";
        }
    }
}
