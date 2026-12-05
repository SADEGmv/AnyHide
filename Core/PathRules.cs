using System.Text;
using System.Text.RegularExpressions;

namespace AnyHide.Core;

internal static partial class PathRules
{
    internal const int MaxEntries = 65_536;
    internal const int MaxNameBytes = 8192;
    internal const int MaxNamesTotal = 16 * 1024 * 1024;
    internal static readonly UTF8Encoding Utf8 = new(false, true);

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();

    internal static void Validate(string name)
    {
        if (name.Length > MaxNameBytes || Utf8.GetByteCount(name) > MaxNameBytes)
            throw new InvalidDataException("Path too long.");
        foreach (string part in name.Split('/'))
        {
            if (part.Length is 0 or > 255 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(c => c < 32 || "<>:\"\\|?*".Contains(c)) ||
                DeviceName().IsMatch(part.Split('.')[0].TrimEnd(' ')))
                throw new InvalidDataException("Unsupported or unsafe filename.");
        }
    }

    internal static void NoLinks(string path)
    {
        for (string? p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked paths are unsupported: " + p);
    }

    internal static bool Within(string path, string folder)
    {
        string relative = Path.GetRelativePath(folder, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static List<Entry> Collect(IEnumerable<string> inputs, string? destination, CancellationToken token)
    {
        var entries = new List<Entry>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var work = new Stack<(string Path, string Name)>();
        foreach (string raw in inputs)
        {
            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
            NoLinks(path);
            if (destination != null && Directory.Exists(path) && Within(destination, path))
                throw new IOException("Choose a destination outside the selected source folders.");
            work.Push((path, Path.GetFileName(path)));
        }
        int nameBytes = 0;
        while (work.TryPop(out var item))
        {
            token.ThrowIfCancellationRequested();
            Validate(item.Name);
            nameBytes += Utf8.GetByteCount(item.Name);
            if (entries.Count >= MaxEntries || nameBytes > MaxNamesTotal || !names.Add(item.Name))
                throw new InvalidDataException("Too many entries, too much path data, or conflicting input names.");
            NoLinks(item.Path);
            bool dir = Directory.Exists(item.Path);
            var entry = new Entry(item.Path, item.Name, dir, dir ? 0 : new FileInfo(item.Path).Length);
            ArchivePolicy.CheckInput(entry.Length, item.Path);
            entries.Add(entry);
            if (dir)
                foreach (string child in Directory.EnumerateFileSystemEntries(item.Path))
                {
                    if (entries.Count + work.Count >= MaxEntries) throw new IOException("Too many entries.");
                    work.Push((child, item.Name + "/" + Path.GetFileName(child)));
                }
        }
        if (entries.Count == 0) throw new IOException("Select at least one file or folder.");
        return entries;
    }
}

internal sealed record Entry(string Path, string Name, bool Directory, long Length)
{
    internal FileIdentity? Identity { get; set; }
    internal byte[]? Digest { get; set; }
}
