using System.Reflection;
using System.Security.Cryptography;
using TinkStreamingAead;

internal static class StreamCleanupTests
{
    // HRESULT_FROM_WIN32(ERROR_DISK_FULL). No physical drive needs to be filled.
    internal static IOException DiskFull() => new("Synthetic disk full", unchecked((int)0x80070070));

    internal static async Task Run(Action<bool, string> check)
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] sample = [11, 22, 33];
        using var baseline = new MemoryStream();
        using (var stream = Aes256GcmHkdf1MB.CreateEncryptStream(key, baseline))
            stream.Write(sample);

        try
        {
            foreach (bool asynchronous in new[] { false, true })
            foreach (bool encrypt in new[] { true, false })
            foreach (string fault in encrypt ? new[] { "none", "write", "close" } : new[] { "none", "close" })
            {
                var inner = new TestStream();
                Stream stream;
                if (encrypt)
                {
                    stream = Aes256GcmHkdf1MB.CreateEncryptStream(key, inner);
                    stream.Write(sample);
                }
                else
                {
                    inner.Write(baseline.ToArray());
                    inner.Position = 0;
                    stream = Aes256GcmHkdf1MB.CreateDecryptStream(key, inner);
                    var output = new byte[1];
                    stream.ReadExactly(output);
                    if (output[0] != sample[0]) throw new InvalidDataException();
                }
                // Observe only buffers owned by this test stream. Keep references across disposal.
                byte[] plaintext = Buffer(stream, encrypt ? "_buf" : "_outBuf");
                byte[] derivedKey = Buffer(stream, "_dk");
                if ((encrypt ? !plaintext.AsSpan(0, sample.Length).SequenceEqual(sample) :
                    plaintext[0] != 0 || !plaintext.AsSpan(1, sample.Length - 1).SequenceEqual(sample.AsSpan(1))) ||
                    !derivedKey.AsSpan().ContainsAnyExcept((byte)0))
                    throw new InvalidOperationException("Cleanup test buffers were not initialized.");

                inner.Fault = fault;
                bool ioFailed = false;
                try
                {
                    if (asynchronous) await stream.DisposeAsync();
                    else stream.Dispose();
                }
                catch (IOException ex) when (ReferenceEquals(ex, inner.Error)) { ioFailed = true; }

                // Repeated disposal must not emit another segment or touch the closed device.
                stream.Dispose();
                await stream.DisposeAsync();
                check(ioFailed == (fault != "none") && inner.CloseCount == 1 &&
                    !plaintext.AsSpan().ContainsAnyExcept((byte)0) &&
                    !derivedKey.AsSpan().ContainsAnyExcept((byte)0),
                    $"{(encrypt ? "encrypt" : "decrypt")} clears plaintext and key, async={asynchronous}, fault={fault}");
            }
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        TestMidStreamFaults(check);
    }

    private static void TestMidStreamFaults(Action<bool, string> check)
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] full = new byte[Aes256GcmHkdf1MB.Seg0Plaintext];
        full.AsSpan().Fill(42);
        try
        {
            using var broken = new TestStream { Error = DiskFull() };
            using var writer = Aes256GcmHkdf1MB.CreateEncryptStream(key, broken);
            writer.Write(full);
            var pending = Buffer(writer, "_buf");
            var derived = Buffer(writer, "_dk");
            broken.Fault = "write";
            try
            {
                using var binary = new BinaryWriter(writer, System.Text.Encoding.UTF8, leaveOpen: true);
                binary.Write((byte)7);
                throw new Exception("Expected interrupted segment write");
            }
            catch (IOException ex) when (ReferenceEquals(ex, broken.Error)) { }
            check(!writer.CanWrite && IsClear(pending) && IsClear(derived),
                "AH-02 interrupted non-final write clears secrets before disposal");
            long length = broken.Length;
            broken.Fault = "none";
            writer.Dispose();
            check(broken.ToArray().Length == length, "AH-02 close does not retry an interrupted segment");

            using var storage = new TestStream();
            using var flushing = Aes256GcmHkdf1MB.CreateEncryptStream(key, storage);
            flushing.WriteByte(1);
            storage.Fault = "flush";
            try { flushing.Flush(); throw new Exception("Expected a flush failure"); }
            catch (IOException ex) when (ReferenceEquals(ex, storage.Error)) { }
            check(IsClear(Buffer(flushing, "_buf")) && IsClear(Buffer(flushing, "_dk")),
                "AH-02 failed flush immediately clears plaintext and key");

            using var file = new MemoryStream();
            using (var enc = Aes256GcmHkdf1MB.CreateEncryptStream(key, file))
            {
                enc.Write(full);
                enc.WriteByte(7);
                check(IsClear(Buffer(enc, "_buf").AsSpan(1)), "AH-01 flushed segment plaintext erased");
            }
            var bytes = file.ToArray();
            using var interrupted = new TestStream();
            interrupted.Write(bytes);
            interrupted.Position = 0;
            using var reading = Aes256GcmHkdf1MB.CreateDecryptStream(key, interrupted);
            reading.ReadExactly(full);
            interrupted.Fault = "read";
            try { reading.ReadByte(); throw new Exception("Expected interrupted segment read"); }
            catch (IOException ex) when (ReferenceEquals(ex, interrupted.Error)) { }
            check(!reading.CanRead && IsClear(Buffer(reading, "_outBuf")) && IsClear(Buffer(reading, "_dk")),
                "AH-02 failed input read immediately clears plaintext and key");
            bytes[^1] ^= 1;
            using var reader = Aes256GcmHkdf1MB.CreateDecryptStream(key, new MemoryStream(bytes));
            reader.ReadExactly(full);
            var plain = Buffer(reader, "_outBuf");
            var dk = Buffer(reader, "_dk");
            check(IsClear(plain), "AH-01 consumed plaintext erased before close");
            try { reader.ReadByte(); throw new Exception("Expected rejected final tag"); }
            catch (CryptographicException) { }
            check(!reader.CanRead && IsClear(plain) && IsClear(dk),
                "AH-02 failed authentication clears stream secrets before disposal");
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static bool IsClear(ReadOnlySpan<byte> value) => !value.ContainsAnyExcept((byte)0);

    private static byte[] Buffer(Stream stream, string name) =>
        (byte[])(stream.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(stream)
            ?? throw new InvalidOperationException($"Missing cleanup test field {name}"));

    private sealed class TestStream : MemoryStream
    {
        internal string Fault = "none";
        internal IOException Error { get; init; } = new("Synthetic storage error");
        internal int CloseCount;
        public override void Flush()
        {
            if (Fault == "flush") throw Error;
            base.Flush();
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Fault == "read") throw Error;
            return base.Read(buffer, offset, count);
        }
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (Fault == "write") throw Error;
            base.Write(buffer, offset, count);
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) CloseCount++;
            if (Fault == "close") throw Error;
        }
    }
}
