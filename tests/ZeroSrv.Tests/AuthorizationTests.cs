using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ZeroSrv.Controller;
using ZeroSrv.Web.Data;
using ZeroSrv.Web.Development;
using ZeroSrv.Web.Security;

namespace ZeroSrv.Tests;

public sealed class AuthorizationTests : IDisposable
{
    private const string Network = "a1b2c3d4e50a1b2c";
    private readonly PanelFactory _panel = new();

    public void Dispose() => _panel.Dispose();

    private static readonly Dictionary<string, (UserRole Minimum, Func<IZeroTierController, Task> Call)> Operations = new()
    {
        [nameof(IZeroTierController.GetStatusAsync)] = (UserRole.Viewer, c => c.GetStatusAsync()),
        [nameof(IZeroTierController.GetNetworksAsync)] = (UserRole.Viewer, c => c.GetNetworksAsync()),
        [nameof(IZeroTierController.GetNetworkAsync)] = (UserRole.Viewer, c => c.GetNetworkAsync(Network)),
        [nameof(IZeroTierController.GetMembersAsync)] = (UserRole.Viewer, c => c.GetMembersAsync(Network)),
        [nameof(IZeroTierController.GetRulesAsync)] = (UserRole.Viewer, c => c.GetRulesAsync(Network)),
        [nameof(IZeroTierController.UpdateRulesAsync)] = (UserRole.Operator, c => c.UpdateRulesAsync(Network, new([], [], []))),
        [nameof(IZeroTierController.CreateNetworkAsync)] = (UserRole.Operator, c => c.CreateNetworkAsync("x", Ipv4Subnet.Random(24, []))),
        [nameof(IZeroTierController.UpdateNetworkAsync)] = (UserRole.Operator, c => c.UpdateNetworkAsync(Network, new NetworkChanges { Name = "x" })),
        [nameof(IZeroTierController.AddMemberAsync)] = (UserRole.Operator, c => c.AddMemberAsync(Network, "1122334455", new MemberChanges())),
        [nameof(IZeroTierController.UpdateMemberAsync)] = (UserRole.Operator, async c =>
            await c.UpdateMemberAsync(Network, await AnyMemberAsync(), new MemberChanges { Name = "x" })),
        [nameof(IZeroTierController.RemoveMemberAsync)] = (UserRole.Operator, async c => await c.RemoveMemberAsync(Network, await AnyMemberAsync())),
        [nameof(IZeroTierController.DeleteNetworkAsync)] = (UserRole.Admin, c => c.DeleteNetworkAsync(Network))
    };

    private static async Task<string> AnyMemberAsync() => (await new SampleController().GetMembersAsync(Network))[0].Id;

    [Fact]
    public async Task Every_operation_checks_the_role()
    {
        // A new operation must be added here, with its role.
        Assert.Equal(typeof(IZeroTierController).GetMethods().Select(m => m.Name).Order(), Operations.Keys.Order());

        foreach (var role in Enum.GetValues<UserRole>())
        {
            var user = await _panel.AddUserAsync(role.ToString(), role);
            foreach (var (name, (minimum, call)) in Operations)
            {
                var controller = Controller(user);
                var error = await Record.ExceptionAsync(() => call(controller));
                Assert.True(role >= minimum ? error is null : error is ControllerException { Error: ControllerError.Forbidden },
                    $"{role} {name}: {error}");
            }
        }
    }

    [Fact]
    public async Task Nobody_without_an_account_gets_through()
    {
        var error = await Assert.ThrowsAsync<ControllerException>(() => _panel.As(null).RequireAsync(UserRole.Viewer));
        Assert.Equal(ControllerError.Forbidden, error.Error);
    }

