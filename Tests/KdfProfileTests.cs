using System.Security.Cryptography;
using System.Diagnostics;
using AnyHide.Core;

internal static class KdfProfileTests
{
    internal static async Task RunLimitedHeap(Action<bool,string> check)
    {
        var start = TestProcess.StartInfo("--limited-heap");
        start.Environment["DOTNET_GCHeapHardLimit"] = "0x0C000000"; // 192 MiB, child process only
        using var child = Process.Start(start)!;
        try
        {
            string result = await child.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(60));
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            check(child.ExitCode == 0 && result.Trim() == "RECOVERED",
                "192 MiB heap refuses high-memory create, verify and restore without residue, then reads standard archives");
        }
        finally { if (!child.HasExited) child.Kill(); }
    }

    internal static async Task LimitedHeap()
    {
        if (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes > 192L << 20)
            throw new Exception("Test heap limit was not applied");
        string root = Directory.CreateTempSubdirectory("anyhide-memory-").FullName;
        Recovery.Journal = Path.Combine(root, "journal");
        string source = Path.Combine(root, "input");
        string high = Path.Combine(AppContext.BaseDirectory, "Vectors", "valid-high.Anyxh");
        string normal = Path.Combine(AppContext.BaseDirectory, "Vectors", "valid.Anyxh");
        byte[] before = File.ReadAllBytes(high);
        void Refuse(Action job)
        {
            try { job(); throw new Exception("Expected a resource error"); }
            catch (ArchiveMemoryException) { }
            if (!File.ReadAllBytes(high).SequenceEqual(before) || File.ReadAllText(source) != "original" ||
                Directory.EnumerateFileSystemEntries(root).Any(p => p != source && p != Recovery.Journal) ||
                Recovery.Pending().Count != 0) throw new Exception("Memory failure changed files");
        }
        try
        {
            File.WriteAllText(source, "original");
            Refuse(() => Archive.Create([source], Path.Combine(root, "out.Anyxh"), "river gentle lily garden",
                ArchiveKdfProfile.HighMemory, remove: OperatingSystem.IsWindows()));
            Refuse(() => Archive.Verify(high, "fixture"));
            Refuse(() => Archive.RestoreCore(high, Path.Combine(root, "out"), "fixture",
                p => p, _ => new(1,1,0), RestorePolicy.Secure, _ => false));
            await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => Archive.Verify(normal, "fixture"))));
            Console.WriteLine("RECOVERED");
        }
        finally { Directory.Delete(root, true); }
    }

    internal static void Run(string root, string source, string password, Action<bool,string> check)
    {
        string path = Path.Combine(root, "high-memory.Anyxh");
        Archive.Create([source], path, password, ArchiveKdfProfile.HighMemory);
        var bytes = File.ReadAllBytes(path);
        check(bytes[6] == 2 && Archive.Recognizes(path), "AH-06 high-memory archive records its profile");
        Archive.Verify(path, password);
        string destination = Path.Combine(root, "high-memory-restore");
        Archive.RestoreCore(path, destination, password, p => p, _ => new(1,1,0), RestorePolicy.Secure, _ => false);
        check(File.ReadAllBytes(Path.Combine(destination, Path.GetFileName(source))).SequenceEqual(File.ReadAllBytes(source)),
            "AH-06 high-memory archive restores original bytes without manual profile selection");
        bytes[6] = 1;
        File.WriteAllBytes(path, bytes);
        try { Archive.Verify(path, password); throw new Exception("Profile modification accepted"); }
        catch (CryptographicException) { check(true, "AH-06 profile downgrade fails authentication"); }
        foreach (var (suite, flag) in new (byte,byte)[] {(0,0), (3,0), (255,0), (2,1)})
        {
            bytes[6] = suite;
            bytes[7] = flag;
            File.WriteAllBytes(path, bytes);
            check(!Archive.Recognizes(path), "AH-06 rejects unsupported suite/flags during header recognition");
            // Deliberately empty password: a recognized suite would reach password processing.
            try { Archive.Verify(path, ""); throw new Exception("Invalid suite reached KDF"); }
            catch (InvalidDataException) { check(true, "AH-06 invalid suite/flags refused before KDF"); }
        }
    }
}
