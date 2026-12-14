using AnyHide.Core;
using System.Runtime.Versioning;

internal static class MetadataTests
{
    [SupportedOSPlatform("windows")]
    internal static void Run(string root, string password, Action<bool, string> check)
    {
        string parent = Directory.CreateDirectory(Path.Combine(root, "metadata")).FullName;
        string regular = Path.Combine(parent, "regular.txt");
        string permissions = Path.Combine(parent, "custom-acl.txt");
        string streams = Path.Combine(parent, "streams.txt");
        string timestamp = Path.Combine(parent, "timestamp.txt");
        string attributes = Path.Combine(parent, "attributes.txt");
        string lateStream = Path.Combine(parent, "late-stream.txt");
        foreach (string file in new[] { regular, permissions, streams, timestamp, attributes, lateStream })
            File.WriteAllText(file, "example");

        var info = new FileInfo(permissions);
        var rules = info.GetAccessControl();
        rules.SetAccessRuleProtection(true, true);
        info.SetAccessControl(rules);
        File.WriteAllText(streams + ":note", "preserve this extra stream");
        var newTime = new DateTime(2020, 3, 5, 6, 7, 8, DateTimeKind.Utc);
        bool updated = false;
        string archive = Path.Combine(root, "metadata.Anyxh");
        var result = Archive.Create([parent], archive, password, remove: true, progress: new Inline(status =>
        {
            if (updated || status.Phase != "Verifying") return;
            updated = true;
            File.SetLastWriteTimeUtc(timestamp, newTime);
            File.SetAttributes(attributes, File.GetAttributes(attributes) | FileAttributes.Hidden);
            File.WriteAllText(lateStream + ":note", "added after encryption");
        }));
        bool Kept(string file, string reason) =>
            File.Exists(file) && result.RemovalReport.Contains($"Kept: {file} — {reason}");
        check(updated && !File.Exists(regular) && result.RemovalReport.Count == 6,
            "AH-07 verified removal keeps independent results for a mixed directory");
        check(Kept(permissions, VerifiedRemoval.CustomPermissions) && info.GetAccessControl().AreAccessRulesProtected,
            "AH-07 source with custom permissions retained");
        check(Kept(streams, VerifiedRemoval.ExtraStreams) && File.ReadAllText(streams + ":note") == "preserve this extra stream",
            "AH-07 source with alternate NTFS stream retained intact");
        check(Kept(timestamp, VerifiedRemoval.ChangedMetadata) && File.GetLastWriteTimeUtc(timestamp) == newTime,
            "AH-07 keep original when only modification time changes");
        check(Kept(attributes, VerifiedRemoval.ChangedMetadata), "AH-07 keep original when only file attributes change");
        check(File.Exists(lateStream) && File.ReadAllText(lateStream + ":note") == "added after encryption",
            "AH-07 keep original when a stream is added during verification");
        string destination = Path.Combine(root, "metadata-restored");
        Archive.RestoreCore(archive, destination, password, path => path, _ => new(1,1,0), RestorePolicy.Secure, _ => false);
        var files = Directory.GetFiles(destination, "*", SearchOption.AllDirectories);
        check(files.Length == 6 && files.All(file => File.ReadAllText(file) == "example"),
            "AH-07 all six primary file contents round-trip despite selective retention");
    }
}
