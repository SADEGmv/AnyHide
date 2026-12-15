// Adapted from TinkStreamingAead 1.0.1, commit 93c37582d8f436517c67fa44253c7c45e2215e8d.
// Copyright (c) 2026 Saleh Alakhras. MIT license: licenses/TinkStreamingAead.txt.
using System;
using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace TinkStreamingAead;

/// <summary>
/// AES-256-GCM-HKDF Streaming AEAD implementation fully interoperable with
/// Google Tink's AES256_GCM_HKDF_1MB wire format.
/// </summary>
/// <remarks>
/// <b>Wire format:</b> <c>Header || segment_0 || segment_1 || ... || segment_k</c><br/>
/// <b>Header (40 bytes):</b> <c>1B header_len(0x28) || 32B salt || 7B nonce_prefix</c><br/>
/// <b>Key derivation:</b> <c>HKDF-SHA256(ikm=master_key, salt, info=associated_data) → 32B derived_key</c><br/>
/// <b>Per-segment nonce:</b> <c>nonce_prefix(7B) || counter(4B BE) || last_flag(1B)</c><br/>
/// <b>AES-256-GCM per segment:</b> AAD=empty, tag=16B appended<br/>
/// <b>Segment plaintext max:</b> seg0=1,048,520, seg1+=1,048,560
/// </remarks>
internal static class Aes256GcmHkdf1MB
{
    internal const int KeySize = 32;
    internal const int CiphertextSegment = 1_048_576;
    internal const int TagSize = 16;
    internal const int PlaintextSegment = CiphertextSegment - TagSize;            // 1,048,560
    internal const int NoncePrefixLen = 7;
    internal const int NonceLen = 12;
    internal const int HeaderLen = 1 + KeySize + NoncePrefixLen;                  // 40
    internal const int Seg0Plaintext = CiphertextSegment - HeaderLen - 0 - TagSize; // 1,048,520

    /// <summary>Creates a writable encrypting stream. Disposing it disposes <paramref name="ciphertext"/>.</summary>
    public static Stream CreateEncryptStream(byte[] key, Stream ciphertext, byte[]? aad = null)
    {
        ValidateKey(key);
        if (ciphertext is null) throw new ArgumentNullException(nameof(ciphertext));
        return new EncryptLazyStream(key, ciphertext, aad);
    }

    /// <summary>Creates a readable decrypting stream. Disposing it disposes <paramref name="ciphertext"/>.</summary>
    public static Stream CreateDecryptStream(byte[] key, Stream ciphertext, byte[]? aad = null)
    {
        ValidateKey(key);
        if (ciphertext is null) throw new ArgumentNullException(nameof(ciphertext));
        return new DecryptLazyStream(key, ciphertext, aad);
    }

    private static void EncryptOne(byte[] dk, byte[] np, uint seg, bool last,
                                   byte[] plain, int plainLen, byte[] cipher, byte[] tag)
    {
        byte[] nonce = MakeNonce(np, seg, last);
        using var aes = new AesGcm(dk, TagSize);
        aes.Encrypt(nonce, plain.AsSpan(0, plainLen), cipher.AsSpan(0, plainLen), tag.AsSpan());
    }

    private static void DecryptOne(byte[] dk, byte[] np, uint seg, bool last,
                                   byte[] cipher, int cipherLen, byte[] plain, int plainLen)
    {
        byte[] nonce = MakeNonce(np, seg, last);
        using var aes = new AesGcm(dk, TagSize);
        aes.Decrypt(nonce, cipher.AsSpan(0, plainLen), cipher.AsSpan(plainLen, TagSize), plain.AsSpan(0, plainLen));
    }


    // ═══════════════════════════════════════════════════════════════════════
    //  Header / Key Derivation
    // ═══════════════════════════════════════════════════════════════════════

    private static void GenerateHeader(out byte[] salt, out byte[] noncePrefix, Stream dst)
    {
        salt = new byte[KeySize];
        noncePrefix = new byte[NoncePrefixLen];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(salt);
        rng.GetBytes(noncePrefix);
        dst.WriteByte((byte)HeaderLen);
        dst.Write(salt, 0, salt.Length);
        dst.Write(noncePrefix, 0, noncePrefix.Length);
    }

