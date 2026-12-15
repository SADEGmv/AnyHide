using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;

namespace AnyHide.Core;

public static class Recovery
{
    // The test executable binds its own process to a disposable journal before starting any work.
    internal static string Journal { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnyHide", "Recovery");
    const string Prefix = ".anyhide-restore-";
    const string LegacyHeader = "AnyHide recovery 1\n";
    const string Header = "AnyHide recovery 2\n";
    const int MaxRecordBytes = 4 * 32768 + 256;

    internal static (string Path, FileStream Lease) Begin(string parent)
    {
        PathRules.NoLinks(parent);
        string id = Guid.NewGuid().ToString("N");
        string path = Path.Combine(parent, Prefix + id);
        var lease = WriteRecord(id, "directory", path);
        try
        {
            if (OperatingSystem.IsWindows()) CreateWindows(path);
            else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return (path, lease);
        }
        catch
        {
            lease.Dispose();
            // Cleanup can be retried if the volume disappeared after creation.
            if (Directory.Exists(parent) && !Directory.Exists(path)) Forget(lease.Name);
            throw;
        }
    }

    internal static string ArchiveName(string id) => ".anyhide-" + id + ".part";

    internal static FileStream TrackArchive(string id, string path, FileIdentity identity)
        => WriteRecord(id, identity.Stamp, path);

    private static FileStream WriteRecord(string id, string kind, string path)
    {
        byte[] body = PathRules.Utf8.GetBytes(kind + "\n" + path);
        string checksum = Convert.ToHexString(SHA256.HashData(body));
        Directory.CreateDirectory(Journal);
        PathRules.NoLinks(Journal);
        string record = Path.Combine(Journal, id);
        var lease = new FileStream(record, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            lease.Write(PathRules.Utf8.GetBytes(Header + checksum + "\n"));
            lease.Write(body);
            lease.Flush(true);
            return lease;
        }
        catch
        {
            lease.Dispose();
            Forget(record);
            throw;
        }
    }

    internal static void Forget(string record)
    {
        try { File.Delete(record); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [SupportedOSPlatform("windows")]
    static void CreateWindows(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        FileSystemAclExtensions.Create(new DirectoryInfo(path), acl);
        if (!IsPrivateWindows(path, identity.User!))
            throw new IOException("Choose a destination that supports private folder permissions.");
    }

    [SupportedOSPlatform("windows")]
    static bool IsPrivateWindows(string path, SecurityIdentifier user)
    {
        var acl = FileSystemAclExtensions.GetAccessControl(new DirectoryInfo(path));
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier));
        return acl.AreAccessRulesProtected && rules.Count == 1 &&
            rules[0] is FileSystemAccessRule rule && rule.IdentityReference.Equals(user) &&
            rule.AccessControlType == AccessControlType.Allow &&
            (rule.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl &&
            rule.InheritanceFlags == (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
    }

    internal static void CheckPrivateStage(string stage)
    {
        PathRules.NoLinks(stage);
        if (!OperatingSystem.IsWindows()) return;
        using var identity = WindowsIdentity.GetCurrent();
        if (!IsPrivateWindows(stage, identity.User!)) throw new IOException("Recovery folder permissions changed.");
    }

    public static IReadOnlyList<string> Pending()
    {
        if (!Directory.Exists(Journal)) return [];
        return Directory.GetFiles(Journal).Where(p => Guid.TryParseExact(Path.GetFileName(p), "N", out _)).ToArray();
    }

    public static string Clean(string record)
    {
        CleanRecord(record, automatic: false);
        return "Temporary operation data removed.";
    }

    internal static async Task CleanInterruptedAsync(IEnumerable<string>? records = null)
    {
        if (!OperatingSystem.IsWindows()) return;
        IEnumerable<string> pending;
        try { pending = records ?? Pending(); }
        catch (Exception ex) when (IsCleanupError(ex)) { return; }
        // A terminated process can still own file handles briefly. Retry sharing
        // violations as a batch, and leave genuinely busy journals for later.
        for (int attempt = 0; ; attempt++)
        {
            var busy = new List<string>();
            foreach (string record in pending)
            {
                try { CleanRecord(record, automatic: true); }
                catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { busy.Add(record); }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 32 or 33) { busy.Add(record); }
                catch (Exception ex) when (IsCleanupError(ex)) { /* Keep unavailable records for a later retry. */ }
            }
            if (busy.Count == 0 || attempt == 5) return;
            pending = busy;
            await Task.Delay(50 << attempt).ConfigureAwait(false);
        }
    }

    private static bool IsCleanupError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or
            System.ComponentModel.Win32Exception or System.Security.SecurityException;

    private static (string Path, string? Stamp, bool Marked) ReadRecord(FileStream lease)
    {
        if (lease.Length is 0 or > MaxRecordBytes) throw InvalidRecord();
        var bytes = new byte[(int)lease.Length];
        lease.ReadExactly(bytes);
        string text;
        try { text = PathRules.Utf8.GetString(bytes); }
        catch (System.Text.DecoderFallbackException) { throw InvalidRecord(); }

        if (text.StartsWith(Header, StringComparison.Ordinal))
        {
            int newline = Header.Length + 64;
            if (text.Length <= newline || text[newline] != '\n') throw InvalidRecord();
            string checksum = Convert.ToHexString(SHA256.HashData(bytes.AsSpan(newline + 1)));
            if (!text.AsSpan(Header.Length, 64).SequenceEqual(checksum)) throw InvalidRecord();
            int end = text.IndexOf('\n', newline + 1);
            if (end < 0) throw InvalidRecord();
            string kind = text[(newline + 1)..end];
            return (text[(end + 1)..], kind == "directory" ? null : kind, true);
        }
        if (text.StartsWith(LegacyHeader, StringComparison.Ordinal))
            return (text[LegacyHeader.Length..], null, true);
        if (!Path.IsPathFullyQualified(text)) throw InvalidRecord();
        return (text, null, false);
    }

    private static IOException InvalidRecord() => new("Incomplete or damaged recovery record. No files were removed.");

    internal static void CleanRecord(string record, bool automatic)
    {
        if (!Guid.TryParseExact(Path.GetFileName(record), "N", out _) ||
            Path.GetDirectoryName(Path.GetFullPath(record)) != Journal) throw new IOException("Unknown recovery record.");
        PathRules.NoLinks(record);
        using (var lease = new FileStream(record, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var (path, stamp, marked) = ReadRecord(lease);
            // Legacy journals stay available for manual cleanup. Automatic cleanup
            // only accepts a current journal bound to a local volume GUID.
            if (automatic && (!marked || !OperatingSystem.IsWindows() ||
                !RestoreDestination.IsVolumePath(path))) return;
            string id = Path.GetFileName(record);
            string expected = stamp == null ? Prefix + id : ArchiveName(id);
            if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path) != expected)
                throw new IOException("Invalid recovery location.");
            // Keep the journal when an external drive or its parent is unavailable.
            string parent = Path.GetDirectoryName(path)!;
            PathRules.NoLinks(parent);
            FileAttributes? attributes = null;
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) { PathRules.NoLinks(parent); }
            if (attributes.HasValue && stamp != null)
            {
                if (!OperatingSystem.IsWindows() || !RestoreDestination.IsVolumePath(path) ||
                    (attributes.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw InvalidRecord();
                VerifiedRemoval.DiscardPartial(path, stamp);
            }
            else if (attributes.HasValue)
            {
                if ((attributes.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new IOException("Invalid recovery directory.");
                if (OperatingSystem.IsWindows())
                {
                    using var identity = WindowsIdentity.GetCurrent();
                    if (!IsPrivateWindows(path, identity.User!)) throw new IOException("Recovery folder permissions changed.");
                }
                Directory.Delete(path, true);
            }
        }
        File.Delete(record);
    }
}