    [Fact]
    public async Task Changes_end_open_sessions_at_once()
    {
        var admin = await _panel.AddUserAsync("admin", UserRole.Admin);
        var users = Service(admin);
        foreach (var change in new Func<string, Task>[]
                 {
                     id => users.SetRoleAsync(id, UserRole.Operator),
                     id => users.SetActiveAsync(id, false),
                     id => users.ResetPasswordAsync(id),
                     id => users.DeleteAsync(id)
                 })
        {
            var user = await _panel.AddUserAsync("u" + Guid.NewGuid().ToString("N"), UserRole.Admin);
            var session = _panel.As(user);
            await session.RequireAsync(UserRole.Viewer);

            await change(user.Id);

            await Assert.ThrowsAsync<ControllerException>(() => session.RequireAsync(UserRole.Viewer));
        }
    }

    [Fact]
    public async Task Only_administrators_manage_users_and_not_themselves()
    {
        var admin = await _panel.AddUserAsync("admin", UserRole.Admin);
        var op = await _panel.AddUserAsync("op", UserRole.Operator);

        await Assert.ThrowsAsync<ControllerException>(() => Service(op).ListAsync());
        await Assert.ThrowsAsync<ControllerException>(() => Service(op).CreateAsync("x", UserRole.Admin));
        await Assert.ThrowsAsync<ControllerException>(() => Service(op).SetRoleAsync(op.Id, UserRole.Admin));
        Assert.Equal(UserError.OwnAccount, await Service(admin).DeleteAsync(admin.Id));
        Assert.Equal(UserError.OwnAccount, await Service(admin).SetRoleAsync(admin.Id, UserRole.Viewer));
        Assert.Equal(UserError.NameTaken, (await Service(admin).CreateAsync("OP", UserRole.Viewer)).Error);
        Assert.Equal(UserError.InvalidName, (await Service(admin).CreateAsync("a b", UserRole.Viewer)).Error);
    }

    [Fact]
    public async Task Two_administrators_cannot_remove_each_other()
    {
        var a = await _panel.AddUserAsync("a", UserRole.Admin);
        var b = await _panel.AddUserAsync("b", UserRole.Admin);

        await Task.WhenAll(
            Record.ExceptionAsync(() => Service(a).DeleteAsync(b.Id)),
            Record.ExceptionAsync(() => Service(b).DeleteAsync(a.Id)));

        var left = await Task.WhenAll(new[] { a, b }.Select(async u => await Record.ExceptionAsync(() => _panel.FindAsync(u.Id)) is null));
        Assert.Single(left, exists => exists);
    }

    [Fact]
    public async Task A_limited_user_reaches_only_their_networks()
    {
        const string other = "a1b2c3d4e53d4e5f";
        var admin = await _panel.AddUserAsync("admin", UserRole.Admin);
        var (error, _) = await Service(admin).CreateAsync("op", UserRole.Operator, PanelFactory.Password, mustChange: false, networks: [Network]);
        Assert.Equal(UserError.None, error);
        var op = (await _panel.FindByNameAsync("op"))!;
        var controller = Controller(op);

        Assert.Equal([Network], (await controller.GetNetworksAsync()).Select(n => n.Id));
        await controller.UpdateNetworkAsync(Network, new NetworkChanges { Name = "x" });
        await AssertErrorAsync(ControllerError.Forbidden, () => controller.CreateNetworkAsync("x", Ipv4Subnet.Random(24, [])));
        foreach (var id in new[] { other, other.ToUpperInvariant() })
            foreach (var call in new Func<Task>[]
                     {
                         () => controller.GetNetworkAsync(id), () => controller.GetMembersAsync(id), () => controller.GetRulesAsync(id),
                         () => controller.UpdateRulesAsync(id, new([], [], [])), () => controller.UpdateNetworkAsync(id, new NetworkChanges { Name = "x" }),
                         () => controller.UpdateNetworkAsync(id, new NetworkChanges { IsPrivate = false }),
                         () => controller.AddMemberAsync(id, "1122334455", new MemberChanges()),
                         () => controller.UpdateMemberAsync(id, "1122334455", new MemberChanges { IsAuthorized = true }),
                         () => controller.UpdateMemberAsync(id, "1122334455", new MemberChanges { Name = "x" }),
                         () => controller.RemoveMemberAsync(id, "1122334455"),
                         () => Bans(controller).BanAsync(id, "1122334455"), () => Bans(controller).UnbanAsync(id, "1122334455")
                     })
                await AssertErrorAsync(ControllerError.NotFound, call);

        // Swapped, then opened up. The open session ends each time.
        Assert.Equal(UserError.None, await Service(admin).SetNetworksAsync(op.Id, [other]));
        await AssertErrorAsync(ControllerError.Forbidden, () => controller.GetNetworksAsync());
        op = await _panel.FindAsync(op.Id);
        Assert.Equal([other], (await Controller(op).GetNetworksAsync()).Select(n => n.Id));
        Assert.Equal([other], (await Service(admin).ListAsync()).Single(u => u.Name == "op").Networks!);
        Assert.Equal(UserError.None, await Service(admin).SetNetworksAsync(op.Id, [other, Network]));
        Assert.Equal(2, (await Controller(await _panel.FindAsync(op.Id)).GetNetworksAsync()).Count);
        Assert.Equal(UserError.None, await Service(admin).SetNetworksAsync(op.Id, null));
        Assert.Equal(5, (await Controller(await _panel.FindAsync(op.Id)).GetNetworksAsync()).Count);

        await AssertErrorAsync(ControllerError.Forbidden, async () => await Service(await _panel.FindAsync(op.Id)).SetNetworksAsync(admin.Id, []));
        Assert.Equal(UserError.None, await Service(admin).DeleteAsync(op.Id));
    }

