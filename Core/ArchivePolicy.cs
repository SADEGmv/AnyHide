using System.Text;

namespace AnyHide.Core;

public static class ArchivePolicy
{
    public const long InputFileLimit = 20_000_000_000L;
    public const long FormatFileLimit = 100_000_000_000L;
    internal const long MaxPayload = (1L << 51); // Below the 32-bit segment counter limit.

    public static bool AcceptsPassword(string value) =>
        value.Length <= 1024 && value.EnumerateRunes().Count() >= 10 &&
        value.Any(char.IsAsciiLetterLower) && value.Any(char.IsAsciiLetterUpper) &&
        value.Any(char.IsAsciiDigit) && value.EnumerateRunes().Any(c => Rune.IsPunctuation(c) || Rune.IsSymbol(c));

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
