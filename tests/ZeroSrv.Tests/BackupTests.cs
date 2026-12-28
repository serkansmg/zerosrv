using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ZeroSrv.Controller;
using ZeroSrv.Web.Backup;
using ZeroSrv.Web.Data;

namespace ZeroSrv.Tests;

public sealed class BackupTests : IAsyncLifetime
{
    private const string Password = "yedek icin uzun sifre", Network = "a1b2c3d4e50a1b2c";
    private static readonly string Public = "a1b2c3d4e5:0:" + new string('1', 128);
    private readonly PanelFactory _panel = new();
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("zerosrv-backup-");
    private BackupService _backup = null!;

    private string Data => Path.Combine(_root.FullName, "controller");
    private string Ready => Path.Combine(_root.FullName, "restore", "ready");

    public async Task InitializeAsync()
    {
        Write("identity.secret", Public + ":" + new string('2', 128));
        Write("identity.public", Public);
        Write("authtoken.secret", "not for the backup");
        Write($"controller.d/network/{Network}.json", $$"""{"id":"{{Network}}","name":"Ofis"}""");
        Write($"controller.d/network/{Network}/member/1122334455.json", """{"id":"1122334455","name":"Kasa","noAutoAssignIps":true}""");
        Directory.CreateDirectory(Path.Combine(_root.FullName, "restore"));
        _backup = Service(await _panel.AddUserAsync("admin", UserRole.Admin));
    }

    public Task DisposeAsync()
    {
        _panel.Dispose();
        _root.Delete(recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Brings_back_exactly_the_same_files_and_rule_texts()
    {
        await using var db = await Databases.CreateDbContextAsync();
        db.RuleTexts.Add(new NetworkRuleText { NetworkId = Network, Text = "# not\naccept;" });
        db.Bans.AddRange(new BannedMember { NetworkId = Network, MemberId = "1122334455" }, new BannedMember { NetworkId = Network, MemberId = "66778899aa" });
        await db.SaveChangesAsync();
        var file = await _backup.CreateAsync(Password);
        await db.RuleTexts.ExecuteDeleteAsync();
        await db.Bans.ExecuteDeleteAsync();

        Assert.Equal(RestoreResult.Ok, await _backup.RestoreAsync(file, Password));

        foreach (var name in new[] { "identity.secret", "identity.public", $"controller.d/network/{Network}.json", $"controller.d/network/{Network}/member/1122334455.json" })
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Data, name)), await File.ReadAllBytesAsync(Path.Combine(Ready, name)));
        Assert.False(File.Exists(Path.Combine(Ready, "authtoken.secret")));
        Assert.False(Directory.Exists(Path.Combine(Ready, "bans")));
        Assert.Equal(["1122334455", "66778899aa"], await db.Bans.AsNoTracking().Select(b => b.MemberId).Order().ToListAsync());
        Assert.Equal("# not\naccept;", (await db.RuleTexts.AsNoTracking().SingleAsync()).Text);
        Assert.Equal(RestoreResult.Busy, await _backup.RestoreAsync(file, Password));
    }

    [Fact]
    public async Task A_failed_restore_is_shown_until_the_next_try()
    {
        Assert.False(_backup.LastRestoreFailed);
        Directory.CreateDirectory(Path.Combine(_root.FullName, "restore", "failed"));
        Assert.True(_backup.LastRestoreFailed);

        Assert.Equal(RestoreResult.Ok, await _backup.RestoreAsync(await _backup.CreateAsync(Password), Password));

        Assert.False(_backup.LastRestoreFailed);
    }

    [Fact]
    public async Task Is_unreadable_without_the_password_and_notices_changes()
    {
        var file = await _backup.CreateAsync(Password);
        Assert.DoesNotContain("Ofis", Encoding.Latin1.GetString(file));

        Assert.Equal(RestoreResult.WrongPassword, await _backup.RestoreAsync(file, "baska bir uzun sifre"));
        file[^1] ^= 1;
        Assert.Equal(RestoreResult.WrongPassword, await _backup.RestoreAsync(file, Password));
        Assert.Equal(RestoreResult.NotABackup, await _backup.RestoreAsync(RandomNumberGenerator.GetBytes(500), Password));
        Assert.False(Directory.Exists(Ready));
    }

    [Theory]
    [InlineData("../outside.json", "{}")]
    [InlineData("controller.d/network/../../../x.json", "{}")]
    [InlineData("local.conf", "{}")]
    [InlineData("bans/a1b2c3d4e5000001.txt", "1122334455\n../x")]
    [InlineData("controller.d/network/ffffffffff000001.json", "{}")]
    [InlineData("controller.d/network/a1b2c3d4e5000001.json", "broken")]
    public async Task Refuses_unexpected_content_and_changes_nothing(string name, string content)
    {
        using var buffer = new MemoryStream();
        await using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (entry, text) in new[] { ("identity.secret", Public + ":" + new string('2', 128)), ("identity.public", Public), (name, content) })
            {
                await using var stream = await zip.CreateEntry(entry).OpenAsync();
                await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
            }
        }

        Assert.Equal(RestoreResult.Invalid, await _backup.RestoreAsync(BackupFile.Encrypt(buffer.ToArray(), Password), Password));
        Assert.False(Directory.Exists(Ready));
    }

    [Fact]
    public async Task Fails_instead_of_leaving_out_a_broken_network()
    {
        Write("controller.d/network/a1b2c3d4e5000002.json", "{\"id\":");
        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => _backup.CreateAsync(Password));
    }

    [Fact]
    public async Task Only_administrators_can_use_it()
    {
        var service = Service(await _panel.AddUserAsync("op", UserRole.Operator));
        await Assert.ThrowsAsync<ControllerException>(() => service.CreateAsync(Password));
        await Assert.ThrowsAsync<ControllerException>(() => service.RestoreAsync([], Password));
    }

    private IDbContextFactory<AppDbContext> Databases => _panel.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();

    private BackupService Service(AppUser user) => new(_panel.As(user), Databases,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Controller:DataDirectory"] = Data,
            ["Controller:RestoreDirectory"] = Path.Combine(_root.FullName, "restore")
        }).Build(), NullLogger<BackupService>.Instance);

    private void Write(string name, string content)
    {
        var path = Path.Combine(Data, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
