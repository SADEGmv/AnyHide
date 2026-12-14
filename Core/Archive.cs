using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.ComponentModel;
using TinkStreamingAead;

namespace AnyHide.Core;

public sealed record Status(string Phase, long Done, long Total);
public sealed record Result(string Output, IReadOnlyList<string> RemovalReport);
public static class Archive
{
    const byte Folder = 1, FileEntry = 2, End = 0;
    const int BufferSize = 128 * 1024;

    [DllImport("kernel32", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileEx(string from, string to, uint flags);

    static void PublishFile(string temporary, string final)
    {
        if (OperatingSystem.IsWindows())
        {
            // MOVEFILE_WRITE_THROUGH, without REPLACE_EXISTING.
            if (!MoveFileEx(temporary, final, 8))
                throw new IOException("Could not publish the archive.", new Win32Exception());
        }
        else File.Move(temporary, final);
    }

    public static void ValidateSelection(IEnumerable<string> inputs, CancellationToken token = default) =>
        PathRules.Collect(inputs, null, token);

    public static Result Create(IEnumerable<string> inputs, string destination, string password, bool remove = false,
        IProgress<Status>? progress = null, CancellationToken token = default)
        => CreateCore(inputs, destination, password, remove, progress, token);

    public static Result Create(IEnumerable<string> inputs, string destination, string password, ArchiveKdfProfile profile,
        bool remove = false, IProgress<Status>? progress = null, CancellationToken token = default)
        => CreateCore(inputs, destination, password, remove, progress, token, profile);

    internal static Result CreateCore(IEnumerable<string> inputs, string destination, ArchivePassword password, bool remove,
        IProgress<Status>? progress, CancellationToken token, ArchiveKdfProfile profile = ArchiveKdfProfile.Standard)
    {
        token.ThrowIfCancellationRequested();
        if (ArchivePolicy.CheckPassword(password) != PasswordVerdict.Accepted)
            throw new ArgumentException("Choose an uncommon passphrase of at least 15 characters.", nameof(password));
        string requested = Path.GetFullPath(destination);
        PathRules.NoLinks(Path.GetDirectoryName(requested)!);
        if (File.Exists(requested) || Directory.Exists(requested)) throw new IOException("Destination already exists.");
        if (remove && !OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Verified removal requires Windows.");
        var entries = PathRules.Collect(inputs, requested, token);
        string final = BindOutput(requested);
        string parent = Path.GetDirectoryName(final)!;
        long total = entries.Sum(e => e.Length);
        long used = checked(1 + entries.Sum(e => 5L + PathRules.Utf8.GetByteCount(e.Name) + (e.Directory ? 0 : 8 + e.Length)));
        long padding = ArchivePolicy.PaddedLength(used) - used;
        string id = Guid.NewGuid().ToString("N");
        string temp = Path.Combine(parent, Recovery.ArchiveName(id));
        FileStream? lease = null;
        FileIdentity? identity = null;
        bool finished = false;
        token.ThrowIfCancellationRequested();
        var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            using (file)
            {
                if (OperatingSystem.IsWindows() && RestoreDestination.IsVolumePath(temp))
                {
                    identity = VerifiedRemoval.Capture(file.SafeFileHandle).Identity;
                    lease = Recovery.TrackArchive(id, temp, identity.Value);
                }
                var (header, key) = Envelope.Write(file, password, profile, token);
                try
                {
                    using var cipher = Aes256GcmHkdf1MB.CreateEncryptStream(key, new BorrowedStream(file), header);
                    using var writer = new BinaryWriter(cipher, PathRules.Utf8, true);
                    long done = 0;
                    var buffer = new byte[BufferSize];
                    try
                    {
                        foreach (var e in entries)
                        {
                            token.ThrowIfCancellationRequested();
                            writer.Write(e.Directory ? Folder : FileEntry);
                            var name = PathRules.Utf8.GetBytes(e.Name);
                            writer.Write(name.Length); writer.Write(name);
                            if (e.Directory) continue;
                            PathRules.NoLinks(e.Path);
                            // Copy already owns a wipeable buffer. Avoid a second plaintext FileStream buffer.
                            using var source = new FileStream(e.Path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
                            if (source.Length != e.Length) throw new IOException("Source changed during encryption.");
                            if (remove) e.Source = VerifiedRemoval.Capture(source.SafeFileHandle);
                            writer.Write(e.Length);
                            e.Digest = Copy(source, cipher, e.Length, buffer, token, n =>
                                progress?.Report(new("Encrypting", done += n, total)));
                        }
                        writer.Write(End);
                        Array.Clear(buffer);
                        for (long left = padding; left > 0; left -= buffer.Length)
                        {
                            token.ThrowIfCancellationRequested();
                            cipher.Write(buffer, 0, (int)Math.Min(left, buffer.Length));
                        }
                    }
                    finally { CryptographicOperations.ZeroMemory(buffer); }
                }
                finally { CryptographicOperations.ZeroMemory(key); }
                progress?.Report(new("Finalizing", 0, 0));
                token.ThrowIfCancellationRequested();
                file.Flush(true);
                file.Position = 0;
                ReadArchive(file, password, entries, progress, token);
                progress?.Report(new("Publishing", 0, 0));
                if (BindOutput(requested) != final) throw new IOException("Archive destination changed.");
            }
            token.ThrowIfCancellationRequested();
            PublishFile(temp, final);
            finished = true;
        }
        catch (Exception failure)
        {
            try
            {
                if (identity.HasValue) VerifiedRemoval.DiscardPartial(temp, identity.Value.Stamp);
                else File.Delete(temp);
                finished = true;
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException or Win32Exception)
            {
                throw new IOException("The temporary archive could not be removed. Reconnect the original drive and retry cleanup.",
                    new AggregateException(failure, cleanup));
            }
            throw;
        }
        finally
        {
            if (lease != null)
            {
                lease.Dispose();
                if (finished) Recovery.Forget(lease.Name);
            }
        }
        if (!remove) return new(requested, []);

        var sources = entries.Where(entry => !entry.Directory).DistinctBy(entry => entry.Source?.Identity).ToArray();
        progress?.Report(new("CheckingFinal", 0, 0));
        using var pinned = File.Open(final, FileMode.Open, FileAccess.Read, FileShare.Read);
        var saved = VerifiedRemoval.Capture(pinned.SafeFileHandle);
        if (identity.HasValue && identity.Value != saved.Identity)
            throw new IOException("Published archive identity changed. Originals were kept.");
        try
        {
            // Confirm the file at the final path before authorizing any deletion.
            ReadArchive(pinned, password, entries, progress, token, verificationPhase: "CheckingFinal");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(requested, sources.Select(entry => "Kept (cancelled): " + entry.Path).ToArray());
        }

        // A pinned handle alone can outlive a disconnected destination or a renamed parent.
        // Recheck the selected path after hashing each source, immediately before deletion.
        void CheckArchive()
        {
            if (BindOutput(requested) != final) throw new IOException(VerifiedRemoval.ArchiveUnavailable);
            PathRules.NoLinks(final);
            using var current = File.Open(final, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (VerifiedRemoval.Capture(current.SafeFileHandle) != saved || current.Length != pinned.Length)
                throw new IOException(VerifiedRemoval.ArchiveUnavailable);
        }

        var reports = new List<string>(sources.Length);
        foreach (var entry in sources)
        {
            if (!token.IsCancellationRequested)
                progress?.Report(new("Removing", reports.Count, sources.Length));
            if (token.IsCancellationRequested) { reports.Add("Kept (cancelled): " + entry.Path); continue; }
            try
            {
                VerifiedRemoval.Delete(entry, CheckArchive, token);
                reports.Add("Deleted: " + entry.Path);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                reports.Add("Kept (cancelled): " + entry.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or
                System.Security.SecurityException or NotSupportedException)
            { reports.Add("Kept: " + entry.Path + " — " + ex.Message); }
        }
        return new(requested, reports);
    }

    // Keep local writes bound to the original volume even if Windows reuses its drive letter.
    private static string BindOutput(string requested)
    {
        if (!OperatingSystem.IsWindows() || Path.GetPathRoot(requested) is not { Length: 3 } root ||
            new DriveInfo(root).DriveType == DriveType.Network) return requested;
        return RestoreDestination.Resolve(requested);
    }

    public static bool Recognizes(string path)
    {
        Span<byte> header = stackalloc byte[Envelope.Size];
        using var file = File.OpenRead(path);
        int read = file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return Envelope.Matches(header[..read]);
    }

    public static void Verify(string archive, string password, IProgress<Status>? progress = null, CancellationToken token = default)
        => VerifyCore(archive, password, progress, token);

    internal static void VerifyCore(string archive, ArchivePassword password, IProgress<Status>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var file = File.OpenRead(archive);
        ReadArchive(file, password, null, progress, token);
    }

    public static string Restore(string archive, string destination, string password, IProgress<Status>? progress = null,
        CancellationToken token = default, RestorePolicy policy = RestorePolicy.Standard)
        => RestoreCore(archive, destination, password, RestoreDestination.Resolve, RestoreDestination.Read,
            policy, LocalStorage.IsInternal, progress, token);

    internal static string RestoreCore(string archive, string destination, ArchivePassword password,
        Func<string, string> resolve, Func<string, VolumeProtection> readProtection,
        RestorePolicy policy, Func<string, bool> isInternal,
        IProgress<Status>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string requested = Path.GetFullPath(destination);
        string final = resolve(requested);
        bool localStandard = policy == RestorePolicy.Standard && isInternal(final);
        if (!localStandard) readProtection(final).RequireProtected();
        token.ThrowIfCancellationRequested();
        if (File.Exists(final) || Directory.Exists(final)) throw new IOException("Choose a new recovery folder.");
        using var file = File.OpenRead(archive);
        var (header, key) = Envelope.Read(file, password, token);
        try
        {
            token.ThrowIfCancellationRequested();
            var (stage, lease) = Recovery.Begin(Path.GetDirectoryName(final)!);
            string record = lease.Name;
            bool finished = false;
            try
            {
                var restored = new List<Entry>();
                ReadPayload(file, file.Length, header, key, stage, null, progress, token, restored);
                CryptographicOperations.ZeroMemory(key);
                CheckRestoredTree(stage, restored, progress, token);
                progress?.Report(new("Publishing", 0, 0));
                token.ThrowIfCancellationRequested();
                if (resolve(requested) != final) throw new RestoreBlockedException(RestoreBlock.Unknown);
                if (!localStandard) readProtection(final).RequireProtected();
                else if (!isInternal(final)) throw new RestoreBlockedException(RestoreBlock.Unknown);
                Recovery.CheckPrivateStage(stage);
                token.ThrowIfCancellationRequested();
                Directory.Move(stage, final);
                finished = true;
            }
            catch (Exception failure)
            {
                try
                {
                    PathRules.NoLinks(stage);
                    Directory.Delete(stage, true);
                    finished = true;
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    throw new IOException(
                        failure.Message + " Temporary recovery data could not be removed. Use Clean interrupted operations.",
                        new AggregateException(failure, cleanup));
                }
                throw;
            }
            finally
            {
                lease.Dispose();
                if (finished) Recovery.Forget(record);
            }
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        return requested;
    }

    internal static void ReadArchive(Stream file, ArchivePassword password, List<Entry>? expected,
        IProgress<Status>? progress, CancellationToken token, long? streamLength = null, string verificationPhase = "Verifying")
    {
        token.ThrowIfCancellationRequested();
        var (header, key) = Envelope.Read(file, password, token);
        try { ReadPayload(file, streamLength ?? file.Length, header, key, null, expected, progress, token,
            verificationPhase: verificationPhase); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    static void ReadPayload(Stream file, long streamLength, byte[] header, byte[] key, string? stage, List<Entry>? expected,
        IProgress<Status>? progress, CancellationToken token, List<Entry>? restored = null,
        string verificationPhase = "Verifying")
    {
        var buffer = new byte[BufferSize];
        try
        {
            using var plain = Aes256GcmHkdf1MB.CreateDecryptStream(key, new BorrowedStream(file), header);
            using var reader = new BinaryReader(plain, PathRules.Utf8, true);
            var known = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            long used = 1; // End marker.
            int bytes = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                byte kind = reader.ReadByte();
                if (kind == End) break;
                if (kind is not (Folder or FileEntry) || known.Count >= PathRules.MaxEntries) throw Bad();
                int length = reader.ReadInt32();
                if (length is <= 0 or > PathRules.MaxNameBytes || (bytes += length) > PathRules.MaxNamesTotal) throw Bad();
                used = checked(used + 5 + length);
                var nameBytes = reader.ReadBytes(length);
                if (nameBytes.Length != length) throw Bad();
                string name = PathRules.Utf8.GetString(nameBytes);
                PathRules.Validate(name);
                int slash = name.LastIndexOf('/');
                if (slash >= 0 && !known.GetValueOrDefault(name[..slash])) throw Bad();
                int index = known.Count;
                if (!known.TryAdd(name, kind == Folder)) throw Bad();
                Entry? match = expected == null ? null : index < expected.Count ? expected[index] : throw Bad();
                if (match != null && (match.Name != name || match.Directory != (kind == Folder))) throw Bad();
                string? target = stage == null ? null : Path.Combine(stage, name.Replace('/', Path.DirectorySeparatorChar));
                if (target != null) PathRules.NoLinks(Path.GetDirectoryName(target)!);
                if (kind == Folder)
                {
                    if (target != null)
                    {
                        Directory.CreateDirectory(target);
                        restored!.Add(new Entry(target, name, true, 0));
                    }
                    continue;
                }
                long size = reader.ReadInt64();
                if (size < 0 || size > ArchivePolicy.FormatFileLimit || size > streamLength || (match != null && size != match.Length)) throw Bad();
                used = checked(used + 8 + size);
                if (used > ArchivePolicy.MaxPayload) throw Bad();
                using var output = target == null ? null : new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1);
                byte[] hash = Copy(plain, output ?? Stream.Null, size, buffer, token, _ =>
                    progress?.Report(new(stage == null ? verificationPhase : "Restoring", file.Position, streamLength)));
                output?.Flush(true);
                if (target != null) restored!.Add(new Entry(target, name, false, size) { Digest = hash });
                if (match != null && !hash.SequenceEqual(match.Digest!)) throw Bad();
            }
            if (known.Count == 0 || (expected != null && known.Count != expected.Count)) throw Bad();
            for (long left = ArchivePolicy.PaddedLength(used) - used; left > 0; left -= buffer.Length)
            {
                token.ThrowIfCancellationRequested();
                int count = (int)Math.Min(left, buffer.Length);
                plain.ReadExactly(buffer.AsSpan(0, count));
                if (buffer.AsSpan(0, count).ContainsAnyExcept((byte)0)) throw Bad();
            }
            if (plain.ReadByte() != -1) throw Bad();
            token.ThrowIfCancellationRequested();
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    // Reopen flushed files and compare their bytes with the authenticated stream before publication.
    private static void CheckRestoredTree(string stage, List<Entry> restored, IProgress<Status>? progress,
        CancellationToken token)
    {
        long total = restored.Sum(entry => entry.Length);
        long done = 0;
        progress?.Report(new("CheckingRestore", 0, total));
        token.ThrowIfCancellationRequested();
        Recovery.CheckPrivateStage(stage);
        int count = 0;
        void CountChildren(string parent)
        {
            foreach (string child in Directory.EnumerateFileSystemEntries(parent))
            {
                token.ThrowIfCancellationRequested();
                if (++count > restored.Count) throw new IOException("Unexpected file in recovery folder.");
            }
        }
        CountChildren(stage);
        byte[] buffer = new byte[BufferSize];
        try
        {
            foreach (var entry in restored)
            {
                token.ThrowIfCancellationRequested();
                PathRules.NoLinks(entry.Path);
                if (entry.Directory)
                {
                    CountChildren(entry.Path);
                    continue;
                }
                using var input = new FileStream(entry.Path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
                if (input.Length != entry.Length) throw new IOException("Restored file length changed.");
                byte[] digest = Copy(input, Stream.Null, entry.Length, buffer, token, n =>
                    progress?.Report(new("CheckingRestore", done += n, total)));
                if (!digest.SequenceEqual(entry.Digest!))
                    throw new IOException("Restored bytes do not match the archive.");
            }
            if (count != restored.Count) throw new IOException("Recovery folder contents changed.");
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    static InvalidDataException Bad() => new("Invalid or incomplete archive.");
    static byte[] Copy(Stream input, Stream output, long remaining, byte[] buffer, CancellationToken token, Action<int> advance)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (n == 0) throw new EndOfStreamException();
            output.Write(buffer, 0, n);
            hash.AppendData(buffer, 0, n);
            remaining -= n;
            advance(n);
        }
        return hash.GetHashAndReset();
    }

    // The crypto stream owns its wrapper. The caller retains the file for flush/verification.
    sealed class BorrowedStream(Stream file) : Stream
    {
        public override bool CanRead => file.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => file.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => file.Flush();
        public override int Read(byte[] buffer, int offset, int count) => file.Read(buffer,offset,count);
        public override void Write(byte[] buffer,int offset,int count) => file.Write(buffer,offset,count);
        public override long Seek(long offset,SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
