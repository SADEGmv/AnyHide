using System.Security;
using System.Security.Cryptography;
using System.Text;
using AnyHide.Core;

internal static class PasswordHandlingTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        foreach (var weak in new[] { "Password123456!", "P@ssw0rd0123456789", "correct horse battery staple",
            "AnyHide202620262026!", "abcabcabcabcabc", "AAAAAAAAaaaaa123!", "رمز عبور۱۲۳۴۵۶۷۸۹",
            "passwordpassword", "abcdefghijklmnopqrstuvwxyz", "۱۲۳۴۵۶۷۸۹۰۱۲۳۴۵۶", "9876543210987654" })
            check(ArchivePolicy.CheckPassword(weak) == PasswordVerdict.Common, "AH-05 common whole password or variant refused");
        check(ArchivePolicy.CheckPassword("دریا پنجره آبی فردا") == PasswordVerdict.Accepted &&
            ArchivePolicy.CheckPassword("river glass attic fig") == PasswordVerdict.Accepted,
            "AH-05 multilingual passphrases without forced composition");
        check(ArchivePolicy.CheckPassword("yellow brook 📚") == PasswordVerdict.TooShort &&
            ArchivePolicy.CheckPassword("yellow brooks 📚") == PasswordVerdict.Accepted,
            "AH-05 supplementary characters counted as one Unicode scalar");
        check(ArchivePolicy.CheckPassword(new string('a', 1025)) == PasswordVerdict.TooLong &&
            ArchivePolicy.CheckPassword("a river with clouds\uD800") == PasswordVerdict.InvalidUnicode,
            "AH-05 bounded input and malformed Unicode");
        check(ArchivePolicy.CheckPassword("                 ") == PasswordVerdict.TooShort &&
            ArchivePolicy.CheckPassword("   tiny phrase  ") == PasswordVerdict.TooShort,
            "AH-05 padding with spaces cannot satisfy the length rule");
        const string example = "گل سرخ کنار دریا 🌱 Az7!";
        using var snapshot = Secure(example);
        var password = new ArchivePassword(snapshot);
        using var equal = snapshot.Copy();
        using var different = Secure(example + "x");
        check(password.Matches(new ArchivePassword(equal)) && !password.Matches(new ArchivePassword(different)),
            "AH-03 secure confirmation including supplementary Unicode");
        using var nul = Secure("a\0b");
        using var changed = Secure("a\0c");
        byte[] bytes = new ArchivePassword(nul).Encode();
        try { check(bytes.SequenceEqual(new byte[] {97, 0, 98}) &&
            !new ArchivePassword(nul).Matches(new ArchivePassword(changed)), "AH-03 comparison and encoding preserve embedded NUL"); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        string source = Path.Combine(root, "secret-input.txt");
        File.WriteAllText(source, "round trip", Encoding.UTF8);
        string archive = Path.Combine(root, "secret-input.Anyxh");
        Archive.CreateCore([source], archive, password, false, null, default);
        Archive.VerifyCore(archive, password, null, default);
        Archive.Verify(archive, example);
        string destination = Path.Combine(root, "secret-result");
        Archive.RestoreCore(archive, destination, password, path => path, _ => new(1,1,0), RestorePolicy.Secure, _ => false);
        check(File.ReadAllBytes(Path.Combine(destination, "secret-input.txt")).SequenceEqual(File.ReadAllBytes(source)),
            "AH-03 secured input works through create, verify and restore; exact UTF-8 compatibility");
    }

    private static SecureString Secure(string text)
    {
        var secure = new SecureString();
        foreach (char c in text) secure.AppendChar(c);
        secure.MakeReadOnly();
        return secure;
    }
}
