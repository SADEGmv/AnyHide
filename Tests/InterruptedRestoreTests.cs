using System.Diagnostics;
using System.Reflection;
using AnyHide.Core;

internal static class InterruptedRestoreTests
{
    internal const string FixturePassword = "دریا پنجره آبی فردا";

    internal static void Child(string archive, string final)
    {
        Archive.Restore(archive, final, FixturePassword, progress: new Inline(_ =>
        {
            Console.WriteLine("STAGING");
            Console.Out.Flush();
            Thread.Sleep(TimeSpan.FromSeconds(45));
        }));
    }

    internal static async Task Run(string root, string archive, Action<bool, string> check)
    {
        if (!OperatingSystem.IsWindows()) return;
        var parent = Directory.CreateDirectory(Path.Combine(root, "interrupt")).FullName;
        string final = Path.Combine(parent, "result");
        if (!LocalStorage.IsInternal(RestoreDestination.Resolve(final)))
        {
            Console.WriteLine("SKIP forced-stop integration requires an internal Windows test disk");
            return;
        }
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--interrupt-child");
        start.ArgumentList.Add(archive);
        start.ArgumentList.Add(final);
        using var child = Process.Start(start)!;
        string? record = null;
        try
        {
            try
            {
                string? line = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
                if (line != "STAGING") throw new Exception("Test child never reached staging");
                string stage = Directory.GetDirectories(parent, ".anyhide-restore-*").Single();
                string id = Path.GetFileName(stage)[".anyhide-restore-".Length..];
                record = Recovery.Pending().Single(path => Path.GetFileName(path) == id);
                try { Recovery.CleanRecord(record, automatic: true); throw new Exception("Active staging was removed"); }
                catch (IOException) { }
                check(Directory.Exists(stage) && !Directory.Exists(final), "AH-04 active recovery locked and unpublished");
            }
            finally
            {
                if (!child.HasExited) child.Kill();
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            }
            await Recovery.CleanInterruptedAsync([record!]);
            check(!File.Exists(record) && !Directory.EnumerateFileSystemEntries(parent).Any(),
                "AH-04 forced termination leaves no published files and restart cleanup removes staging");
            Archive.Restore(archive, final, FixturePassword);
            check(Directory.Exists(final), "AH-04 restore can be retried after cleanup");
            string offline = Directory.CreateDirectory(Path.Combine(root, "offline-parent")).FullName;
            string bound = RestoreDestination.Resolve(Path.Combine(offline, "result"));
            var empty = Recovery.Begin(Path.GetDirectoryName(bound)!);
            record = empty.Lease.Name;
            empty.Lease.Dispose();
            Directory.Delete(empty.Path);
            Directory.Delete(offline);
            try
            {
                try { Recovery.CleanRecord(record, automatic: true); throw new Exception("Unavailable parent accepted"); }
                catch (IOException) { }
                check(File.Exists(record), "AH-04 unavailable destination keeps its cleanup record");
            }
            finally { Directory.CreateDirectory(offline); }
            Recovery.CleanRecord(record, automatic: true);
            var busy = Recovery.Begin(Path.GetDirectoryName(bound)!);
            record = busy.Lease.Name;
            Task retry;
            using (busy.Lease)
            {
                retry = Recovery.CleanInterruptedAsync([record]);
                check(!retry.IsCompleted && Directory.Exists(busy.Path), "AH-04 locked journal is deferred");
            }
            await retry;
            check(!File.Exists(record) && !Directory.Exists(busy.Path), "AH-04 retry cleans released journal without another launch");
            var legacy = Recovery.Begin(Path.GetDirectoryName(bound)!);
            record = legacy.Lease.Name;
            legacy.Lease.Dispose();
            File.WriteAllText(record, legacy.Path);
            await Recovery.CleanInterruptedAsync([record]);
            check(File.Exists(record) && Directory.Exists(legacy.Path), "AH-04 prior unmarked recovery requests manual cleanup");
            Recovery.Clean(record);
            check(!File.Exists(record) && !Directory.Exists(legacy.Path), "AH-04 prior recovery format remains cleanable");
        }
        finally { if (record != null && File.Exists(record)) Recovery.Clean(record); }
    }
}
