using System.IO.Pipes;
using System.Security.Cryptography;
using AnyHide.Core;
using TinkStreamingAead;

internal static class CapacityTest
{
    // Stream a synthetic 100 GB v2 entry through the real envelope, cipher and archive reader.
    // The pipe bounds memory and avoids persisting two hundred gigabytes of test data.
    internal static async Task RunAsync()
    {
        const string password = "Capacity-Test42!";
        const string name = "capacity.bin";
        long size = ArchivePolicy.FormatFileLimit;
        long used = 1 + 4 + name.Length + 8 + size + 1;
        long padded = ArchivePolicy.PaddedLength(used);
        long segments = (padded + 40 + 1048559) / 1048560;
        long archiveBytes = Envelope.Size + 40 + padded + segments * 16;
        string pipe = "AnyHide.Capacity." + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(pipe, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 0, 1 << 20);
        using var client = new NamedPipeClientStream(".", pipe, PipeDirection.In, PipeOptions.CurrentUserOnly);
        var connected = server.WaitForConnectionAsync();
        client.Connect(5000);
        await connected;
        var expected = new Entry(name, name, false, size);
        var write = Task.Run(() =>
        {
            using (server)
            {
                var (header, key) = Envelope.Write(server, password);
                try
                {
                    using var cipher = Aes256GcmHkdf1MB.CreateEncryptStream(key, server, header);
                    using var writer = new BinaryWriter(cipher, PathRules.Utf8, true);
                    writer.Write((byte)2);
                    writer.Write(name.Length);
                    writer.Write(PathRules.Utf8.GetBytes(name));
                    writer.Write(size);
                    byte[] block = RandomNumberGenerator.GetBytes(1 << 20);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    for (long left = size; left > 0; left -= block.Length)
                    {
                        int n = (int)Math.Min(left, block.Length);
                        cipher.Write(block, 0, n);
                        hash.AppendData(block, 0, n);
                    }
                    expected.Digest = hash.GetHashAndReset();
                    writer.Write((byte)0);
                    Array.Clear(block);
                    for (long left = padded - used; left > 0; left -= block.Length)
                        cipher.Write(block, 0, (int)Math.Min(left, block.Length));
                }
                finally { CryptographicOperations.ZeroMemory(key); }
            }
        });
        try
        {
            Archive.ReadArchive(client, password, [expected], null, default, archiveBytes);
        }
        finally
        {
            client.Dispose();
            await write;
        }
    }
}
