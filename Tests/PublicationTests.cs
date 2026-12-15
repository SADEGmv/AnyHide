using System.Security.Cryptography;
using AnyHide.Core;

internal static class PublicationTests
{
    internal static async Task Run(string root, string password, Action<bool, string> check)
    {
        string parent = Directory.CreateDirectory(Path.Combine(root, "parallel")).FullName;
        string folder = Path.Combine(parent, "پوشه");
        string relative = Path.Combine(new string('f', 102), new string('b', 108), "آزمایش 🌱.bin");
        string input = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        byte[] bytes = RandomNumberGenerator.GetBytes(173819);
        File.WriteAllBytes(input, bytes);
        string archive = Path.Combine(parent, "shared.Anyxh");
        string output = Path.Combine(parent, "shared-restored");
        await Race(p => Archive.Create([folder], archive, password, progress: p), "create", check);
        Archive.Verify(archive, password);
        await Race(p => Archive.RestoreCore(archive, output, password, x => x, _ => new(1,1,0),
            RestorePolicy.Secure, _ => false, p), "restore", check);
        check(File.ReadAllBytes(Path.Combine(output, Path.GetFileName(folder), relative)).SequenceEqual(bytes)
            && File.ReadAllBytes(input).SequenceEqual(bytes) && Recovery.Pending().Count == 0
            && !Directory.EnumerateFileSystemEntries(parent, ".anyhide-*").Any(),
            "parallel operations retain long Unicode path and exact bytes with no abandoned staging");
    }

    private static async Task Race(Action<IProgress<Status>> job, string name, Action<bool,string> check)
    {
        using var barrier = new Barrier(2);
        bool Attempt()
        {
            bool reached = false;
            try
            {
                job(new Inline(status =>
                {
                    if (status.Phase != "Publishing") return;
                    if (!barrier.SignalAndWait(TimeSpan.FromSeconds(30))) throw new TimeoutException(name);
                    reached = true;
                }));
                return true;
            }
            catch (IOException) when (reached) { return false; }
        }
        bool[] results = await Task.WhenAll(Task.Run(Attempt), Task.Run(Attempt));
        check(results.Count(success => success) == 1, "simultaneous " + name + " publishes exactly once");
    }
}
