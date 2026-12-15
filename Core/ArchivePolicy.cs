using System.Text;
using System.Buffers;

namespace AnyHide.Core;

internal enum PasswordVerdict { Accepted, TooShort, TooLong, Common, InvalidUnicode }

public static class ArchivePolicy
{
    public const long InputFileLimit = 20_000_000_000L;
    public const long FormatFileLimit = 100_000_000_000L;
    internal const long MaxPayload = (1L << 51); // Below the 32-bit segment counter limit.

    public static bool AcceptsPassword(string value) => CheckPassword(value) == PasswordVerdict.Accepted;

    internal static PasswordVerdict CheckPassword(ArchivePassword password)
    {
        if (password.Length < 15) return PasswordVerdict.TooShort;
        if (password.Length > 1024) return PasswordVerdict.TooLong;
        using var chars = password.Open();
        var value = chars.Value.Trim();
        int count = 0;
        var remaining = value;
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out int used) != OperationStatus.Done)
                return PasswordVerdict.InvalidUnicode;
            remaining = remaining[used..];
            count++;
        }
        if (count < 15) return PasswordVerdict.TooShort;
        return CommonPasswords.IsWeak(value) ? PasswordVerdict.Common : PasswordVerdict.Accepted;
    }

    internal static void CheckInput(long length, string path)
    {
        if (length > InputFileLimit)
            throw new IOException($"File exceeds the {InputFileLimit / 1_000_000_000} GB input limit: {Path.GetFileName(path)}");
    }

    // Round the entire encoded entry stream, including its end marker.
    internal static long PaddedLength(long used)
    {
        if (used < 1 || used > MaxPayload) throw new InvalidDataException("Archive exceeds the format limit.");
        long step = used switch
        {
            <= (1L << 20) => 4L << 10,
            <= (1L << 24) => 64L << 10,
            <= (1L << 28) => 1L << 20,
            <= (1L << 32) => 4L << 20,
            <= (1L << 35) => 16L << 20,
            _ => 64L << 20
        };
        return ((used - 1) / step + 1) * step;
    }
}