    [Fact]
    public async Task Nobody_can_give_a_banned_device_access()
    {
        var sample = new SampleController();
        var controller = Controller(await _panel.AddUserAsync("admin", UserRole.Admin), sample);
        var viewer = Controller(await _panel.AddUserAsync("viewer", UserRole.Viewer), sample);
        var device = (await sample.GetMembersAsync(Network)).First(m => m.IsAuthorized).Id;
        await AssertErrorAsync(ControllerError.Forbidden, () => Bans(viewer).BanAsync(Network, device));

        await Bans(controller).BanAsync(Network, device);
        await Bans(controller).BanAsync(Network, device);

        await AssertErrorAsync(ControllerError.Forbidden, () => Bans(viewer).UnbanAsync(Network, device));
        Assert.False((await sample.GetMembersAsync(Network)).Single(m => m.Id == device).IsAuthorized);
        Assert.True((await viewer.GetMembersAsync(Network)).Single(m => m.Id == device).IsBanned);
        var summary = (await controller.GetNetworksAsync()).Single(n => n.Id == Network);
        Assert.Equal((1, 2), (summary.BannedCount, summary.PendingCount));
        foreach (var network in new[] { Network, Network.ToUpperInvariant() })
        {
            await AssertErrorAsync(ControllerError.Banned, () => controller.UpdateMemberAsync(network, device.ToUpperInvariant(), new MemberChanges { IsAuthorized = true }));
            await AssertErrorAsync(ControllerError.Banned, () => controller.AddMemberAsync(network, device, new MemberChanges { IsAuthorized = true }));
            await AssertErrorAsync(ControllerError.Banned, () => controller.RemoveMemberAsync(network, device));
            await AssertErrorAsync(ControllerError.HasBans, () => controller.UpdateNetworkAsync(network, new NetworkChanges { IsPrivate = false }));
        }

        await Bans(controller).UnbanAsync(Network, device);
        await controller.UpdateMemberAsync(Network, device, new MemberChanges { IsAuthorized = true });
        await controller.UpdateNetworkAsync(Network, new NetworkChanges { IsPrivate = false });
        await AssertErrorAsync(ControllerError.PublicNetwork, () => Bans(controller).BanAsync(Network, device));
    }

    private static async Task AssertErrorAsync(ControllerError expected, Func<Task> call) =>
        Assert.Equal(expected, (await Assert.ThrowsAsync<ControllerException>(call)).Error);

    private IDbContextFactory<AppDbContext> Databases => _panel.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();

    private AuthorizedController Controller(AppUser user, SampleController? sample = null) => new(sample ?? new SampleController(), _panel.As(user), Databases);

    private BanService Bans(IZeroTierController controller) => new(controller, Databases);

    private UserService Service(AppUser user) => _panel.UsersAs(user);
}
