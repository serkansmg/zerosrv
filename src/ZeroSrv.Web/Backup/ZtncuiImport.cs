using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZeroSrv.Web.Backup;

/// <summary>
/// Takes over from ztncui: see the README. Reads the old ZeroTier folder and ztncui's member names,
/// both mounted read-only, and hands a copy to the controller like a restored backup. The originals never change,
/// so going back means stopping ZeroSrv and starting ztncui.
/// </summary>
public static partial class ZtncuiImport
{
    public const string Command = "import-ztncui";

    /// <summary>A running ZeroTier rewrites its metrics file every few seconds.</summary>
    private static readonly TimeSpan RunningWithin = TimeSpan.FromSeconds(60);

    public static async Task<int> RunAsync(IConfiguration configuration, TextWriter output, CancellationToken ct = default)
    {
        var source = configuration["Import:ZeroTier"] ?? "/import/zerotier";
        var ztncui = configuration["Import:Ztncui"] ?? "/import/ztncui";
        var inbox = configuration["Controller:RestoreDirectory"] ?? "/data/restore";

        if (!File.Exists(Path.Combine(source, "identity.secret")))
            return await FailAsync("No identity.secret in the ZeroTier folder. Check the path mounted at /import/zerotier.");
        if (IsRunning(source))
            return await FailAsync("The old controller is still running. Stop its container (or zerotier-one), wait a minute and try again: "
                + "the same identity must never run twice.");
        if (Directory.Exists(Path.Combine(inbox, "ready")))
            return await FailAsync("An earlier import or backup is still waiting for the controller. Start it first.");

        var names = await ReadNamesAsync(Path.Combine(ztncui, "storage"), ct);
        Dictionary<string, byte[]> files;
        int networks = 0, members = 0, named = 0;
        try
        {
            files = [];
            foreach (var name in BackupService.Identity) files[name] = await File.ReadAllBytesAsync(Path.Combine(source, name), ct);

            var folder = Path.Combine(source, "controller.d", "network");
            foreach (var path in Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories) : [])
            {
                var name = Path.GetRelativePath(source, path).Replace('\\', '/');
                if (BackupService.DataFile().Match(name) is not { Success: true } match) continue;
                // ZeroTier leaves the folder of a deleted network behind.
                if (!File.Exists(Path.Combine(folder, match.Groups["network"].Value + ".json"))) continue;

                var bytes = await File.ReadAllBytesAsync(path, ct);
                if (match.Groups["member"].Success)
                {
                    members++;
                    if (names.TryGetValue(match.Groups["member"].Value, out var label) && JsonNode.Parse(bytes) is JsonObject member)
                    {
                        named++;
                        member["name"] = label;
                        bytes = JsonSerializer.SerializeToUtf8Bytes(member);
                    }
                }
                else
                {
                    networks++;
                }
                files[name] = bytes;
            }
            BackupService.Validate(files);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return await FailAsync($"Nothing was imported: {ex.Message}");
        }

        // Created by the controller, which may have been started together with this command.
        for (var i = 0; i < 60 && !Directory.Exists(inbox); i++) await Task.Delay(500, ct);
        if (!Directory.Exists(inbox)) return await FailAsync("The controller container is not running. Start it and try again.");

        var staging = await BackupService.StageAsync(inbox, files, ct);
        // Runs as root to read the old files; the controller does not.
        if (configuration.GetValue<int?>("Import:Owner") is { } owner) TakeOver(staging, owner);
        Directory.Move(staging, Path.Combine(inbox, "ready"));

        await output.WriteLineAsync($"Ready: {networks} networks, {members} members, {named} with a name. The controller takes them over when it starts, "
            + "or within seconds if it is already running. The old files were not changed.");
        return 0;

        async Task<int> FailAsync(string message)
        {
            await output.WriteLineAsync(message);
            return 1;
        }
    }

    private static bool IsRunning(string source)
    {
        var metrics = new FileInfo(Path.Combine(source, "metrics.prom"));
        return metrics.Exists && DateTime.UtcNow - metrics.LastWriteTimeUtc < RunningWithin;
    }

    /// <summary>ztncui keeps one small file per device: {"key":"device address","value":"name"}.</summary>
    private static async Task<Dictionary<string, string>> ReadNamesAsync(string folder, CancellationToken ct)
    {
        var names = new Dictionary<string, string>();
        foreach (var path in Directory.Exists(folder) ? Directory.EnumerateFiles(folder) : [])
        {
            try
            {
                if (JsonNode.Parse(await File.ReadAllBytesAsync(path, ct)) is JsonObject entry
                    && entry["key"] is JsonValue k && k.TryGetValue<string>(out var key) && Address().IsMatch(key)
                    && entry["value"] is JsonValue v && v.TryGetValue<string>(out var value) && !string.IsNullOrWhiteSpace(value))
                    names[key] = WebUtility.HtmlDecode(value).Trim(); // ztncui stores "&" as "&amp;"
            }
            // A name is not worth stopping for.
            catch (JsonException) { }
        }
        return names;
    }

    private static void TakeOver(string folder, int owner)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Append(folder))
            if (Chown(path, (uint)owner, (uint)owner) != 0) throw new IOException($"Could not change the owner of {path}");
    }

    [DllImport("libc", EntryPoint = "chown", SetLastError = true)]
    private static extern int Chown([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint owner, uint group);

    [GeneratedRegex(@"^[0-9a-f]{10}\z")]
    private static partial Regex Address();
}
