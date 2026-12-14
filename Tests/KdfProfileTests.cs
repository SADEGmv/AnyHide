using System.Security.Cryptography;
using AnyHide.Core;

internal static class KdfProfileTests
{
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
