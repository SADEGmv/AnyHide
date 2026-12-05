using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AnyHide.Core;

public static class Recovery
{
    static string Journal => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnyHide", "Recovery");
    const string Prefix = ".anyhide-restore-";

    internal static (string Path, FileStream Lease) Begin(string parent)
    {
        PathRules.NoLinks(parent);
        string id = Guid.NewGuid().ToString("N");
        string path = Path.Combine(parent, Prefix + id);
        Directory.CreateDirectory(Journal);
        string record = Path.Combine(Journal, id);
        var lease = new FileStream(record, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        bool recorded = false;
        try
        {
            lease.Write(PathRules.Utf8.GetBytes(path));
            lease.Flush(true);
            recorded = true;
            if (OperatingSystem.IsWindows()) CreateWindows(path);
            else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return (path, lease);
        }
        catch
        {
            lease.Dispose();
            if (!recorded) Forget(record);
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
        if (!FileSystemAclExtensions.GetAccessControl(new DirectoryInfo(path)).AreAccessRulesProtected)
            throw new IOException("Choose a destination that supports private folder permissions.");
    }

    public static IReadOnlyList<string> Pending()
    {
        if (!Directory.Exists(Journal)) return [];
        return Directory.GetFiles(Journal).Where(p => Guid.TryParseExact(Path.GetFileName(p), "N", out _)).ToArray();
    }

    public static string Clean(string record)
    {
        if (!Guid.TryParseExact(Path.GetFileName(record), "N", out _) ||
            Path.GetDirectoryName(Path.GetFullPath(record)) != Journal) throw new IOException("Unknown recovery record.");
        using (var lease = new FileStream(record, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (lease.Length > 32768) throw new IOException("Invalid recovery record.");
            using var reader = new StreamReader(lease, PathRules.Utf8);
            string path = reader.ReadToEnd();
            if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path) != Prefix + Path.GetFileName(record))
                throw new IOException("Invalid recovery location.");
            // Keep the journal when an external drive or its parent is unavailable.
            PathRules.NoLinks(Path.GetDirectoryName(path)!);
            if (Directory.Exists(path)) { PathRules.NoLinks(path); Directory.Delete(path, true); }
        }
        File.Delete(record);
        return "Temporary recovery data removed.";
    }
}
