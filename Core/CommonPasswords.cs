using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AnyHide.Core;

internal static class CommonPasswords
{
    private const int PrefixLength = 16;
    private static readonly byte[] Prefixes = Load();

    private static byte[] Load()
    {
        using var input = typeof(CommonPasswords).Assembly.GetManifestResourceStream("AnyHide.CommonPasswords")
            ?? throw new InvalidDataException("Password screening data is missing.");
        if (input.Length == 0 || input.Length % PrefixLength != 0)
            throw new InvalidDataException("Invalid password screening data.");
        var result = new byte[checked((int)input.Length)];
        input.ReadExactly(result);
        return result;
    }

    internal static bool IsWeak(ReadOnlySpan<char> value)
    {
        Span<char> folded = stackalloc char[value.Length];
        try
        {
            int length = value.ToLowerInvariant(folded);
            if (length < 0) return true;
            folded = folded[..length];
            if (Contains(folded) || IsRepeated(folded) || IsSequence(folded)) return true;

            // Screen common whole passwords with predictable digit/symbol suffixes
            // and substitutions. Leave the actual characters used by the KDF intact.
            int end = folded.Length;
            while (end > 0 && (char.IsDigit(folded[end-1]) || char.IsPunctuation(folded[end-1]) ||
                char.IsSymbol(folded[end-1]))) end--;
            if (end < 4) return false;
            var stem = folded[..end];
            for (int i = 0; i < stem.Length; i++)
                stem[i] = stem[i] switch { '@' or '4' => 'a', '3' => 'e', '0' => 'o', '$' or '5' => 's', '1' => 'i', '7' => 't', _ => stem[i] };
            return IsRepeated(stem) || Contains(stem) || (stem.Length >= 8 && IsSequence(stem));
        }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(folded)); }
    }

    private static bool IsRepeated(ReadOnlySpan<char> text)
    {
        for (int period = 1; period <= text.Length / 2; period++)
            if ((text.Length % period == 0 || period <= text.Length / 3) &&
                text[period..].SequenceEqual(text[..^period])) return true;
        return false;
    }

    private static bool IsSequence(ReadOnlySpan<char> text)
    {
        int step = text[1] - text[0];
        if (step is not (1 or -1 or 9 or -9)) return false;
        bool digits = char.IsDigit(text[0]);
        if (!digits && Math.Abs(step) != 1) return false;
        for (int i = 2; i < text.Length; i++)
        {
            int delta = text[i] - text[i-1];
            if (digits && char.IsDigit(text[i]) && char.IsDigit(text[i-1]))
            {
                if ((delta + 10) % 10 != (step + 10) % 10) return false;
            }
            else if (delta != step) return false;
        }
        return true;
    }

    private static bool Contains(ReadOnlySpan<char> value)
    {
        Span<byte> utf8 = stackalloc byte[PathRules.Utf8.GetByteCount(value)];
        Span<byte> digest = stackalloc byte[32];
        try
        {
            PathRules.Utf8.GetBytes(value, utf8);
            SHA256.HashData(utf8, digest);
            int lo = 0, hi = Prefixes.Length / PrefixLength - 1;
            while (lo <= hi)
            {
                int mid = lo + (hi - lo) / 2;
                int order = digest[..PrefixLength].SequenceCompareTo(Prefixes.AsSpan(mid * PrefixLength, PrefixLength));
                if (order == 0) return true;
                if (order < 0) hi = mid - 1;
                else lo = mid + 1;
            }
            return false;
        }
        finally { CryptographicOperations.ZeroMemory(utf8); CryptographicOperations.ZeroMemory(digest); }
    }
}
