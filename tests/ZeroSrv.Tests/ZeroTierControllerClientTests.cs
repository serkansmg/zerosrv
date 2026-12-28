using System.Net;
using System.Text.Json;
using ZeroSrv.Controller;

namespace ZeroSrv.Tests;

public class ZeroTierControllerClientTests
{
    // Shapes recorded from a zerotier-one 1.16.2 controller.
    private const string Status = """{"address":"ba82423eaf","online":true,"version":"1.16.2"}""";
    private const string Networks = """
        {"data":[{"id":"ba82423eafabcdef","name":"probe","private":true,"dns":[],
        "routes":[{"target":"10.1.0.0/16","via":"10.9.0.1"},{"target":"10.9.0.0/24","via":null}],
        "meta":{"authorizedMemberCount":2,"totalMemberCount":5}}],"meta":{"networkCount":1}}
        """;

    [Fact]
    public async Task Reads_all_networks_with_a_single_request()
    {
        var handler = new StubHandler(_ => (HttpStatusCode.OK, Networks));

        var network = Assert.Single(await Client(handler).GetNetworksAsync());

        Assert.Equal(new NetworkSummary("ba82423eafabcdef", "probe", true, "10.9.0.0/24", 2, 5), network);
        Assert.Equal(3, network.PendingCount);
        Assert.Equal("/unstable/controller/network", Assert.Single(handler.Requests).Path);
    }

    [Fact]
    public async Task Creates_a_private_network_with_route_and_pool()
    {
        var handler = new StubHandler(path => (HttpStatusCode.OK, path == "/status"
            ? Status
            : """{"id":"ba82423eaf000001","name":"Ofis","private":true,"routes":[{"target":"10.5.0.0/24","via":null}]}"""));
        Assert.True(Ipv4Subnet.TryParse("10.5.0.0/24", out var subnet));

        var created = await Client(handler).CreateNetworkAsync("Ofis", subnet);

        Assert.Equal("ba82423eaf000001", created.Id);
        var (path, body) = handler.Requests[1];
        Assert.Equal("/controller/network/ba82423eaf______", path);
        var json = JsonDocument.Parse(body!).RootElement;
        Assert.True(json.GetProperty("private").GetBoolean());
        Assert.True(json.GetProperty("v4AssignMode").GetProperty("zt").GetBoolean());
        Assert.Equal("10.5.0.0/24", json.GetProperty("routes")[0].GetProperty("target").GetString());
        Assert.Equal("10.5.0.254", json.GetProperty("ipAssignmentPools")[0].GetProperty("ipRangeEnd").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ControllerError.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound, ControllerError.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, ControllerError.Failed)]
    public async Task Maps_error_responses(HttpStatusCode code, ControllerError expected)
    {
        var client = Client(new StubHandler(_ => (code, "")));
        var ex = await Assert.ThrowsAsync<ControllerException>(() => client.GetNetworksAsync());
        Assert.Equal(expected, ex.Error);
    }

    [Fact]
    public async Task Maps_connection_failure_and_bad_json()
    {
        var down = Client(new StubHandler(_ => throw new HttpRequestException("refused")));
        Assert.Equal(ControllerError.Unreachable,
            (await Assert.ThrowsAsync<ControllerException>(() => down.GetStatusAsync())).Error);

        var broken = Client(new StubHandler(_ => (HttpStatusCode.OK, "<html>")));
        Assert.Equal(ControllerError.Failed,
            (await Assert.ThrowsAsync<ControllerException>(() => broken.GetStatusAsync())).Error);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"domain":null}""")]
    public async Task Reads_network_with_empty_dns(string dns)
    {
        var handler = new StubHandler(_ => (HttpStatusCode.OK, """
            {"id":"ba82423eafabcdef","name":"t","private":true,"enableBroadcast":true,"mtu":2800,"dns":@dns,
            "routes":[{"target":"10.9.0.0/24","via":null}],"ipAssignmentPools":[{"ipRangeStart":"10.9.0.1","ipRangeEnd":"10.9.0.254"}],
            "v4AssignMode":{"zt":true},"v6AssignMode":{"6plane":true,"rfc4193":false,"zt":false}}
            """.Replace("@dns", dns)));

        var network = await Client(handler).GetNetworkAsync("ba82423eafabcdef");

        Assert.Equal("10.9.0.0/24", network.Subnet?.Target);
        Assert.Equal(254, network.Pools.Single().Count);
        Assert.True(network.Ipv6.SixPlane);
        Assert.Empty(network.Dns.Servers);
    }

    [Fact]
    public async Task Update_sends_only_changed_fields_and_never_recreates_a_deleted_network()
    {
        var handler = new StubHandler(_ => (HttpStatusCode.OK, "{}"));
        await Client(handler).UpdateNetworkAsync("ba82423eafabcdef", new NetworkChanges { Name = "Yeni", Dns = DnsSettings.None });
        Assert.Equal("""{"name":"Yeni","dns":{}}""", handler.Requests[^1].Body);

        var gone = new StubHandler(_ => (HttpStatusCode.NotFound, ""));
        await Assert.ThrowsAsync<ControllerException>(() =>
            Client(gone).UpdateNetworkAsync("ba82423eafabcdef", new NetworkChanges { Name = "x" }));
        Assert.Null(Assert.Single(gone.Requests).Body);
    }

    [Fact]
    public async Task Joins_members_with_their_connection()
    {
        var handler = new StubHandler(path => (HttpStatusCode.OK, path == "/peer"
            ? """
              [{"address":"1111111111","tunneled":true,"version":"1.16.2","versionMajor":1,"paths":[{"active":true,"expired":false,"preferred":true,"address":"203.0.113.7/9993"}]},
               {"address":"2222222222","tunneled":true,"version":"-1.-1.-1","versionMajor":-1,"paths":[]}]
              """
            : """
              {"data":[{"id":"1111111111","name":"a","authorized":true,"ipAssignments":["10.9.0.2"],"vMajor":-1},
              {"id":"2222222222","authorized":true,"vMajor":1,"vMinor":14,"vRev":2},{"id":"3333333333","vMajor":-1}],"meta":{}}
              """));

        var members = await Client(handler).GetMembersAsync("ba82423eafabcdef");

        Assert.Equal([MemberConnection.Direct, MemberConnection.Relayed, MemberConnection.Offline], members.Select(m => m.Connection));
        Assert.Equal(["1.16.2", "1.14.2", null], members.Select(m => m.Version));
        Assert.Equal("203.0.113.7", members[0].PhysicalAddress);
    }

    [Theory]
    [InlineData("../../status")]
    [InlineData("ba82423eafabcde")]
    [InlineData("ba82423eafabcdeg")]
    public async Task Rejects_malformed_ids_without_a_request(string id)
    {
        var handler = new StubHandler(_ => (HttpStatusCode.OK, "{}"));
        var ex = await Assert.ThrowsAsync<ControllerException>(() => Client(handler).DeleteNetworkAsync(id));
        Assert.Equal(ControllerError.NotFound, ex.Error);
        Assert.Empty(handler.Requests);
    }

    private static ZeroTierControllerClient Client(HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://controller:9993/") });

    private sealed class StubHandler(Func<string, (HttpStatusCode Code, string Body)> respond) : HttpMessageHandler
    {
        public List<(string Path, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var sent = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            lock (Requests) Requests.Add((path, sent));
            var (code, body) = respond(path);
            return new HttpResponseMessage(code) { Content = new StringContent(body) };
        }
    }
}
