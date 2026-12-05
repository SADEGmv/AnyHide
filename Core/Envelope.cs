using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace AnyHide.Core;

internal static class Envelope
{
    // Eight fixed bytes select the v2 suite, including fixed KDF costs.
    static readonly byte[] Suite = "AnyXH\x02\x01\0"u8.ToArray();
    internal const int Size = 84;

    internal static bool Matches(ReadOnlySpan<byte> header) => header.Length >= Size && header[..8].SequenceEqual(Suite);

    internal static (byte[] Header, byte[] Key) Write(Stream output, string password)
    {
        byte[] header = RandomNumberGenerator.GetBytes(Size);
        Suite.CopyTo(header, 0);
        byte[] key = RandomNumberGenerator.GetBytes(32);
        try
        {
            Protect(header, key, password, encrypt: true);
            output.Write(header);
            return (header, key);
        }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }

    internal static (byte[] Header, byte[] Key) Read(Stream input, string password)
    {
        byte[] header = new byte[Size];
        input.ReadExactly(header);
        if (!Matches(header))
            throw new InvalidDataException("Unknown AnyHide format or version.");
        byte[] key = new byte[32];
        Protect(header, key, password, encrypt: false);
        return (header, key);
    }

    static void Protect(byte[] h, byte[] key, string password, bool encrypt)
    {
        if (password.Length is 0 or > 1024) throw new ArgumentException("Enter a password of 1–1024 characters.");
        var utf8 = new UTF8Encoding(false, true);
        byte[] pass = utf8.GetBytes(password);
        byte[] wrappingKey = new byte[32];
        try
        {
            var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
                .WithVersion(Argon2Parameters.Version13).WithSalt(h[8..24])
                .WithMemoryAsKB(65536).WithIterations(3).WithParallelism(4).Build();
            var generator = new Argon2BytesGenerator();
            generator.Init(parameters);
            generator.GenerateBytes(pass, wrappingKey);
            using var aes = new AesGcm(wrappingKey, 16);
            var nonce = h.AsSpan(24, 12);
            var cipher = h.AsSpan(36, 32);
            var tag = h.AsSpan(68, 16);
            if (encrypt) aes.Encrypt(nonce, key, cipher, tag, h.AsSpan(0, 36));
            else aes.Decrypt(nonce, cipher, tag, key, h.AsSpan(0, 36));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pass);
            CryptographicOperations.ZeroMemory(wrappingKey);
        }
    }
}
