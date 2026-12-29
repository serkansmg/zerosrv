using System.Globalization;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SMG.BlazorComponents;
using ZeroSrv.Controller;
using ZeroSrv.Web.Components;
using ZeroSrv.Web.Components.Pages;
using ZeroSrv.Controller.Rules;
using ZeroSrv.Web.Data;
using ZeroSrv.Web.Development;
using ZeroSrv.Web.Rules;
using ZeroSrv.Web.Security;
using ZeroSrv.Web.Transfer;

namespace ZeroSrv.Tests;

public class NetworkPageTests : BunitContext
{
    private const string Office = "a1b2c3d4e50a1b2c";
    private readonly SampleController _controller = new();
    private readonly SqliteConnection _database = new("Data Source=:memory:");

    public NetworkPageTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("tr");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization();
        Services.AddSmgFoundation();
        Services.AddScoped<ICurrentUser, Administrator>();
        Services.AddScoped<IZeroTierController>(s =>
            new AuthorizedController(_controller, s.GetRequiredService<ICurrentUser>(), s.GetRequiredService<IDbContextFactory<AppDbContext>>()));
        Services.AddScoped<BanService>();
        Services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite(_database));
        Services.AddScoped<RuleService>();
        AddAuthorization().SetAuthorized("serkan").SetRoles("Admin").SetPolicies(Policies.Admin, Policies.CreateNetworks);
        _database.Open();
        using (var db = Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext()) db.Database.Migrate();
    }

    [Fact]
    public async Task Approves_a_waiting_member()
    {
        var page = Open();
        var row = page.Find("tbody tr");
        Assert.Contains("Onay bekliyor", row.TextContent);

        row.QuerySelector("[role=switch]")!.Click();

        Assert.Equal(1, (await _controller.GetMembersAsync(Office)).Count(m => !m.IsAuthorized));
    }

    [Fact]
    public async Task Counts_devices_and_keeps_the_page_valid()
    {
        var members = await _controller.GetMembersAsync(Office);
        var online = members.Count(m => m.IsAuthorized && m.Connection != MemberConnection.Offline);
        var pending = members.Count(m => !m.IsAuthorized);
        var page = Open();
        Assert.Equal([$"{members.Count} cihaz", $"{online} çevrimiçi", $"{members.Count - online - pending} çevrimdışı", $"{pending} onay bekliyor"],
            page.FindAll(".zs-counts > span:not(.zs-updated)").Select(s => s.TextContent.Trim()));

        // 26 members: one is left on the second page, and removing it must show the first page.
        page.FindAll(".smg-pg-btn").Single(b => b.TextContent.Trim() == "2").Click();
        page.Find("tbody tr").QuerySelectorAll(".zs-actions button")[2].Click();
        await page.InvokeAsync(() => Services.GetRequiredService<SmgMsgService>().Resolve(true));

        page.WaitForAssertion(() => Assert.Equal(25, page.FindAll("tbody tr").Count));
        Assert.Equal("1", page.Find(".smg-pg-btn-active").TextContent.Trim());
    }

    [Fact]
    public async Task A_banned_device_leaves_the_list_until_the_ban_is_lifted()
    {
        var device = (await _controller.GetMembersAsync(Office)).First(m => !m.IsAuthorized).Id;
        var page = Open();
        page.Find($".zs-actions button[aria-label*='{device}'][title=Engelle]").Click();
        await page.InvokeAsync(() => Services.GetRequiredService<SmgMsgService>().Resolve(true));

        page.WaitForAssertion(() => Assert.DoesNotContain(device, page.Find("tbody").TextContent));
        Assert.Equal(["25 cihaz", "1 onay bekliyor"], new[] { 0, 3 }.Select(i => page.FindAll(".zs-counts > span:not(.zs-updated)")[i].TextContent.Trim()));

        page.FindAll(".smg-grid__toolbar button").Single(b => b.TextContent.Contains("Engelliler (1)")).Click();
        var row = Assert.Single(page.FindAll("tbody tr"));
        Assert.Contains(device, row.TextContent);
        Assert.True(row.QuerySelector("[role=switch]")!.HasAttribute("disabled"));

        row.QuerySelector(".zs-actions button")!.Click();
        page.WaitForAssertion(() => Assert.Equal(25, page.FindAll("tbody tr").Count));
        Assert.Contains(device, page.Find("tbody").TextContent);
    }

    [Fact]
    public async Task Adds_a_device_before_it_joins()
    {
        var existing = (await _controller.GetMembersAsync(Office))[5];
        var page = Open();
        page.FindAll(".smg-grid__toolbar button").Single(b => b.TextContent.Contains("Üye ekle")).Click();

        foreach (var bad in new[] { "", "12345", "zz22334455", "ff22334455", "0000000000", existing.Id })
        {
            page.WaitForElements(".smg-modal input")[0].Change(bad);
            SaveDialog(page);
            Assert.Single(page.FindAll(".smg-modal .smg-field--error"));
        }

        page.WaitForElements(".smg-modal input")[0].Change(" 11223344AA ");
        page.WaitForElements(".smg-modal input")[1].Change("Yeni kasa");
        page.WaitForElements(".smg-modal input")[2].Change(existing.IpAddresses[0]);
        SaveDialog(page);
        Assert.Single(page.FindAll(".smg-modal .smg-field--error"));

        page.WaitForElements(".smg-modal input")[2].Change("10.147.17.201");
        SaveDialog(page);

        Assert.Empty(page.FindAll(".smg-modal"));
        var added = Assert.Single(await _controller.GetMembersAsync(Office), m => m.Id == "11223344aa");
        Assert.Equal(("Yeni kasa", true, "10.147.17.201"), (added.Name, added.IsAuthorized, Assert.Single(added.IpAddresses)));
    }

    [Fact]
    public async Task Edits_member_name_and_refuses_bad_addresses()
    {
        var page = Open();
        page.FindAll("tbody tr")[^1].QuerySelector(".zs-actions button")!.Click();

        foreach (var bad in new[] { "abc", "10.99.99.1", "10.147.17.4" })
        {
            page.WaitForElements(".smg-modal input")[1].Change(bad);
            SaveDialog(page);
            Assert.Single(page.FindAll(".smg-modal .smg-field--error"));
        }

        page.WaitForElements(".smg-modal input")[0].Change("Kasa");
        page.WaitForElements(".smg-modal input")[1].Change("10.147.17.200");
        SaveDialog(page);

        Assert.Empty(page.FindAll(".smg-modal"));
        var member = Assert.Single(await _controller.GetMembersAsync(Office), m => m.Name == "Kasa");
        Assert.Equal(["10.147.17.200"], member.IpAddresses);
    }

    [Fact]
    public async Task Changes_the_ip_range_with_one_click_and_warns_first()
    {
        var page = Open(tab: 1);
        Button(page, "Değiştir").Click();
        page.WaitForElement(".smg-modal input");
        Assert.Empty(page.FindAll(".smg-modal .smg-alert"));

        page.FindAll(".zs-presets button")[3].Click();
        Assert.Contains("24 üyenin", page.WaitForElement(".smg-modal .smg-alert").TextContent);
        SaveDialog(page);

        var network = await _controller.GetNetworkAsync(Office);
        Assert.Equal("10.147.20.0/24", network.Subnet?.Target);
        Assert.Equal("10.147.20.254", Assert.Single(network.Pools).End.ToString());
    }

    [Fact]
    public async Task Growing_the_range_keeps_member_addresses()
    {
        var page = Open(tab: 1);
        Button(page, "Değiştir").Click();
        page.WaitForElement(".smg-modal input");
        string Range() => page.Find(".smg-modal input").GetAttribute("value")!;
        void Size(string prefix, string expected)
        {
            page.FindAll(".zs-sizes button").Single(b => b.TextContent.Contains(prefix)).Click();
            page.WaitForAssertion(() => Assert.Equal(expected, Range()));
        }

        Size("/16", "10.147.0.0/16");
        Size("/24", "10.147.17.0/24");
        Size("/20", "10.147.16.0/20");
        Assert.Empty(page.FindAll(".smg-modal .smg-alert"));
        SaveDialog(page);

        var network = await _controller.GetNetworkAsync(Office);
        Assert.Equal("10.147.16.0/20", network.Subnet?.Target);
        Assert.Equal("10.147.31.254", Assert.Single(network.Pools).End.ToString());
    }

    [Fact]
    public async Task A_misaligned_range_is_corrected_with_one_click()
    {
        var page = Open(tab: 1);
        Button(page, "Değiştir").Click();
        page.WaitForElement(".smg-modal input");
        page.Find(".smg-modal input").Change("10.147.17.0/21");
        Assert.Contains("Bunu mu demek istedin: 10.147.16.0/21", page.WaitForElement(".zs-suggestion").TextContent);

        page.Find(".zs-suggestion button").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".zs-suggestion")));
        SaveDialog(page);

        Assert.Equal("10.147.16.0/21", (await _controller.GetNetworkAsync(Office)).Subnet?.Target);
    }

    [Theory]
    [InlineData(false, "10.147.17.0/24")]
    [InlineData(true, "110.233.224.0/21")]
    public async Task A_range_that_is_not_private_needs_confirmation(bool confirmed, string expected)
    {
        var page = Open(tab: 1);
        Button(page, "Değiştir").Click();
        page.WaitForElement(".smg-modal input");
        page.Find(".smg-modal input").Change("110.233.224.0/21");
        page.WaitForAssertion(() => Assert.Contains("Özel ağ aralığı değil", page.Find(".smg-modal").TextContent));
        SaveDialog(page);
        Assert.Equal("10.147.17.0/24", (await _controller.GetNetworkAsync(Office)).Subnet?.Target);

        await page.InvokeAsync(() => Services.GetRequiredService<SmgMsgService>().Resolve(confirmed));
        if (confirmed) page.WaitForAssertion(() => Assert.Empty(page.FindAll(".smg-modal")));
        Assert.Equal(expected, (await _controller.GetNetworkAsync(Office)).Subnet?.Target);
    }

    [Fact]
    public async Task Adds_pools_and_routes_only_when_valid()
    {
        var page = Open(tab: 1);
        page.FindAll("button").First(b => b.TextContent.Trim() == "Ekle").Click();
        page.WaitForElements(".smg-modal input")[0].Change("10.50.0.1");
        page.WaitForElements(".smg-modal input")[1].Change("10.50.0.9");
        SaveDialog(page);
        Assert.Contains("içinde olmalı", page.WaitForElement(".smg-modal .smg-field--error").TextContent);
        Button(page, "Vazgeç").Click();

        page.FindAll("button").Last(b => b.TextContent.Trim() == "Ekle").Click();
        page.WaitForElements(".smg-modal input")[0].Change("192.168.1.0/24");
        page.WaitForElements(".smg-modal input")[1].Change("10.147.17.4");
        SaveDialog(page);

        var network = await _controller.GetNetworkAsync(Office);
        Assert.Single(network.Pools);
        Assert.Contains(new NetworkRoute("192.168.1.0/24", "10.147.17.4"), network.Routes);
    }

    [Fact]
    public async Task Making_the_network_public_needs_confirmation()
    {
        var page = Open(tab: 3);
        var dialogs = Services.GetRequiredService<SmgMsgService>();

        page.Find("[role=switch]").Click();
        await page.InvokeAsync(() => dialogs.Resolve(false));
        page.WaitForAssertion(() => Assert.Equal("true", page.Find("[role=switch]").GetAttribute("aria-checked")));
        Assert.True((await _controller.GetNetworkAsync(Office)).IsPrivate);

        page.Find("[role=switch]").Click();
        await page.InvokeAsync(() => dialogs.Resolve(true));
        page.WaitForAssertion(() => Assert.Equal("false", page.Find("[role=switch]").GetAttribute("aria-checked")));
        Assert.False((await _controller.GetNetworkAsync(Office)).IsPrivate);
    }

    [Fact]
    public async Task Imports_settings_and_rules_after_confirmation()
    {
        var before = await _controller.GetNetworkAsync(Office);
        var file = NetworkFile.From(before with { Name = "Şube", Mtu = 1400, Routes = [new("10.77.0.0/24")], Pools = [], IsPrivate = false }, "accept dport 443;").ToBytes();
        var page = Open(tab: 3);
        var dialogs = Services.GetRequiredService<SmgMsgService>();

        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("{}", "x.json"));
        page.WaitForAssertion(() => Assert.Contains(Services.GetRequiredService<SmgToastService>().Toasts, t => t.Message.Contains("ağ ayarı dosyası değil")));

        await UploadAsync(false);
        Assert.Equal(before.Mtu, (await _controller.GetNetworkAsync(Office)).Mtu);

        await UploadAsync(true);
        page.WaitForAssertion(() => Assert.Equal("1400", page.Find("input[aria-label=MTU]").GetAttribute("value")));
        var after = await _controller.GetNetworkAsync(Office);
        Assert.Equal((before.Name, 1400, false, "10.77.0.0/24"), (after.Name, after.Mtu, after.IsPrivate, Assert.Single(after.Routes).Target));
        Assert.Equal("accept dport 443;", (await Services.GetRequiredService<RuleService>().LoadAsync(Office)).Text);

        async Task UploadAsync(bool confirm)
        {
            // UploadFiles returns only when the import is over, and that waits for the dialog.
            var upload = Task.Run(() => page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(file, "ofis.json")));
            page.WaitForAssertion(() => Assert.NotNull(dialogs.Current));
            Assert.Contains("herkese açılır", dialogs.Current!.Message);
            await page.InvokeAsync(() => dialogs.Resolve(confirm));
            await upload.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task Deletes_only_after_the_name_is_typed()
    {
        var page = Open(tab: 3);
        page.Find(".zs-stack .smg-btn--danger").Click();
        page.WaitForElement(".smg-modal input").Change("ofis");
        page.WaitForElement(".smg-modal__foot .smg-btn--danger").Click();
        Assert.Equal(5, (await _controller.GetNetworksAsync()).Count);

        page.WaitForElement(".smg-modal input").Change("Ofis");
        page.WaitForElement(".smg-modal__foot .smg-btn--danger").Click();
        Assert.Equal(4, (await _controller.GetNetworksAsync()).Count);
        Assert.Equal("http://localhost/", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task Rules_show_the_line_of_a_mistake_and_apply_when_correct()
    {
        const string text = "# Ekipler\ntag team id 7 enum 3 depo default 0;\nbreak not tdiff team 0;\naccept;";
        var page = Open(tab: 2);
        page.WaitForElement("textarea").Change("accept;\naccpt;");
        page.Find(".zs-stack .smg-btn--primary").Click();
        page.WaitForAssertion(() => Assert.Contains("Satır 2", page.Find(".smg-field--error").TextContent));
        Assert.Single((await _controller.GetRulesAsync(Office)).Rules);

        page.Find("textarea").Change(text);
        page.Find(".zs-stack .smg-btn--primary").Click();
        page.WaitForAssertion(() => Assert.Contains("Etiket ve yetenekler", page.Markup));
        Assert.Equal(3, (await _controller.GetRulesAsync(Office)).Rules.Count);

        // The text comes back with its comment and names.
        var rules = Services.GetRequiredService<RuleService>();
        Assert.Equal((text, RuleOrigin.Panel), ((await rules.LoadAsync(Office)).Text, (await rules.LoadAsync(Office)).Origin));

        page.FindAll("[role=tab]")[0].Click();
        page.WaitForElements("tbody tr")[^1].QuerySelector(".zs-actions button")!.Click();
        page.WaitForElements(".smg-modal input")[2].Change("depo");
        SaveDialog(page);
        Assert.Single(await _controller.GetMembersAsync(Office), m => m.Tags.Contains(new MemberTag(7, 3)));

        // Changed by another tool: the applied rules win over the stored text.
        await _controller.UpdateRulesAsync(Office, RuleCompiler.Compile("accept dport 80;").Network);
        Assert.Equal(RuleOrigin.Outside, (await rules.LoadAsync(Office)).Origin);
        Assert.Contains("dport 80", (await rules.LoadAsync(Office)).Text);
    }

    [Fact]
    public async Task Approves_all_waiting_members_at_once()
    {
        var page = Open();
        page.Find(".zs-waiting button").Click();
        await page.InvokeAsync(() => Services.GetRequiredService<SmgMsgService>().Resolve(true));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".zs-waiting")));
        Assert.DoesNotContain(await _controller.GetMembersAsync(Office), m => !m.IsAuthorized);
    }

    [Theory]
    [InlineData("Adsız", 2)]
    [InlineData("ADSIZ", 2)]
    [InlineData("adsiz", 2)]
    [InlineData("onay bek", 2)]
    [InlineData("203.0.113.16", 1)]
    [InlineData("10.147.17.16", 1)]
    [InlineData("003F1C0000", 1)]
    [InlineData("olmayan", 0)]
    public void Search_finds_whatever_the_list_shows(string term, int expected)
    {
        var page = Open();
        page.Find(".smg-grid__search-input").Input(term);
        page.WaitForAssertion(() => Assert.Equal(expected, page.FindAll("tbody tr").Count));
    }

    [Fact]
    public async Task Every_column_sorts_in_both_directions()
    {
        var members = await _controller.GetMembersAsync(Office);
        var page = Open();
        string[] Cells(int column) => [.. page.FindAll("tbody tr").Select(r => r.Children[column].TextContent.Trim())];
        void Sort(string title) => page.FindAll(".smg-sort-btn").Single(b => b.TextContent.Trim() == title).Click();

        // All but the check boxes and the row buttons.
        Assert.Equal(6, page.FindAll(".smg-sort-btn").Count);

        Sort("IP adresleri");
        Assert.Equal(["10.147.17.3", "10.147.17.4", "10.147.17.5"], Cells(3)[..3]);
        Sort("IP adresleri");
        Assert.Equal(ListSort.Address(Cells(3)[0]), members.Select(m => ListSort.Address(m.IpAddresses.FirstOrDefault())).Max());

        Sort("Durum");
        Assert.Equal(["Onay bekliyor", "Onay bekliyor", "Çevrimiçi"], Cells(2)[..3]);
        Sort("Durum");
        Assert.Equal("Çevrimdışı", Cells(2)[0]);

        Sort("Sürüm");
        Assert.Equal("1.14.2", Cells(5)[0]);
        Sort("Sürüm");
        Assert.Equal("1.16.2", Cells(5)[0]);
    }

    [Fact]
    public async Task Refresh_shows_a_new_device_and_keeps_the_search()
    {
        var page = Open();
        page.Find(".smg-grid__search-input").Input("yeni cihaz");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("tbody tr .zs-name")));

        await _controller.AddMemberAsync(Office, "a1a1a1a1a1", new MemberChanges { Name = "Yeni cihaz", IsAuthorized = false });
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Yenile").Click();

        page.WaitForAssertion(() => Assert.Equal("Yeni cihaz", page.Find("tbody tr .zs-name").TextContent));
    }

    [Fact]
    public async Task Selected_devices_are_approved_and_removed_together()
    {
        var before = await _controller.GetMembersAsync(Office);
        var waiting = before.Where(m => !m.IsAuthorized).Select(m => m.Id).ToList();
        var page = Open();
        Assert.DoesNotContain("seçili", page.Find(".smg-grid__toolbar").TextContent);
        foreach (var i in new[] { 0, 1, 2 }) page.FindAll("tbody .smg-checkbox")[i].Change(true);
        Assert.Contains("3 seçili", page.Find(".smg-grid__toolbar").TextContent);

        // The third one already has access, so only the two that wait are approved.
        await BulkAsync(page, "Onayla");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".zs-waiting")));
        Assert.All(await _controller.GetMembersAsync(Office), m => Assert.True(m.IsAuthorized));
        Assert.Contains("1 seçili", page.Find(".smg-grid__toolbar").TextContent);

        await BulkAsync(page, "Kaldır", confirm: false);
        Assert.Equal(before.Count, (await _controller.GetMembersAsync(Office)).Count);

        await ToolbarAsync(page, $"Tümünü seç ({before.Count})");
        Assert.Contains($"{before.Count} seçili", page.Find(".smg-grid__toolbar").TextContent);
        await BulkAsync(page, "Kaldır");
        page.WaitForAssertion(() => Assert.Contains("zerotier-cli join", page.Markup));
        Assert.Empty(await _controller.GetMembersAsync(Office));
        Assert.Equal(2, waiting.Count);
    }

    [Fact]
    public async Task Selected_devices_are_banned_and_let_back_together()
    {
        var page = Open();
        page.Find("thead .smg-checkbox").Change(true);
        Assert.Contains("25 seçili", page.Find(".smg-grid__toolbar").TextContent);
        page.Find("thead .smg-checkbox").Change(false);
        foreach (var i in new[] { 0, 1 }) page.FindAll("tbody .smg-checkbox")[i].Change(true);

        await BulkAsync(page, "Engelle");
        page.WaitForAssertion(() => Assert.Equal(24, page.FindAll("tbody tr").Count));

        await ToolbarAsync(page, "Engelliler (2)");
        page.Find("thead .smg-checkbox").Change(true);
        await BulkAsync(page, "Engeli kaldır");
        page.WaitForAssertion(() => Assert.Equal(25, page.FindAll("tbody tr").Count));
        Assert.Equal(2, (await _controller.GetMembersAsync(Office)).Count(m => !m.IsAuthorized));
    }

    private async Task BulkAsync(IRenderedComponent<NetworkPage> page, string action, bool confirm = true)
    {
        await ToolbarAsync(page, action);
        await page.InvokeAsync(() => Services.GetRequiredService<SmgMsgService>().Resolve(confirm));
    }

    /// <summary>Waits for the button, as an earlier change may still be running.</summary>
    private static async Task ToolbarAsync(IRenderedComponent<NetworkPage> page, string text)
    {
        IElement? Button() => page.FindAll(".smg-grid__toolbar button").SingleOrDefault(b => b.TextContent.Trim() == text && !b.HasAttribute("disabled"));
        page.WaitForAssertion(() => Assert.NotNull(Button()));
        await page.InvokeAsync(() => Button()!.Click());
    }

    [Fact]
    public async Task Another_address_loads_another_network()
    {
        var page = Open();
        var other = (await _controller.GetNetworksAsync()).First(n => n.Name == "Ev");
        page.Render(p => p.Add(x => x.Id, other.Id));
        page.WaitForAssertion(() => Assert.Equal("Ev", page.Find("h1").TextContent));
        page.WaitForAssertion(() => Assert.Equal(10, page.FindAll("tbody tr").Count));
    }

    [Fact]
    public void Unknown_network_shows_not_found()
    {
        var page = Render<NetworkPage>(p => p.Add(x => x.Id, "ffffffffffffffff"));
        Assert.Equal("Ağ bulunamadı", page.Find("h1").TextContent);
    }

    private IRenderedComponent<NetworkPage> Open(int tab = 0)
    {
        var page = Render<NetworkPage>(p => p.Add(x => x.Id, Office));
        if (tab > 0) page.FindAll("[role=tab]")[tab].Click();
        return page;
    }

    private static IElement Button(IRenderedComponent<NetworkPage> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim() == text);

    private static void SaveDialog(IRenderedComponent<NetworkPage> page) =>
        page.WaitForElement(".smg-modal__foot .smg-btn--primary").Click();

    private sealed class Administrator : ICurrentUser
    {
        public Task<AppUser> RequireAsync(UserRole minimum, CancellationToken ct = default) =>
            Task.FromResult(new AppUser { Role = UserRole.Admin });
    }
}
