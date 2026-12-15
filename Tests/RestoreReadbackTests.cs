using AnyHide.Core;

internal static class RestoreReadbackTests
{
    internal static void Run(string root, string archive, string password, Action<bool, string> check)
    {
        string parent = Directory.CreateDirectory(Path.Combine(root, "restore-failures")).FullName;
        string final = Path.Combine(parent, "restored");
        byte[] before = File.ReadAllBytes(archive);
        foreach (var scenario in new[] { "changed bytes", "missing output", "destination moved",
            "cancel readback", "cancel publication", "consent declined", "destination exists" })
        {
            using var cancel = new CancellationTokenSource();
            bool injected = false;
            string Resolve(string path)
            {
                if (injected && scenario == "destination moved") return path + "-other";
                return path;
            }
            VolumeProtection Probe(string _)
            {
                if (scenario != "consent declined") return new(1, 1, 0);
                injected = true;
                throw new RestoreBlockedException(RestoreBlock.ConsentDenied);
            }
            void Progress(Status status)
            {
                if (injected) return;
                if (status.Phase == "Publishing")
                {
                    if (scenario == "cancel publication") cancel.Cancel();
                    else if (scenario == "destination exists")
                    {
                        Directory.CreateDirectory(final);
                        File.WriteAllText(Path.Combine(final, "existing.txt"), "preserve");
                    }
                    else return;
                    injected = true;
                }
                if (status.Phase != "CheckingRestore" || status.Done != 0) return;
                string path = Path.Combine(Directory.GetDirectories(parent, ".anyhide-restore-*").Single(), "note.txt");
                switch (scenario)
                {
                    case "changed bytes": File.WriteAllText(path, "modified"); break;
                    case "missing output": File.Delete(path); break;
                    case "cancel readback": cancel.Cancel(); break;
                    case "destination moved": break;
                    default: return;
                }
                injected = true;
            }
            try
            {
                Archive.RestoreCore(archive, final, password, Resolve, Probe, RestorePolicy.Secure,
                    _ => false, new Inline(Progress), cancel.Token);
                throw new Exception("Unexpected restore in " + scenario);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                bool expected = scenario switch
                {
                    "consent declined" => ex is RestoreBlockedException { Reason: RestoreBlock.ConsentDenied },
                    "destination moved" => ex is RestoreBlockedException { Reason: RestoreBlock.Unknown },
                    "cancel readback" or "cancel publication" => ex is OperationCanceledException,
                    _ => ex is IOException
                };
                bool safe = scenario == "destination exists"
                    ? File.ReadAllText(Path.Combine(final, "existing.txt")) == "preserve" &&
                      Directory.GetFileSystemEntries(final).Length == 1
                    : !Directory.Exists(final);
                check(injected && expected && safe && Recovery.Pending().Count == 0 &&
                    !Directory.EnumerateDirectories(parent, ".anyhide-restore-*").Any() &&
                    File.ReadAllBytes(archive).SequenceEqual(before), "restore retained archive and protected destination: " + scenario);
            }
        }
    }
}
