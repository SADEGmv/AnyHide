using AnyHide.Core;
using System.Security.Cryptography;

if (args is ["--limited-heap"])
{
    try { await KdfProfileTests.LimitedHeap(); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}

if (args is ["--interrupt-child", var input, var result, var journalPath, var phase])
{
    Recovery.Journal = journalPath;
    try { InterruptedRestoreTests.Child(input, result, phase); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}

string root = Directory.CreateTempSubdirectory("anyhide-test-").FullName;
Recovery.Journal = Path.Combine(root, "journal");
const string testPhrase = "amber winter paths 42";
const string removalPhrase = "lime canyon meadow 28";
int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); checks++; }
void Reject(Action action, string name)
{
    try { action(); }
    catch (Exception ex) when (ex is IOException or InvalidDataException or CryptographicException or OperationCanceledException)
    { Check(true, name); return; }
    throw new Exception("Unexpected success: " + name);
}
// Isolate archive-format tests from the host drive's BitLocker configuration.
string RestoreFixture(string archive, string destination, string password) =>
    Archive.RestoreCore(archive, destination, password, path => path, _ => new VolumeProtection(1, 1, 0),
        RestorePolicy.Secure, _ => false);
string P(string n) => Path.Combine(root,n);
byte[] Digest(string path) { using var f=File.OpenRead(path); return SHA256.HashData(f); }
try
{
    Check(typeof(Archive).Assembly.GetName().Version == typeof(Inline).Assembly.GetName().Version,
        "test executable and core use the same project version");
    var source = Directory.CreateDirectory(P("سفر")).FullName;
    Directory.CreateDirectory(Path.Combine(source, "empty"));
    File.WriteAllBytes(Path.Combine(source,"zero"), []);
    var video = Path.Combine(source,"movie.bin");
    int mib = args.Contains("--large") ? 1024 : 8;
    var block = RandomNumberGenerator.GetBytes(1 << 20);
    using (var f = File.Create(video))
    {
        for (int i=0;i<mib;i++) f.Write(block);
        f.WriteByte(42);
    }
    string archive = P("a.Anyxh");
    bool readBack = false;
    Archive.Create([source], archive, InterruptedRestoreTests.FixturePassword, progress: new Inline(s =>
    {
        if (s.Phase != "Verifying") return;
        if (File.Exists(archive)) throw new Exception("Archive published before verification finished.");
        readBack = true;
    }));
    Check(readBack, "create verifies before publishing with removal disabled");
    Check(Archive.Recognizes(archive), "recognize v2 header");
    Archive.Verify(archive,InterruptedRestoreTests.FixturePassword);
    RestoreFixture(archive,P("restored"),InterruptedRestoreTests.FixturePassword);
    Check(Digest(video).SequenceEqual(Digest(P("restored/سفر/movie.bin"))), $"byte-exact {mib} MiB + 1");
    Check(Directory.Exists(P("restored/سفر/empty")) && new FileInfo(P("restored/سفر/zero")).Length==0, "Unicode, empty file and directory");
    Check(File.Exists(video),"original preserved");
    var small = P("note.txt"); File.WriteAllText(small,"original");
    Check(!Archive.Recognizes(small), "reject a short non-archive at selection");
    foreach (string weak in new[] { "aA1!", "onlylower1!", "ONLYUPPER1!", "NoDigitsAtAll!", "NoSymbol123", "With space123", "Password123456!", "AnyHide202620262026!" })
    {
        try { Archive.Create([small], P("weak.Anyxh"), weak); throw new Exception("Weak password accepted."); }
        catch (ArgumentException) { Check(!File.Exists(P("weak.Anyxh")), "weak password rejected before writing"); }
    }
    foreach (long point in new long[] { 4096, 1L << 20, 1L << 24, 1L << 28, 1L << 32, 1L << 35, 20_000_000_000, 100_000_000_000 })
    {
        long previous = 0;
        foreach (long n in new[] {point-1, point, point+1})
        {
            long padded = ArchivePolicy.PaddedLength(n);
            Check(padded >= n && padded >= previous && padded-n < (64L << 20), $"padding bound {n}");
            previous = padded;
        }
    }
    ArchivePolicy.CheckInput(20_000_000_000, small);
    Reject(() => ArchivePolicy.CheckInput(20_000_000_001, small), "20 GB + 1 rejected");
    Check(ArchivePolicy.FormatFileLimit == 100_000_000_000, "100 GB format capacity");
    var a=P("first.Anyxh");var b=P("second.Anyxh");
    Archive.Create([small],a,testPhrase); Archive.Create([small],b,testPhrase);
    Check(!File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b)), "fresh ciphertext");
    File.WriteAllBytes(P("different.txt"), new byte[2000]);
    Archive.Create([P("different.txt")], P("different.Anyxh"), testPhrase);
    Check(new FileInfo(a).Length == new FileInfo(P("different.Anyxh")).Length, "different contents and names share a ciphertext size");
    Reject(()=>RestoreFixture(a,P("wrong"),"bad"),"wrong password");
    Check(!Directory.Exists(P("wrong")),"failed restore unpublished");
    Reject(()=>Archive.Create([small],a,testPhrase),"no output overwrite");
    Reject(()=>RestoreFixture(a,source,testPhrase),"no restore overwrite");
    Reject(()=>Archive.Create([source],Path.Combine(source,"nested.Anyxh"),testPhrase),"destination inside source");
    var data=File.ReadAllBytes(a);
    void Invalid(byte[] bytes,string label) { var p=P("bad.Anyxh");File.WriteAllBytes(p,bytes);Reject(()=>Archive.Verify(p,testPhrase),label); }
    foreach (var offset in new[]{8,36,84,data.Length-1})
    { var corrupt=(byte[])data.Clone(); corrupt[offset]^=1; Invalid(corrupt,"tamper at "+offset); }
    Invalid(data[..^1],"truncated"); Invalid([..data,0],"appended ciphertext");
    using (var sourceFile = File.OpenRead(archive))
    using (var prefix = File.Create(P("prefix"))) { var buf=new byte[84+(1<<20)];sourceFile.ReadExactly(buf);prefix.Write(buf); }
    Reject(()=>Archive.Verify(P("prefix"),InterruptedRestoreTests.FixturePassword),"missing final segment");
    foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"Vectors"),"*.Anyxh"))
    {
        string vector = Path.GetFileNameWithoutExtension(path);
        if (vector is "valid" or "valid-high")
        {
            string recovered = P("fixture-" + vector);
            RestoreFixture(path,recovered,"fixture");
            Check(File.ReadAllText(Path.Combine(recovered, "note.txt"))=="AnyHide fixture\n","independent AES/Argon2id reader vector " + vector);
        }
        else Reject(()=>RestoreFixture(path,P("invalidfixture"),"fixture"),Path.GetFileName(path));
    }
    using var cancel = new CancellationTokenSource();
    Reject(()=>Archive.Create([video],P("cancelled"),testPhrase,false,new Inline(s=>cancel.Cancel()),cancel.Token),"cancel mid-write");
    Check(!File.Exists(P("cancelled")) && !Directory.GetFiles(root,"*.part").Any(),"cancel cleans unpublished file");
    using var cancelVerification = new CancellationTokenSource();
    Reject(() => Archive.Create([small], P("cancelled-verification.Anyxh"), testPhrase, progress: new Inline(s =>
    {
        if (s.Phase == "Verifying") cancelVerification.Cancel();
    }), token: cancelVerification.Token), "cancel before publishing");
    Check(File.Exists(small) && !File.Exists(P("cancelled-verification.Anyxh")) &&
        !Directory.GetFiles(root, "*.part").Any(), "cancel verification retains source and removes temporary archive");
    Check(!Directory.GetDirectories(root,".anyhide-restore-*").Any(),"no recovery residue after ordinary failures");
    var stage = Recovery.Begin(root);
    var journal = stage.Lease.Name;
    File.WriteAllText(Path.Combine(stage.Path,"partial"),"fixture");
    Reject(()=>Recovery.Clean(journal),"active restore cannot be cleaned");
    stage.Lease.Dispose();
    Recovery.Clean(journal);
    Check(!Directory.Exists(stage.Path) && !File.Exists(journal),"cleanup interrupted restore");
    if (!OperatingSystem.IsWindows())
    {
        var link = P("link");
        File.CreateSymbolicLink(link,small);
        Reject(()=>Archive.Create([link],P("linked.Anyxh"),testPhrase),"skip linked input");
    }
    var diskFull = StreamCleanupTests.DiskFull();
    try
    {
        Archive.Create([small], P("injected-failure"), testPhrase, remove: OperatingSystem.IsWindows(),
            progress: new Inline(_ => throw diskFull));
        throw new Exception("Archive created despite a simulated disk-full error.");
    }
    catch (IOException ex) when (ReferenceEquals(ex, diskFull))
    {
        Check(File.ReadAllText(small) == "original", "AH-02 simulated disk full retains source with removal requested on Windows");
        Check(!File.Exists(P("injected-failure")) && !Directory.EnumerateFiles(root, "*.part").Any(),
            "AH-02 simulated disk full publishes nothing and removes temporary archive");
    }
    if (OperatingSystem.IsWindows())
    {
        File.WriteAllText(P("delete.txt"),"test");
        Archive.Create([P("delete.txt")],P("delete.Anyxh"),removalPhrase,true);
        Check(!File.Exists(P("delete.txt")),"verified delete");
        RestoreFixture(P("delete.Anyxh"),P("removed-restored"),removalPhrase);
        Check(File.ReadAllText(P("removed-restored/delete.txt"))=="test","deleted file recoverable");
        var parent = Directory.CreateDirectory(P("overlap")).FullName;
        string child = Path.Combine(parent, "overlap.txt");
        File.WriteAllText(child, "test");
        var overlap = Archive.Create([parent, child], P("overlap.Anyxh"), removalPhrase, remove: true);
        Check(!File.Exists(child) && overlap.RemovalReport.SequenceEqual(["Deleted: " + child]),
            "overlapping selections report one removal per source");
        File.WriteAllText(P("stream.txt"),"test");
        File.WriteAllText(P("stream.txt:aux"),"extra");
        Archive.Create([P("stream.txt")],P("stream.Anyxh"),removalPhrase,true);
        Check(File.Exists(P("stream.txt")),"keep original with additional NTFS streams");
        File.WriteAllText(P("changed.txt"),"before");
        Archive.Create([P("changed.txt")],P("changed.Anyxh"),removalPhrase,true,new Inline(s=>{
            if(s.Phase=="Verifying") File.WriteAllText(P("changed.txt"),"revised");
        }));
        Check(File.ReadAllText(P("changed.txt"))=="revised","keep edited source");
        MetadataTests.Run(root, removalPhrase, Check);
        RemovalTests.Run(root, removalPhrase, Check);
    }
    await PublicationTests.Run(root, testPhrase, Check);
    RestoreDestinationTests.Run(root, a, testPhrase, Check);
    RestoreReadbackTests.Run(root, a, testPhrase, Check);
    PasswordHandlingTests.Run(root, Check);
    KdfProfileTests.Run(root, small, testPhrase, Check);
    await KdfProfileTests.RunLimitedHeap(Check);
    await InterruptedRestoreTests.Run(root, archive, Check);
    if (OperatingSystem.IsWindows()) await JournalTests.Run(root, Check);
    await StreamCleanupTests.Run(Check);
    if (args.Contains("--capacity"))
    {
        await CapacityTest.RunAsync();
        Check(true, "100 GB v2 stream encrypted, authenticated and SHA-256 verified");
    }
    Console.WriteLine($"{checks} checks passed.");
}
catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
finally { Directory.Delete(root,true); }
sealed class Inline(Action<Status> action):IProgress<Status> { public void Report(Status s)=>action(s); }