    private static void ReadHeader(Stream src, out byte[] salt, out byte[] np)
    {
        int b = src.ReadByte();
        if (b < 0) throw new CryptographicException("Unexpected end of ciphertext: header missing or truncated.");
        if (b != HeaderLen) throw new CryptographicException($"Bad header length: expected {HeaderLen}, got {b}.");
        salt = new byte[KeySize]; np = new byte[NoncePrefixLen];
        Fill(salt, src); Fill(np, src);
    }

    private static byte[] Derive(byte[] salt, byte[] key, byte[]? aad)
    {
        var derived = GC.AllocateArray<byte>(KeySize, pinned: true);
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, key, derived.AsSpan(), salt, aad);
            return derived;
        }
        catch { CryptographicOperations.ZeroMemory(derived); throw; }
    }

    private static byte[] MakeNonce(byte[] np, uint seg, bool last)
    {
        byte[] n = new byte[NonceLen];
        Buffer.BlockCopy(np, 0, n, 0, NoncePrefixLen);
        n[7] = (byte)(seg >> 24); n[8] = (byte)(seg >> 16);
        n[9] = (byte)(seg >> 8);  n[10] = (byte)seg;
        n[11] = (byte)(last ? 0x01 : 0x00);
        return n;
    }

    // ═══════════════════════════════════════════════════════════════════════
    internal static void ValidateKey(byte[] key)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        if (key.Length != KeySize) throw new ArgumentException($"Key must be {KeySize} bytes.", nameof(key));
    }

    /// <summary>
    /// Guards against AES-GCM nonce reuse via segment-counter overflow. The Tink
    /// streaming format uses a 32-bit big-endian segment counter, so a stream may
    /// contain at most 2^32 segments. Advancing past <see cref="uint.MaxValue"/>
    /// would wrap the counter to 0 and reuse a nonce with the same derived key —
    /// catastrophic for AES-GCM — so encryption fails fast instead. Called only
    /// before advancing to a further (non-final) segment.
    /// </summary>
    internal static void EnsureCanAdvanceSegment(uint currentSegment)
    {
        if (currentSegment == uint.MaxValue)
            throw new InvalidOperationException(
                "Input too large: the AES-256-GCM-HKDF streaming format supports at most " +
                "2^32 segments (~4 PiB per stream). Split the input across multiple streams/keys.");
    }

    private static void Fill(byte[] buf, Stream s)
    {
        int off = 0;
        while (off < buf.Length)
        {
            int n = s.Read(buf, off, buf.Length - off);
            if (n == 0) throw new CryptographicException("Truncated ciphertext: header incomplete.");
            off += n;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    private sealed class EncryptLazyStream : Stream
    {
        private readonly byte[] _key;
        private readonly Stream _inner;
        private readonly byte[]? _aad;
        private byte[]? _dk, _np;
        private readonly byte[] _buf;
        private int _pos;
        private uint _seg;
        private bool _hdr;
        private bool _disposed;
        private bool _faulted;

        public EncryptLazyStream(byte[] key, Stream inner, byte[]? aad)
        {
            _key = key; _inner = inner; _aad = aad;
            _buf = new byte[PlaintextSegment];
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !_disposed && !_faulted;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void WriteByte(byte value)
        {
            Span<byte> one = stackalloc byte[1] { value };
            try { Write(one); }
            finally { CryptographicOperations.ZeroMemory(one); }
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_disposed || _faulted, this);
            if (buffer.IsEmpty) return;
            try { WriteSegments(buffer); }
            catch
            {
                _faulted = true;
                CleanupSensitive();
                throw;
            }
        }

        private void WriteSegments(ReadOnlySpan<byte> buffer)
        {
            EnsureHeader();
            while (!buffer.IsEmpty)
            {
                int max = _seg == 0 ? Seg0Plaintext : PlaintextSegment;
                if (_pos == max)
                {
                    // The segment buffer is full and more data is arriving, so this
                    // segment cannot be the last one — flush it as a non-last segment.
                    // A full buffer is only flushed as the LAST segment at Dispose,
                    // so exact-multiple plaintexts produce Tink's canonical
                    // full-final-segment form (no extra empty trailing segment).
                    FlushSegment(false);
                    CryptographicOperations.ZeroMemory(_buf.AsSpan(0, _pos));
                    EnsureCanAdvanceSegment(_seg);
                    _pos = 0; _seg++;
                    max = _seg == 0 ? Seg0Plaintext : PlaintextSegment;
                }
                int n = Math.Min(max - _pos, buffer.Length);
                buffer[..n].CopyTo(_buf.AsSpan(_pos));
                _pos += n;
                buffer = buffer[n..];
            }
        }

        public override void Flush()
        {
            // Only flush the underlying stream; partial segments are only
            // written on Dispose/Close (as the final segment with last=true).
            // This matches Tink's behavior where flush() does not force
            // a partial segment write.
            ObjectDisposedException.ThrowIf(_disposed, this);
            // BinaryWriter flushes on disposal. Preserve an earlier I/O error.
            if (_faulted) return;
            try { if (_hdr) _inner.Flush(); }
            catch
            {
                _faulted = true;
                CleanupSensitive();
                throw;
            }
        }

        private void FlushSegment(bool last)
        {
            byte[] c = ArrayPool<byte>.Shared.Rent(CiphertextSegment);
            byte[] t = new byte[TagSize];
            try
            {
                EncryptOne(_dk!, _np!, _seg, last, _buf, _pos, c, t);
                _inner.Write(c, 0, _pos);
                _inner.Write(t, 0, TagSize);
            }
            finally { ArrayPool<byte>.Shared.Return(c); }
        }

        private void EnsureHeader()
        {
            if (_hdr) return;
            byte[] salt; GenerateHeader(out salt, out _np, _inner);
            _dk = Derive(salt, _key, _aad);
            _hdr = true;
        }

        private void CleanupSensitive()
        {
            CryptographicOperations.ZeroMemory(_buf);
            if (_dk != null) CryptographicOperations.ZeroMemory(_dk);
        }

        private void FinalizeSegment()
        {
            if (!_hdr)
            {
                // Nothing was ever written. Per the Tink spec, empty plaintext
                // produces header + empty last segment (40 + 16 = 56 bytes).
                EnsureHeader();
                FlushSegment(true);
                _seg++;
                return;
            }

            // At least one Write occurred. With delayed flushing the buffer always
            // holds the trailing bytes of the stream (1..max for non-empty input),
            // so emit it as the final segment with the last-segment flag set. This
            // yields a full final segment for exact-multiple plaintexts, instead of an
            // extra empty trailing segment.
            FlushSegment(true);
            _pos = 0; _seg++;
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _disposed = true;
                try { if (!_faulted) FinalizeSegment(); }
                finally
                {
                    CleanupSensitive();
                    _inner.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                try { if (!_faulted) FinalizeSegment(); }
                finally
                {
                    CleanupSensitive();
                    await _inner.DisposeAsync().ConfigureAwait(false);
                }
            }
            GC.SuppressFinalize(this);
        }

        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin org) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  Lazy Decrypt Stream
    // ═══════════════════════════════════════════════════════════════════════

    private sealed class DecryptLazyStream : Stream, IAsyncDisposable
    {
        private readonly byte[] _key;
        private readonly Stream _inner;
        private readonly byte[]? _aad;
        private byte[]? _dk, _np;
        private byte[]? _outBuf;
        private int _outPos, _outLen;
        private uint _seg;
        private bool _hdr, _eof;
        private bool _disposed;
        private bool _faulted;
        private byte _carry;     // one look-ahead byte of the next segment
        private bool _hasCarry;

        public DecryptLazyStream(byte[] key, Stream inner, byte[]? aad)
        { _key = key; _inner = inner; _aad = aad; _outBuf = null!; }

        public override bool CanRead => !_disposed && !_faulted;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int ReadByte()
        {
            Span<byte> one = stackalloc byte[1];
            try { return Read(one) == 0 ? -1 : one[0]; }
            finally { CryptographicOperations.ZeroMemory(one); }
        }

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_disposed || _faulted, this);
            if (buffer.IsEmpty) return 0;
            try { return ReadSegments(buffer); }
            catch
            {
                _faulted = true;
                CleanupSensitive();
                throw;
            }
        }

        private int ReadSegments(Span<byte> buffer)
        {
            EnsureHeader();
            int total = 0;
            while (!buffer.IsEmpty)
            {
                if (_outLen > 0)
                {
                    int n = Math.Min(_outLen, buffer.Length);
                    var consumed = _outBuf.AsSpan(_outPos, n);
                    consumed.CopyTo(buffer);
                    CryptographicOperations.ZeroMemory(consumed);
                    buffer = buffer[n..];
                    _outPos += n; _outLen -= n; total += n;
                    if (_outLen == 0) _outPos = 0;
                    if (buffer.IsEmpty) break;
                }
                if (_eof) break;
                if (!ReadNextSegment()) break;
            }
            return total;
        }

        private bool ReadNextSegment()
        {
            int expect = _seg == 0 ? (Seg0Plaintext + TagSize) : CiphertextSegment;
            byte[] c = ArrayPool<byte>.Shared.Rent(expect + 1); // +1 to hold the look-ahead byte
            try
            {
                int off = 0;
                if (_hasCarry) { c[0] = _carry; off = 1; _hasCarry = false; }
                while (off < expect)
                {
                    int n = _inner.Read(c, off, expect - off);
                    if (n == 0) break;
                    off += n;
                }
                if (off == 0)
                {
                    // No segment bytes after the header. A valid Tink ciphertext always has
                    // at least one (authenticated) segment — empty plaintext is header + a
                    // 16-byte tag-only final segment — so a header-only stream is forged or
                    // truncated and must fail rather than report a successful empty read.
                    // (For seg > 0 the one-byte look-ahead guarantees a carry byte is already
                    // buffered, so off is never 0 there; this only triggers on a header-only
                    // ciphertext.)
                    throw new CryptographicException(
                        "Truncated ciphertext: expected at least one segment after the header.");
                }

                // A full-sized segment is the last one only if no more ciphertext
                // follows. We must look ahead by one byte to distinguish a full
                // FINAL segment (Tink's canonical encoding for exact-multiple
                // plaintexts) from a full non-final segment — otherwise the
                // last-segment flag in the nonce is wrong and the GCM tag fails.
                bool last;
                if (off < expect)
                {
                    last = true;
                }
                else
                {
                    int peek = _inner.Read(c, off, 1);
                    if (peek == 0) { last = true; }
                    else { last = false; _carry = c[off]; _hasCarry = true; }
                }

                if (off < TagSize) throw new CryptographicException("Truncated ciphertext segment.");

                int plen = off - TagSize;
                if (_outBuf == null) _outBuf = new byte[PlaintextSegment];
                DecryptOne(_dk!, _np!, _seg, last, c, off, _outBuf!, plen);
                _outPos = 0; _outLen = plen;
                _seg++;
                if (last) _eof = true;
                return true;
            }
            finally { ArrayPool<byte>.Shared.Return(c); }
        }

        private void EnsureHeader()
        {
            if (_hdr) return;
            ReadHeader(_inner, out byte[] salt, out _np);
            _dk = Derive(salt, _key, _aad);
            _hdr = true;
        }

        private void CleanupSensitive()
        {
            if (_outBuf != null) CryptographicOperations.ZeroMemory(_outBuf);
            if (_dk != null) CryptographicOperations.ZeroMemory(_dk);
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _disposed = true;
                CleanupSensitive();
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                CleanupSensitive();
                await _inner.DisposeAsync().ConfigureAwait(false);
            }
            GC.SuppressFinalize(this);
        }

        public override void Flush() => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin org) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
    }
}
