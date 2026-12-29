using ZeroSrv.Web.Security;
using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SMG.BlazorComponents;
using ZeroSrv.Controller;
using ZeroSrv.Web.Components.Pages;
using ZeroSrv.Controller.Rules;

namespace ZeroSrv.Tests;

public class NetworksPageTests : BunitContext
{
    private readonly FakeController _controller = new();

    public NetworksPageTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("tr");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization();
        Services.AddSmgFoundation();
        Services.AddSingleton<IZeroTierController>(_controller);
        AddAuthorization().SetAuthorized("serkan").SetRoles("Admin").SetPolicies(Policies.Admin, Policies.CreateNetworks);
    }

    [Fact]
    public void Lists_networks_sorted_with_pending_members_highlighted()
    {
        var page = Render<Networks>();

        Assert.Equal(["Ev", "Ofis"], page.FindAll("tbody .zs-name").Select(e => e.TextContent));
        Assert.Contains("2 bekliyor", page.Find("tbody").TextContent);
        Assert.Equal(["2", "14", "2"], page.FindAll(".smg-metric__value").Select(e => e.TextContent));
        Assert.Equal("ascending", page.Find("th").GetAttribute("aria-sort"));
    }

    [Fact]
    public void Sort_button_reverses_the_order()
    {
        var page = Render<Networks>();
        page.Find(".smg-sort-btn").Click();
        Assert.Equal(["Ofis", "Ev"], page.FindAll("tbody .zs-name").Select(e => e.TextContent));
    }

    [Fact]
    public void Shows_a_readable_error_and_recovers_on_retry()
    {
        _controller.Error = ControllerError.Unreachable;
        var page = Render<Networks>();
        Assert.Contains("Controller yanıt vermedi.", page.Find(".smg-alert").TextContent);

        _controller.Error = null;
        page.Find(".zs-retry").Click();
        Assert.Equal(2, page.FindAll("tbody tr").Count);
    }

    [Fact]
    public void Create_validates_before_calling_the_controller()
    {
        var page = Render<Networks>();
        page.Find(".zs-head .smg-btn").Click();
        page.WaitForElements(".smg-modal input")[1].Change("10.0.0.5/24");
        page.WaitForElement(".smg-modal__foot .smg-btn--primary").Click();

        Assert.Equal(2, page.FindAll(".smg-modal .smg-field--error").Count);
        Assert.Equal(2, _controller.Networks.Count);
    }

    [Fact]
    public void Create_adds_the_network_and_opens_it()
    {
        var page = Render<Networks>();
        page.Find(".zs-head .smg-btn").Click();
        page.WaitForElements(".smg-modal input")[0].Change(" Depo ");
        page.FindAll(".zs-presets button")[3].Click();
        page.WaitForElement(".smg-modal__foot .smg-btn--primary").Click();

        var created = _controller.Networks[^1];
        Assert.Equal(("Depo", "10.147.20.0/24"), (created.Name, created.Subnet));
        Assert.EndsWith($"/networks/{created.Id}", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task Create_asks_before_using_a_range_that_is_not_private()
    {
        var page = Render<Networks>();
        page.Find(".zs-head .smg-btn").Click();
        page.WaitForElements(".smg-modal input")[0].Change("Depo");
        page.FindAll(".smg-modal input")[1].Change("110.1.0.0/24");
        page.Find(".smg-modal__foot .smg-btn--primary").Click();
        Assert.Equal(2, _controller.Networks.Count);

        await page.InvokeAsync(() => Services.GetRequiredService<SmgMsgService>().Resolve(true));
        page.WaitForAssertion(() => Assert.Equal("110.1.0.0/24", _controller.Networks[^1].Subnet));
    }

    [Fact]
    public void Escape_closes_the_dialog()
    {
        var page = Render<Networks>();
        page.Find(".zs-head .smg-btn").Click();
        page.Find(".smg-msg-backdrop").KeyDown("Escape");
        Assert.Empty(page.FindAll(".smg-modal"));
    }

    [Fact]
    public void Row_and_name_lead_to_the_network()
    {
        var page = Render<Networks>();
        Assert.Equal("/networks/a1b2c3d4e5000002", page.Find("tbody a.zs-name").GetAttribute("href"));
        page.Find("tbody tr").Click();
        Assert.EndsWith("/networks/a1b2c3d4e5000002", Services.GetRequiredService<NavigationManager>().Uri);
    }

    private sealed class FakeController : IZeroTierController
    {
        public ControllerError? Error { get; set; }
        public List<NetworkSummary> Networks { get; } =
        [
            new("a1b2c3d4e5000001", "Ofis", true, "10.1.0.0/24", 10, 12),
            new("a1b2c3d4e5000002", "Ev", false, null, 4, 4),
        ];

        public Task<ControllerStatus> GetStatusAsync(CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<NetworkSummary>> GetNetworksAsync(CancellationToken ct = default) =>
            Error is { } error
                ? throw new ControllerException(error)
                : Task.FromResult<IReadOnlyList<NetworkSummary>>([.. Networks]);

        public Task<NetworkSummary> CreateNetworkAsync(string name, Ipv4Subnet subnet, CancellationToken ct = default)
        {
            var network = new NetworkSummary("a1b2c3d4e5000003", name, true, subnet.ToString(), 0, 0);
            Networks.Add(network);
            return Task.FromResult(network);
        }

        public Task<NetworkDetail> GetNetworkAsync(string networkId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UpdateNetworkAsync(string networkId, NetworkChanges changes, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DeleteNetworkAsync(string networkId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Member>> GetMembersAsync(string networkId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddMemberAsync(string networkId, string memberId, MemberChanges content, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UpdateMemberAsync(string networkId, string memberId, MemberChanges changes, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveMemberAsync(string networkId, string memberId, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<NetworkRules> GetRulesAsync(string networkId, CancellationToken ct = default)
        {
            throw new NotImplementedException();
        }

        public Task UpdateRulesAsync(string networkId, NetworkRules content, CancellationToken ct = default)
        {
            throw new NotImplementedException();
        }
    }
}
