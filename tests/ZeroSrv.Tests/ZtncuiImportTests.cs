using System.Text.Json;
using Microsoft.Extensions.Configuration;
using ZeroSrv.Web.Backup;

namespace ZeroSrv.Tests;

public sealed class ZtncuiImportTests : IDisposable
{
    private const string Address = "a1b2c3d4e5", Network = Address + "1560db", Public = Address + ":0:";
    private readonly string _root = Directory.CreateTempSubdirectory("zerosrv-import").FullName;

    private string Old => Path.Combine(_root, "zt");
    private string Ready => Path.Combine(_root, "restore", "ready");

    public ZtncuiImportTests()
    {
        var key = new string('a', 128);
        Write("zt/identity.public", Public + key);
        Write("zt/identity.secret", Public + key + ":" + new string('b', 128));
        Write($"zt/controller.d/network/{Network}.json", $$"""{"id":"{{Network}}","name":"ofis"}""");
        Write($"zt/controller.d/network/{Network}/member/1111111111.json", """{"id":"1111111111","authorized":true,"revision":7}""");
        Write($"zt/controller.d/network/{Network}/member/2222222222.json", """{"id":"2222222222","authorized":false}""");
        // What ZeroTier leaves behind when a network is deleted.
        Write($"zt/controller.d/network/{Address}ffffff/member/1111111111.json", "{}");
        Write("zt/authtoken.secret", "old token");
        Write("ztncui/storage/a", """{"key":"1111111111","value":" Ayşe &amp; Can&#x27;ın bilgisayarı "}""");
        Write("ztncui/storage/b", """{"key":"3333333333","value":"gone"}""");
        Write("ztncui/storage/c", "broken");
        Directory.CreateDirectory(Path.Combine(_root, "restore"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Copies_networks_and_members_with_their_names()
    {
        var before = Snapshot();

        var (exit, output) = await RunAsync();

        Assert.Equal(0, exit);
        Assert.Contains("1 networks, 2 members, 1 with a name", output);
        var named = Read($"controller.d/network/{Network}/member/1111111111.json");
        Assert.Equal("Ayşe & Can'ın bilgisayarı", named.GetProperty("name").GetString());
        Assert.True(named.GetProperty("authorized").GetBoolean());
        Assert.Equal(7, named.GetProperty("revision").GetInt32());
        Assert.False(Read($"controller.d/network/{Network}/member/2222222222.json").TryGetProperty("name", out _));
        Assert.Equal(File.ReadAllText(Path.Combine(Old, "identity.secret")), File.ReadAllText(Path.Combine(Ready, "identity.secret")));
        Assert.Equal(5, Directory.GetFiles(Ready, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task Refuses_while_the_old_controller_runs()
    {
        Write("zt/metrics.prom", "");

        var (exit, output) = await RunAsync();
        Assert.Equal(1, exit);
        Assert.Contains("still running", output);
        Assert.False(Directory.Exists(Ready));
    }

    [Fact]
    public async Task Imports_nothing_when_a_record_is_broken()
    {
        Write($"zt/controller.d/network/{Network}/member/2222222222.json", "{\"id\":");

        Assert.Equal(1, (await RunAsync()).Exit);
        Assert.False(Directory.Exists(Ready));
    }

    [Fact]
    public async Task Does_not_replace_an_import_that_is_waiting()
    {
        Assert.Equal(0, (await RunAsync()).Exit);
        Assert.Equal(1, (await RunAsync()).Exit);
    }

    private async Task<(int Exit, string Output)> RunAsync()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Import:ZeroTier"] = Old,
            ["Import:Ztncui"] = Path.Combine(_root, "ztncui"),
            ["Controller:RestoreDirectory"] = Path.Combine(_root, "restore")
        }).Build();
        var output = new StringWriter();
        return (await ZtncuiImport.RunAsync(configuration, output), output.ToString());
    }

    private string Snapshot() => string.Join('\n', Directory.GetFiles(Old, "*", SearchOption.AllDirectories).Order()
        .Select(f => $"{f} {File.GetLastWriteTimeUtc(f):O} {File.ReadAllText(f)}"));

    private JsonElement Read(string name) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(Ready, name)));

    private void Write(string name, string content)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
