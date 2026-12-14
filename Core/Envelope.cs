using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace AnyHide.Core;

public enum ArchiveKdfProfile : byte { Standard = 1, HighMemory = 2 }

internal static class Envelope
{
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
        ArchiveKdfProfile profile = ArchiveKdfProfile.Standard)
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
            Protect(header, key, password, encrypt: true);
            output.Write(header);
            return (header, key);
        }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }

    internal static (byte[] Header, byte[] Key) Read(Stream input, ArchivePassword password)
    {
        byte[] header = new byte[Size];
        input.ReadExactly(header);
        if (!Matches(header))
            throw new InvalidDataException("Unknown AnyHide format or version.");
        byte[] key = GC.AllocateArray<byte>(32, pinned: true);
        try { Protect(header, key, password, encrypt: false); return (header, key); }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }

    static void Protect(byte[] h, byte[] key, ArchivePassword password, bool encrypt)
    {
        if (password.Length is 0 or > 1024) throw new ArgumentException("Enter a password of 1–1024 UTF-16 code units.");
        byte[] wrappingKey = GC.AllocateArray<byte>(32, pinned: true);
        try
        {
            var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
                .WithVersion(Argon2Parameters.Version13).WithSalt(h[8..24])
                .WithMemoryAsKB(MemoryKiB((ArchiveKdfProfile)h[6])).WithIterations(3).WithParallelism(4).Build();
            var generator = new Argon2BytesGenerator();
            generator.Init(parameters);
            byte[] pass = password.Encode();
            try { generator.GenerateBytes(pass, wrappingKey); }
            finally { CryptographicOperations.ZeroMemory(pass); }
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
