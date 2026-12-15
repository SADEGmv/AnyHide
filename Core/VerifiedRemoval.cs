using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Security.Cryptography;

namespace AnyHide.Core;

internal readonly record struct FileIdentity(uint Volume, ulong Index, ulong Creation)
{
    internal string Stamp => $"{Volume:X8}{Index:X16}{Creation:X16}";
}
internal readonly record struct SourceSnapshot(FileIdentity Identity, ulong LastWrite, FileAttributes Attributes);

internal static class VerifiedRemoval
{
    internal const string ArchiveUnavailable = "The verified archive is no longer available at the selected destination.";
    internal const string ExtraStreams = "The file has additional NTFS data streams.";
    internal const string CustomPermissions = "The file has custom access permissions.";
    internal const string ChangedMetadata = "The file's modification time or attributes changed.";
    internal const string ProtectedFile = "Windows marks the file as encrypted, read-only or a system file.";

    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);
    [DllImport("kernel32", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle Open(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, [Out] byte[] result, uint size);
    [DllImport("kernel32", SetLastError = true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, ref byte info, uint size);

    internal static SourceSnapshot Capture(SafeFileHandle file)
    {
        if (!GetFileInformationByHandle(file, out var i)) throw new Win32Exception();
        if (i.Links != 1 || (i.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
            throw new IOException("Removal requires a regular file with one link.");
        var id = new FileIdentity(i.Volume, ((ulong)i.IndexHigh << 32) | i.IndexLow, ((ulong)i.CreatedHigh << 32) | i.CreatedLow);
        return new SourceSnapshot(id, ((ulong)i.WriteHigh << 32) | i.WriteLow, (FileAttributes)i.Attributes);
    }

    [SupportedOSPlatform("windows")]
    private static void CheckMetadata(FileStream source, SourceSnapshot original)
    {
        var handle = source.SafeFileHandle;
        var current = Capture(handle);
        if (current.Identity != original.Identity) throw new IOException("Source identity changed.");
        if (current != original) throw new IOException(ChangedMetadata);
        if ((current.Attributes & (FileAttributes.Encrypted | FileAttributes.System | FileAttributes.ReadOnly)) != 0)
            throw new IOException(ProtectedFile);
        // FileStreamInfo describes all NTFS streams. Fail closed if unsupported.
        var streams = new byte[65536];
        if (!GetFileInformationByHandleEx(handle, 7, streams, (uint)streams.Length)) throw new Win32Exception();
        if (BitConverter.ToUInt32(streams) != 0 || BitConverter.ToUInt32(streams, 4) != 14 ||
            System.Text.Encoding.Unicode.GetString(streams, 24, 14) != "::$DATA")
            throw new IOException(ExtraStreams);
        var acl = source.GetAccessControl();
        if (acl.AreAccessRulesProtected || acl.GetAccessRules(true, false, typeof(SecurityIdentifier)).Count > 0)
            throw new IOException(CustomPermissions);
    }

    internal static void DiscardPartial(string path, string stamp)
    {
        PathRules.NoLinks(path);
        using var handle = Open(path, 0x80010000, 0, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        if (Capture(handle).Identity.Stamp != stamp)
            throw new IOException("Temporary archive identity changed. The file was retained.");
        MarkForDeletion(handle);
    }

    internal static void Delete(Entry entry, Action checkArchive, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (entry.Source is not SourceSnapshot original) throw new IOException("Missing source information.");
        PathRules.NoLinks(entry.Path);
        // GENERIC_READ | DELETE. Deny concurrent writers, renames and deletion.
        using var handle = Open(entry.Path, 0x80010000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        using var source = new FileStream(handle, FileAccess.Read, bufferSize: 1);
        CheckMetadata(source, original);
        if (source.Length != entry.Length) throw new IOException("Source length changed.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        try
        {
            int read;
            while ((read = source.Read(buffer)) > 0) { token.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, read); }
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
        if (!hash.GetHashAndReset().SequenceEqual(entry.Digest!)) throw new IOException("Source content changed.");
        // Recheck streams and permissions after the potentially long read.
        CheckMetadata(source, original);
        token.ThrowIfCancellationRequested();
        checkArchive();
        token.ThrowIfCancellationRequested();
        MarkForDeletion(handle);
    }

    private static void MarkForDeletion(SafeFileHandle handle)
    {
        byte remove = 1;
        if (!SetFileInformationByHandle(handle, 4, ref remove, 1)) throw new Win32Exception();
    }
}
