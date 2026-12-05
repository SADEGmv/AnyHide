using AnyHide.Core;
using System.Security.Cryptography;

string root = Path.Combine(Path.GetTempPath(), "anyhide-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); checks++; }
void Reject(Action action, string name)
{
    try { action(); }
    catch (Exception ex) when (ex is IOException or InvalidDataException or CryptographicException or OperationCanceledException)
    { Check(true, name); return; }
    throw new Exception("Unexpected success: " + name);
}
string P(string n) => Path.Combine(root,n);
byte[] Digest(string path) { using var f=File.OpenRead(path); return SHA256.HashData(f); }
try
{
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
    Archive.Create([source], archive, "پنهان-Test42", progress: new Inline(s =>
    {
        if (s.Phase != "Verifying") return;
        if (File.Exists(archive)) throw new Exception("Archive published before verification finished.");
        readBack = true;
    }));
    Check(readBack, "create verifies before publishing with removal disabled");
    Check(Archive.Recognizes(archive), "recognize v2 header");
    Archive.Verify(archive,"پنهان-Test42");
    Archive.Restore(archive,P("restored"),"پنهان-Test42");
    Check(Digest(video).SequenceEqual(Digest(P("restored/سفر/movie.bin"))), $"byte-exact {mib} MiB + 1");
    Check(Directory.Exists(P("restored/سفر/empty")) && new FileInfo(P("restored/سفر/zero")).Length==0, "Unicode, empty file and directory");
    Check(File.Exists(video),"original preserved");
    var small = P("note.txt"); File.WriteAllText(small,"original");
    Check(!Archive.Recognizes(small), "reject a short non-archive at selection");
    foreach (string weak in new[] { "aA1!", "onlylower1!", "ONLYUPPER1!", "NoDigitsAtAll!", "NoSymbol123", "With space123" })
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
    Archive.Create([small],a,"Test-Pass42"); Archive.Create([small],b,"Test-Pass42");
    Check(!File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b)), "fresh ciphertext");
    File.WriteAllBytes(P("different.txt"), new byte[2000]);
    Archive.Create([P("different.txt")], P("different.Anyxh"), "Test-Pass42");
    Check(new FileInfo(a).Length == new FileInfo(P("different.Anyxh")).Length, "different contents and names share a ciphertext size");
    Reject(()=>Archive.Restore(a,P("wrong"),"bad"),"wrong password");
    Check(!Directory.Exists(P("wrong")),"failed restore unpublished");
    Reject(()=>Archive.Create([small],a,"Test-Pass42"),"no output overwrite");
    Reject(()=>Archive.Restore(a,source,"Test-Pass42"),"no restore overwrite");
    Reject(()=>Archive.Create([source],Path.Combine(source,"nested.Anyxh"),"Test-Pass42"),"destination inside source");
    var data=File.ReadAllBytes(a);
    void Invalid(byte[] bytes,string label) { var p=P("bad.Anyxh");File.WriteAllBytes(p,bytes);Reject(()=>Archive.Verify(p,"Test-Pass42"),label); }
    foreach (var offset in new[]{8,36,84,data.Length-1})
    { var corrupt=(byte[])data.Clone(); corrupt[offset]^=1; Invalid(corrupt,"tamper at "+offset); }
    Invalid(data[..^1],"truncated"); Invalid([..data,0],"appended ciphertext");
    using (var sourceFile = File.OpenRead(archive))
    using (var prefix = File.Create(P("prefix"))) { var buf=new byte[84+(1<<20)];sourceFile.ReadExactly(buf);prefix.Write(buf); }
    Reject(()=>Archive.Verify(P("prefix"),"پنهان-Test42"),"missing final segment");
    foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"Vectors"),"*.Anyxh"))
    {
        if (Path.GetFileNameWithoutExtension(path)=="valid")
        {
            Archive.Restore(path,P("fixture"),"fixture");
            Check(File.ReadAllText(P("fixture/note.txt"))=="AnyHide fixture\n","independent AES/Argon2id reader vector");
        }
        else Reject(()=>Archive.Restore(path,P("invalidfixture"),"fixture"),Path.GetFileName(path));
    }
    using var cancel = new CancellationTokenSource();
    Reject(()=>Archive.Create([video],P("cancelled"),"Test-Pass42",false,new Inline(s=>cancel.Cancel()),cancel.Token),"cancel mid-write");
    Check(!File.Exists(P("cancelled")) && !Directory.GetFiles(root,"*.part").Any(),"cancel cleans unpublished file");
    using var cancelVerification = new CancellationTokenSource();
    Reject(() => Archive.Create([small], P("cancelled-verification.Anyxh"), "Test-Pass42", progress: new Inline(s =>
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
        Reject(()=>Archive.Create([link],P("linked.Anyxh"),"Test-Pass42"),"skip linked input");
    }
    Reject(()=>Archive.Create([small],P("injected-failure"),"Test-Pass42",false,
        new Inline(_=>throw new IOException("Simulated storage error"))),"interrupted write");
    Check(File.Exists(small) && !File.Exists(P("injected-failure")),"failed write retains original");
    if (OperatingSystem.IsWindows())
    {
        File.WriteAllText(P("delete.txt"),"test");
        Archive.Create([P("delete.txt")],P("delete.Anyxh"),"Secret-123a",true);
        Check(!File.Exists(P("delete.txt")),"verified delete");
        Archive.Restore(P("delete.Anyxh"),P("removed-restored"),"Secret-123a");
        Check(File.ReadAllText(P("removed-restored/delete.txt"))=="test","deleted file recoverable");
        var parent = Directory.CreateDirectory(P("overlap")).FullName;
        string child = Path.Combine(parent, "overlap.txt");
        File.WriteAllText(child, "test");
        var overlap = Archive.Create([parent, child], P("overlap.Anyxh"), "Secret-123a", remove: true);
        Check(!File.Exists(child) && overlap.RemovalReport.SequenceEqual(["Deleted: " + child]),
            "overlapping selections report one removal per source");
        File.WriteAllText(P("stream.txt"),"test");
        File.WriteAllText(P("stream.txt:aux"),"extra");
        Archive.Create([P("stream.txt")],P("stream.Anyxh"),"Secret-123a",true);
        Check(File.Exists(P("stream.txt")),"keep original with additional NTFS streams");
        File.WriteAllText(P("changed.txt"),"before");
        Archive.Create([P("changed.txt")],P("changed.Anyxh"),"Secret-123a",true,new Inline(s=>{
            if(s.Phase=="Verifying") File.WriteAllText(P("changed.txt"),"revised");
        }));
        Check(File.ReadAllText(P("changed.txt"))=="revised","keep edited source");
    }
    if (args.Contains("--capacity"))
    {
        await CapacityTest.RunAsync();
        Check(true, "100 GB v2 stream encrypted, authenticated and SHA-256 verified");
    }
    Console.WriteLine($"{checks} checks passed.");
}
finally { Directory.Delete(root,true); }
sealed class Inline(Action<Status> action):IProgress<Status> { public void Report(Status s)=>action(s); }
