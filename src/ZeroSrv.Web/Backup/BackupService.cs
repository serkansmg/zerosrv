using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ZeroSrv.Web.Data;
using ZeroSrv.Web.Security;

namespace ZeroSrv.Web.Backup;

public enum RestoreResult { Ok, WrongPassword, NotABackup, Invalid, Busy }

/// <summary>
/// Backs up the controller's own files: its identity, and every network and member exactly as stored. Restoring
/// puts the same files back, so network IDs stay the same and members reconnect without doing anything.
/// Panel accounts are not included.
/// </summary>
public sealed partial class BackupService(
    ICurrentUser user, IDbContextFactory<AppDbContext> databases, IConfiguration configuration, ILogger<BackupService> logger)
{
    private const long MaxContent = 512L * 1024 * 1024;
    internal static readonly string[] Identity = ["identity.secret", "identity.public"];
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private string? Source => configuration["Controller:DataDirectory"];
    private string? Inbox => configuration["Controller:RestoreDirectory"];

    /// <summary>The controller could not copy the last backup (a full disk, for example) and changed nothing.</summary>
    public bool LastRestoreFailed => Inbox is not null && Directory.Exists(Path.Combine(Inbox, "failed"));

    public bool IsAvailable => Source is not null && Inbox is not null;

    public async Task<byte[]> CreateAsync(string password, CancellationToken ct = default)
    {
        var admin = await user.RequireAsync(UserRole.Admin, ct);
        ArgumentOutOfRangeException.ThrowIfLessThan(password.Length, BackupFile.MinPasswordLength);

        using var buffer = new MemoryStream();
        await using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in Identity) await AddAsync(zip, name, await File.ReadAllBytesAsync(Path.Combine(Source!, name), ct), ct);

            var networks = Path.Combine(Source!, "controller.d", "network");
            foreach (var path in Directory.Exists(networks) ? Directory.EnumerateFiles(networks, "*.json", SearchOption.AllDirectories) : [])
            {
                var name = Path.GetRelativePath(Source!, path).Replace('\\', '/');
                if (DataFile().IsMatch(name) && await ReadJsonAsync(path, ct) is { } json) await AddAsync(zip, name, json, ct);
            }

            await using var db = await databases.CreateDbContextAsync(ct);
            foreach (var rule in await db.RuleTexts.AsNoTracking().ToListAsync(ct))
                await AddAsync(zip, $"rules/{rule.NetworkId}.txt", Encoding.UTF8.GetBytes(rule.Text), ct);
            foreach (var bans in (await db.Bans.AsNoTracking().ToListAsync(ct)).GroupBy(b => b.NetworkId))
                await AddAsync(zip, $"bans/{bans.Key}.txt", Encoding.ASCII.GetBytes(string.Join('\n', bans.Select(b => b.MemberId))), ct);
        }

        logger.LogInformation("Backup created by {User}", admin.UserName);
        return BackupFile.Encrypt(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), password);
    }

    public async Task<RestoreResult> RestoreAsync(byte[] file, string password, CancellationToken ct = default)
    {
        var admin = await user.RequireAsync(UserRole.Admin, ct);
        if (!BackupFile.IsBackup(file)) return RestoreResult.NotABackup;
        if (BackupFile.Decrypt(file, password) is not { } content) return RestoreResult.WrongPassword;

        Dictionary<string, byte[]> files;
        try { files = await UnpackAsync(content, ct); }
        catch (InvalidDataException ex)
        {
            logger.LogWarning(ex, "Backup refused");
            return RestoreResult.Invalid;
        }

        await Gate.WaitAsync(ct);
        try
        {
            var ready = Path.Combine(Inbox!, "ready");
            if (Directory.Exists(ready)) return RestoreResult.Busy;

            var failed = Path.Combine(Inbox!, "failed");
            if (Directory.Exists(failed)) Directory.Delete(failed, recursive: true);

            // Written aside and renamed, so the controller never sees half a backup.
            var staging = await StageAsync(Inbox!, files.Where(f => !PanelFile().IsMatch(f.Key)), ct);

            await using var db = await databases.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.RuleTexts.ExecuteDeleteAsync(ct);
            db.RuleTexts.AddRange(files.Where(f => f.Key.StartsWith("rules/", StringComparison.Ordinal)).Select(f =>
                new NetworkRuleText { NetworkId = f.Key[6..22], Text = Encoding.UTF8.GetString(f.Value) }));
            await db.Bans.ExecuteDeleteAsync(ct);
            db.Bans.AddRange(files.Where(f => f.Key.StartsWith("bans/", StringComparison.Ordinal)).SelectMany(f =>
                Encoding.ASCII.GetString(f.Value).Split('\n').Distinct().Select(id => new BannedMember { NetworkId = f.Key[5..21], MemberId = id })));
            await db.SaveChangesAsync(ct);
            Directory.Move(staging, ready);
            await transaction.CommitAsync(ct);
        }
        finally
        {
            Gate.Release();
        }
        logger.LogWarning("Backup restored by {User}", admin.UserName);
        return RestoreResult.Ok;
    }

    /// <summary>Accepts only the files a backup can contain, each checked, before anything is written.</summary>
    private static async Task<Dictionary<string, byte[]>> UnpackAsync(byte[] content, CancellationToken ct)
    {
        await using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        var files = new Dictionary<string, byte[]>();
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            if (!Identity.Contains(name) && !DataFile().IsMatch(name) && !PanelFile().IsMatch(name)) throw new InvalidDataException($"Unexpected file: {name}");
            if ((total += entry.Length) > MaxContent) throw new InvalidDataException("Too large");
            await using var stream = await entry.OpenAsync(ct);
            var bytes = new byte[entry.Length];
            await stream.ReadExactlyAsync(bytes, ct);
            if (name.StartsWith("bans/", StringComparison.Ordinal) && !BanList().IsMatch(Encoding.ASCII.GetString(bytes)))
                throw new InvalidDataException($"Not a list of devices: {name}");
            if (!files.TryAdd(name, bytes)) throw new InvalidDataException($"Duplicate file: {name}");
        }

        Validate(files);
        return files;
    }

    /// <summary>One identity, and only networks that belong to it.</summary>
    internal static void Validate(IReadOnlyDictionary<string, byte[]> files)
    {
        if (!Identity.All(files.ContainsKey)) throw new InvalidDataException("No identity");
        var secret = IdentityText().Match(Encoding.ASCII.GetString(files["identity.secret"]).Trim());
        var pub = IdentityText().Match(Encoding.ASCII.GetString(files["identity.public"]).Trim());
        if (!secret.Success || !secret.Groups["secret"].Success || secret.Groups["public"].Value != pub.Groups["public"].Value)
            throw new InvalidDataException("Identity is not valid");

        var address = secret.Value[..10];
        foreach (var (name, bytes) in files)
        {
            if (DataFile().Match(name) is not { Success: true } data) continue;
            if (!data.Groups["network"].Value.StartsWith(address, StringComparison.Ordinal)) throw new InvalidDataException($"Network of another controller: {name}");
            try
            {
                using var json = JsonDocument.Parse(bytes);
                if (json.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Not an object: {name}");
            }
            catch (JsonException ex) { throw new InvalidDataException(name, ex); }
        }
    }

    /// <summary>Writes the files aside, readable only by the owner. Renaming the folder to "ready" hands them to the controller.</summary>
    internal static async Task<string> StageAsync(string inbox, IEnumerable<KeyValuePair<string, byte[]>> files, CancellationToken ct)
    {
        var staging = Path.Combine(inbox, "staging");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        foreach (var (name, bytes) in files)
        {
            var path = Path.Combine(staging, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes, ct);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return staging;
    }

    private static async Task AddAsync(ZipArchive zip, string name, byte[] content, CancellationToken ct)
    {
        await using var stream = await zip.CreateEntry(name).OpenAsync(ct);
        await stream.WriteAsync(content, ct);
    }

    /// <summary>
    /// The controller may be writing the file at this moment, so an incomplete one is read again. Still broken after
    /// that is an error: a backup that quietly misses a network is worse than none.
    /// </summary>
    private static async Task<byte[]?> ReadJsonAsync(string path, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(path, ct);
                using var json = JsonDocument.Parse(bytes);
                return bytes;
            }
            // Deleted meanwhile: the network or member is gone.
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (JsonException) when (attempt < 10) { await Task.Delay(100, ct); }
        }
    }

    [GeneratedRegex(@"^controller\.d/network/(?<network>[0-9a-f]{16})(/member/(?<member>[0-9a-f]{10}))?\.json\z")]
    internal static partial Regex DataFile();

    /// <summary>Kept in the panel's database, not by the controller.</summary>
    [GeneratedRegex(@"^(rules|bans)/[0-9a-f]{16}\.txt\z")]
    private static partial Regex PanelFile();

    [GeneratedRegex(@"^[0-9a-f]{10}(\n[0-9a-f]{10})*\z")]
    private static partial Regex BanList();

    [GeneratedRegex(@"^(?<public>[0-9a-f]{10}:0:[0-9a-f]{128})(:(?<secret>[0-9a-f]{128}))?\z")]
    private static partial Regex IdentityText();
}
