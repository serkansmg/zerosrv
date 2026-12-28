using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ZeroSrv.Web.Backup;

/// <summary>
/// Password encryption for backups: PBKDF2-SHA256 and AES-256-GCM.
/// Layout: "ZSRV1", iterations (4 bytes), salt (16), nonce (12), tag (16), ciphertext.
/// </summary>
public static class BackupFile
{
    public const int MinPasswordLength = 12;
    private const int Iterations = 600_000, MaxIterations = 10_000_000, SaltSize = 16, NonceSize = 12, TagSize = 16;
    private const int HeaderSize = 5 + 4 + SaltSize + NonceSize;
    private static ReadOnlySpan<byte> Magic => "ZSRV1"u8;

    public static byte[] Encrypt(ReadOnlySpan<byte> content, string password)
    {
        var file = new byte[HeaderSize + TagSize + content.Length];
        Magic.CopyTo(file);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(5), Iterations);
        RandomNumberGenerator.Fill(file.AsSpan(9, SaltSize + NonceSize));
        using var aes = Cipher(file, password, Iterations);
        // The header is authenticated too, so nothing in the file can be changed unnoticed.
        aes.Encrypt(file.AsSpan(9 + SaltSize, NonceSize), content, file.AsSpan(HeaderSize + TagSize),
            file.AsSpan(HeaderSize, TagSize), file.AsSpan(0, HeaderSize));
        return file;
    }

    /// <summary>Null when the password is wrong or the file is damaged; the two cannot be told apart.</summary>
    public static byte[]? Decrypt(ReadOnlySpan<byte> file, string password)
    {
        if (!IsBackup(file)) return null;
        var iterations = BinaryPrimitives.ReadInt32BigEndian(file[5..]);
        if (iterations is < 1 or > MaxIterations) return null;
        using var aes = Cipher(file, password, iterations);
        var content = new byte[file.Length - HeaderSize - TagSize];
        try
        {
            aes.Decrypt(file.Slice(9 + SaltSize, NonceSize), file[(HeaderSize + TagSize)..],
                file.Slice(HeaderSize, TagSize), content, file[..HeaderSize]);
            return content;
        }
        catch (AuthenticationTagMismatchException) { return null; }
    }

    public static bool IsBackup(ReadOnlySpan<byte> file) => file.Length > HeaderSize + TagSize && file.StartsWith(Magic);

    private static AesGcm Cipher(ReadOnlySpan<byte> file, string password, int iterations) =>
        new(Rfc2898DeriveBytes.Pbkdf2(password, file.Slice(9, SaltSize), iterations, HashAlgorithmName.SHA256, 32), TagSize);
}
