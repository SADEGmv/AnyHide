using AnyHide.Core;
using Bus = AnyHide.Core.LocalStorage.StorageBus;

internal static class RestoreDestinationTests
{
    internal static void Run(string root, string archive, string password, Action<bool, string> check)
    {
        check(LocalStorage.IsInternal(DriveType.Fixed, Bus.Nvme, false, false)
            && LocalStorage.IsInternal(DriveType.Fixed, Bus.Sata, false, false), "internal NVMe and SATA");
        check(!LocalStorage.IsInternal(DriveType.Fixed, Bus.Usb, false, false), "fixed USB is still external");
        check(!LocalStorage.IsInternal(DriveType.Removable, Bus.Sata, false, false)
            && !LocalStorage.IsInternal(DriveType.Fixed, Bus.Sata, true, false)
            && !LocalStorage.IsInternal(DriveType.Fixed, Bus.Sata, false, true)
            && !LocalStorage.IsInternal(DriveType.Fixed, 0, false, false)
            && !LocalStorage.IsInternal(DriveType.Network, Bus.Nvme, false, false),
            "removable, hotplug, unknown and network devices have no internal exception");
        string local = Path.Combine(root, "local-standard");
        Archive.RestoreCore(archive, local, password, path => path,
            _ => throw new Exception("Unexpected BitLocker query"), RestorePolicy.Standard, _ => true);
        check(File.ReadAllText(Path.Combine(local, "note.txt")) == "original",
            "standard restore on internal disk never queries BitLocker");

        string parent = Directory.CreateDirectory(Path.Combine(root, "blocked")).FullName;
        string target = Path.Combine(parent, "restore");
        using var watcher = new FileSystemWatcher(parent);
        using var drained = new ManualResetEventSlim();
        int creations = 0;
        watcher.Created += (_, e) =>
        {
            if (e.Name == "sentinel") drained.Set();
            else Interlocked.Increment(ref creations);
        };
        watcher.Error += (_, _) => Interlocked.Increment(ref creations);
        watcher.EnableRaisingEvents = true;

        var cases = new (VolumeProtection Status, RestoreBlock Reason, string Name)[]
        {
            (new(0, 0, 0), RestoreBlock.Unencrypted, "unencrypted drive"),
            (new(1, 2, 0), RestoreBlock.Unknown, "unknown protection"),
            (new(1, 0, 0), RestoreBlock.Inactive, "suspended"),
            (new(1, 1, 1), RestoreBlock.Locked, "locked"),
            (new(2, 1, 0), RestoreBlock.Inactive, "encrypting"),
            (new(3, 1, 0), RestoreBlock.Inactive, "decrypting"),
            (new(4, 1, 0), RestoreBlock.Inactive, "paused"),
            (new(99, 1, 0), RestoreBlock.Unknown, "unknown conversion"),
            (new(1, 1, 2), RestoreBlock.Unknown, "unknown lock state")
        };
        foreach (var (policy, internalDrive) in new[] {
            (RestorePolicy.Standard, false), (RestorePolicy.Secure, false), (RestorePolicy.Secure, true) })
        {
            string label = $"{policy} {(internalDrive ? "internal" : "external")}";
            foreach (var test in cases)
            {
                try
                {
                    Archive.RestoreCore(archive, target, password, path => path, _ => test.Status, policy, _ => internalDrive);
                    throw new Exception("Unexpected restore on " + test.Name);
                }
                catch (RestoreBlockedException ex)
                {
                    check(ex.Reason == test.Reason, $"{label} blocked {test.Name}");
                }
            }
            try
            {
                Archive.RestoreCore(archive, target, password, path => path,
                    _ => throw new RestoreBlockedException(RestoreBlock.AccessDenied), policy, _ => internalDrive);
                throw new Exception("Restored without permission to query BitLocker");
            }
            catch (RestoreBlockedException ex)
            {
                check(ex.Reason == RestoreBlock.AccessDenied, $"{label} blocked inaccessible BitLocker provider");
            }
        }
        check(!Directory.EnumerateFileSystemEntries(parent).Any(), "blocked destination empty");
        // This test-only marker proves the watcher delivered preceding create events.
        File.WriteAllText(Path.Combine(parent, "sentinel"), "");
        check(drained.Wait(TimeSpan.FromSeconds(5)) && creations == 0,
            "no transient file or staging directory created on denied destinations");
        watcher.EnableRaisingEvents = false;
        using var cancel = new CancellationTokenSource();
        try
        {
            Archive.RestoreCore(archive, target, password, path => path, _ => new(1,1,0),
                RestorePolicy.Secure, _ => false, new Inline(_ => cancel.Cancel()), cancel.Token);
            throw new Exception("Restored despite cancellation");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            check(!Directory.EnumerateDirectories(parent).Any(), "AH-04 cancellation during output removes staging");
        }
        var storageFailure = StreamCleanupTests.DiskFull();
        string? pendingRecord = null;
        try
        {
            Archive.RestoreCore(archive, target, password, path => path, _ => new(1,1,0),
                RestorePolicy.Secure, _ => false, new Inline(_ =>
                {
                    string stage = Directory.EnumerateDirectories(parent, ".anyhide-restore-*").Single();
                    string id = Path.GetFileName(stage)[".anyhide-restore-".Length..];
                    pendingRecord = Recovery.Pending().Single(record => Path.GetFileName(record) == id);
                    throw storageFailure;
                }));
            throw new Exception("Restored despite I/O failure");
        }
        catch (IOException ex) when (ReferenceEquals(ex, storageFailure))
        {
            check(!Directory.EnumerateDirectories(parent).Any(), "AH-04 interrupted output removes staging and keeps the original error");
            check(pendingRecord != null && !File.Exists(pendingRecord),
                "AH-04 simulated disk full removes the interrupted restore journal");
        }
        int reads = 0;
        try
        {
            Archive.RestoreCore(archive, target, password, path => path,
                _ => ++reads == 1 ? new VolumeProtection(1, 1, 0) : new VolumeProtection(1, 0, 0),
                RestorePolicy.Standard, _ => false);
            throw new Exception("Published after protection changed");
        }
        catch (RestoreBlockedException ex)
        {
            check(reads == 2 && ex.Reason == RestoreBlock.Inactive && !Directory.Exists(target)
                && !Directory.EnumerateDirectories(parent).Any(), "protection change prevents publication and removes staging");
        }
        int probes = 0;
        try
        {
            Archive.RestoreCore(archive, target, password, path => path,
                _ => throw new Exception("Unexpected BitLocker query"), RestorePolicy.Standard, _ => ++probes == 1);
            throw new Exception("Published after internal drive classification changed");
        }
        catch (RestoreBlockedException)
        {
            check(probes == 2 && !Directory.EnumerateDirectories(parent).Any(), "lost internal status prevents publication");
        }
        Archive.RestoreCore(archive, target, password, path => path, _ => new VolumeProtection(1, 1, 0),
            RestorePolicy.Standard, _ => false);
        check(File.ReadAllText(Path.Combine(target, "note.txt")) == "original", "standard permits verified external storage");
        if (OperatingSystem.IsWindows())
        {
            string secure = Path.Combine(root, "local-secure");
            Archive.RestoreCore(archive, secure, password, RestoreDestination.Resolve, _ => new VolumeProtection(1, 1, 0),
                RestorePolicy.Secure, _ => throw new Exception("Secure restore cannot use the internal exception"));
            check(File.ReadAllText(Path.Combine(secure, "note.txt")) == "original",
                "secure verified-volume fixture through real Windows volume GUID, staging and publish");
            string normal = Path.Combine(root, "standard-windows");
            if (LocalStorage.IsInternal(RestoreDestination.Resolve(normal)))
            {
                Archive.Restore(archive, normal, password);
                check(File.ReadAllText(Path.Combine(normal, "note.txt")) == "original", "public default restore on internal Windows disk");
            }
            else Console.WriteLine("SKIP Windows temp drive not identified as internal");
        }
    }
}
