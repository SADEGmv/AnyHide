using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace AnyHide.Core;

public enum ArchiveKdfProfile : byte { Standard = 1, HighMemory = 2 }

public sealed class ArchiveMemoryException : IOException
{
    internal ArchiveMemoryException(Exception? cause = null)
        : base("Insufficient memory for this archive. Free memory and try again.", cause) { }
}

internal static class Envelope
{
    // The WPF app serializes operations. Library clients may run several at once.
    private static readonly SemaphoreSlim DerivationSlot = new(1, 1);
    private static ReadOnlySpan<byte> Magic => "AnyXH\x02"u8;
    internal const int Size = 84;

    // Each suite is immutable. New IDs can define new costs in future builds.
    // Only the two compiled choices can reach Argon2; input cannot supply a memory size.
    private static int MemoryKiB(ArchiveKdfProfile profile) => profile switch
    {
        ArchiveKdfProfile.Standard => 65_536,
        ArchiveKdfProfile.HighMemory => 262_144,
        _ => 0
    };

    internal static bool Matches(ReadOnlySpan<byte> header) => header.Length >= Size &&
        header.StartsWith(Magic) && header[7] == 0 && MemoryKiB((ArchiveKdfProfile)header[6]) != 0;

    internal static (byte[] Header, byte[] Key) Write(Stream output, ArchivePassword password,
        ArchiveKdfProfile profile = ArchiveKdfProfile.Standard, CancellationToken token = default)
    {
        if (MemoryKiB(profile) == 0) throw new ArgumentOutOfRangeException(nameof(profile));
        byte[] header = RandomNumberGenerator.GetBytes(Size);
        Magic.CopyTo(header);
        header[6] = (byte)profile;
        header[7] = 0;
        byte[] key = GC.AllocateArray<byte>(32, pinned: true);
        try
        {
            RandomNumberGenerator.Fill(key);
            Protect(header, key, password, encrypt: true, token);
            output.Write(header);
            return (header, key);
        }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }

    internal static (byte[] Header, byte[] Key) Read(Stream input, ArchivePassword password, CancellationToken token = default)
    {
        byte[] header = new byte[Size];
        input.ReadExactly(header);
        if (!Matches(header))
            throw new InvalidDataException("Unknown AnyHide format or version.");
        byte[] key = GC.AllocateArray<byte>(32, pinned: true);
        try { Protect(header, key, password, encrypt: false, token); return (header, key); }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }

    private static void DeriveKey(byte[] header, ArchivePassword password, byte[] wrappingKey, CancellationToken token)
    {
        DerivationSlot.Wait(token);
        try
        {
            int memory = MemoryKiB((ArchiveKdfProfile)header[6]);
            // A hard heap limit below Argon2's working set cannot possibly succeed.
            // Allow space for the runtime, parser and stream buffers as well.
            const long reserve = 32L << 20;
            long budget = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (budget > 0 && budget < memory * 1024L + reserve)
                throw new ArchiveMemoryException();
            token.ThrowIfCancellationRequested();
            var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
                .WithVersion(Argon2Parameters.Version13).WithSalt(header[8..24])
                .WithMemoryAsKB(memory).WithIterations(3).WithParallelism(4).Build();
            var generator = new Argon2BytesGenerator();
            generator.Init(parameters);
            token.ThrowIfCancellationRequested();
            byte[] pass = password.Encode();
            // BouncyCastle cannot interrupt an Argon2 pass in progress.
            try { generator.GenerateBytes(pass, wrappingKey); }
            finally { CryptographicOperations.ZeroMemory(pass); }
            token.ThrowIfCancellationRequested();
        }
        catch (OutOfMemoryException error) { throw new ArchiveMemoryException(error); }
        finally { DerivationSlot.Release(); }
    }

    static void Protect(byte[] h, byte[] key, ArchivePassword password, bool encrypt, CancellationToken token)
    {
        if (password.Length is 0 or > 1024) throw new ArgumentException("Enter a password of 1–1024 UTF-16 code units.");
        byte[] wrappingKey = GC.AllocateArray<byte>(32, pinned: true);
        try
        {
            DeriveKey(h, password, wrappingKey, token);
            using var aes = new AesGcm(wrappingKey, 16);
            var nonce = h.AsSpan(24, 12);
            var cipher = h.AsSpan(36, 32);
            var tag = h.AsSpan(68, 16);
            if (encrypt) aes.Encrypt(nonce, key, cipher, tag, h.AsSpan(0, 36));
            else aes.Decrypt(nonce, cipher, tag, key, h.AsSpan(0, 36));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrappingKey);
        }
    }
}
