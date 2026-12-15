using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;

namespace AnyHide.Core;

// The desktop supplies a WPF SecurePassword snapshot. Existing string callers
// keep ownership of their original string. Neither path creates a new string.
internal readonly struct ArchivePassword
{
    private readonly SecureString? secret;
    private readonly string? text;

    internal ArchivePassword(SecureString secret) => this.secret = secret;
    private ArchivePassword(string text) => this.text = text;
    public static implicit operator ArchivePassword(string text) => new(text);
    internal int Length => secret?.Length ?? text?.Length ?? 0;
    internal PasswordChars Open() => new(text, secret);

    internal bool Matches(ArchivePassword other)
    {
        if (Length != other.Length) return false;
        using var left = Open();
        using var right = other.Open();
        return CryptographicOperations.FixedTimeEquals(MemoryMarshal.AsBytes(left.Value), MemoryMarshal.AsBytes(right.Value));
    }

    internal byte[] Encode()
    {
        if (Length is 0 or > 1024) throw new ArgumentException("Enter a password of 1–1024 UTF-16 code units.");
        using var chars = Open();
        byte[] bytes = GC.AllocateArray<byte>(PathRules.Utf8.GetByteCount(chars.Value), pinned: true);
        try { PathRules.Utf8.GetBytes(chars.Value, bytes); return bytes; }
        catch { CryptographicOperations.ZeroMemory(bytes); throw; }
    }
}

internal ref struct PasswordChars
{
    private IntPtr bstr;
    internal ReadOnlySpan<char> Value { get; private set; }

    internal unsafe PasswordChars(string? text, SecureString? secret)
    {
        if (secret == null) { Value = text.AsSpan(); return; }
        int length = secret.Length;
        bstr = Marshal.SecureStringToBSTR(secret);
        Value = new ReadOnlySpan<char>((void*)bstr, length);
    }

    public void Dispose()
    {
        Value = default;
        if (bstr != IntPtr.Zero)
        {
            Marshal.ZeroFreeBSTR(bstr);
            bstr = IntPtr.Zero;
        }
    }
}
