using System.Diagnostics;
using System.Security.Cryptography;
using AnyHide.Core;

internal static class JournalTests
{
    internal static async Task Run(string root, Action<bool, string> check)
    {
        string parent = Directory.CreateDirectory(Path.Combine(root, "journal-cases")).FullName;
        string bound = RestoreDestination.Resolve(Path.Combine(parent, "archive.Anyxh"));
        string directory = Path.GetDirectoryName(bound)!;
        var item = Recovery.Begin(directory);
        string record = item.Lease.Name;
        item.Lease.Dispose();
        string marker = Path.Combine(item.Path, "test.txt");
        File.WriteAllText(marker, "fixture");
        byte[] intact = File.ReadAllBytes(record);
        byte[] changed = intact.ToArray();
        changed[30] ^= 1;
        foreach (byte[] incomplete in new byte[][] { [], intact[..12], intact[..^1], changed })
        {
            File.WriteAllBytes(record, incomplete);
            await Recovery.CleanInterruptedAsync([record]);
            check(File.Exists(record) && File.ReadAllText(marker) == "fixture",
                "damaged or truncated journal cannot authorize cleanup");
        }
        File.WriteAllBytes(record, intact);
        await Recovery.CleanInterruptedAsync([record]);
        check(!File.Exists(record) && !Directory.Exists(item.Path), "intact journal allows scoped cleanup");

        var old = Recovery.Begin(directory);
        old.Lease.Dispose();
        File.WriteAllText(old.Lease.Name, "AnyHide recovery 1\n" + old.Path);
        await Recovery.CleanInterruptedAsync([old.Lease.Name]);
        check(!Directory.Exists(old.Path) && !File.Exists(old.Lease.Name), "0.3.5 recovery record compatibility");

        string id = Guid.NewGuid().ToString("N");
        string partial = Path.Combine(directory, Recovery.ArchiveName(id));
        using (var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        using (var lease = Recovery.TrackArchive(id, partial, VerifiedRemoval.Capture(stream.SafeFileHandle).Identity))
            record = lease.Name;
        File.Move(partial, partial + ".held");
        File.WriteAllText(partial, "different");
        await Recovery.CleanInterruptedAsync([record]);
        check(File.Exists(record) && File.ReadAllText(partial) == "different", "replacement at prior partial path retained");
        File.Move(partial, partial + ".other");
        File.Move(partial + ".held", partial);
        await Recovery.CleanInterruptedAsync([record]);
        check(!File.Exists(record) && !File.Exists(partial), "matching partial removed after retry");

        string input = Path.Combine(parent, "synthetic.bin");
        byte[] original = RandomNumberGenerator.GetBytes(2 * 1024 * 1024 + 19);
        File.WriteAllBytes(input, original);
        string output = Path.Combine(parent, "archive.Anyxh");
        foreach (string phase in new[] { "Encrypting", "Verifying", "Publishing" })
        {
            var start = TestProcess.StartInfo("--interrupt-child", input, output, Recovery.Journal, phase);
            using var child = Process.Start(start)!;
            try
            {
                string? ready = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25));
                if (ready != "STAGING") throw new Exception("Test child never reached " + phase);
                record = Recovery.Pending().Single();
                await Recovery.CleanInterruptedAsync([record]);
                check(File.Exists(record) && Directory.EnumerateFiles(parent, "*.part").Count() == 1 &&
                    !File.Exists(output), "active archive lease protects staging during " + phase);
            }
            finally
            {
                if (!child.HasExited) child.Kill();
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            await Recovery.CleanInterruptedAsync([record]);
            check(!File.Exists(output) && !File.Exists(record) && !Directory.EnumerateFiles(parent, "*.part").Any()
                && File.ReadAllBytes(input).SequenceEqual(original), "forced stop and restart during " + phase);
        }
    }
}
