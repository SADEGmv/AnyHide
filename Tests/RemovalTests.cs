using AnyHide.Core;
using System.Security.Cryptography;
using System.Runtime.Versioning;

[SupportedOSPlatform("windows")]
internal static class RemovalTests
{
    internal static void Run(string root, string password, Action<bool, string> check)
    {
        string parent = Directory.CreateDirectory(Path.Combine(root, "removal-tests")).FullName;
        string source = Path.Combine(parent, "input.bin");
        byte[] original = RandomNumberGenerator.GetBytes(143512);
        File.WriteAllBytes(source, original);
        foreach (string phase in new[] { "Encrypting", "Finalizing", "Verifying", "Publishing", "CheckingFinal", "Removing" })
        {
            string path = Path.Combine(parent, phase + ".Anyxh");
            using var cancel = new CancellationTokenSource();
            bool afterPublish = phase is "CheckingFinal" or "Removing";
            try
            {
                var result = Archive.Create([source], path, password, true, new Inline(s =>
                {
                    if (s.Phase == phase) cancel.Cancel();
                }), cancel.Token);
                if (!afterPublish || !result.RemovalReport.Single().StartsWith("Kept (cancelled): "))
                    throw new Exception("Unexpected cancellation result");
                Archive.Verify(path, password);
            }
            catch (OperationCanceledException) when (!afterPublish && cancel.IsCancellationRequested) { }
            check(cancel.IsCancellationRequested && File.Exists(path) == afterPublish &&
                File.ReadAllBytes(source).SequenceEqual(original) && !Directory.EnumerateFiles(parent, "*.part").Any()
                && Recovery.Pending().Count == 0, "source intact when cancelling at " + phase);
        }

        string damaged = Path.Combine(parent, "simulated-storage-failure.Anyxh");
        bool injected = false;
        try
        {
            Archive.Create([source], damaged, password, true, new Inline(s =>
            {
                if (s.Phase != "CheckingFinal" || injected) return;
                using var output = File.OpenWrite(damaged);
                output.SetLength(output.Length - 1);
                injected = true;
            }));
            throw new Exception("Expected failed recheck");
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or InvalidDataException)
        {
            check(injected && File.ReadAllBytes(source).SequenceEqual(original),
                "failed readback of published archive retains original");
        }

        string other = Path.Combine(parent, "second.bin");
        File.WriteAllBytes(other, original);
        string batch = Path.Combine(parent, "batch.Anyxh");
        using var stop = new CancellationTokenSource();
        var partial = Archive.Create([source, other], batch, password, true, new Inline(s =>
        {
            if (s.Phase == "Removing" && s.Done == 1) stop.Cancel();
        }), stop.Token);
        string recovered = Path.Combine(parent, "recovered");
        Archive.RestoreCore(batch, recovered, password, p => p, _ => new(1,1,0), RestorePolicy.Secure, _ => false);
        check(stop.IsCancellationRequested && partial.RemovalReport[0].StartsWith("Deleted: ") &&
            partial.RemovalReport[1].StartsWith("Kept (cancelled): ") && File.Exists(source) != File.Exists(other)
            && new[] {source, other}.All(p => File.ReadAllBytes(Path.Combine(recovered, Path.GetFileName(p))).SequenceEqual(original)),
            "cancelling between deletions keeps remaining sources and both originals restore");
    }
}
