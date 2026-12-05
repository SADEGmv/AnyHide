using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AnyHide.Core;

internal readonly record struct FileIdentity(uint Volume, ulong Index, ulong Creation);

internal static class VerifiedRemoval
{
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

    internal static FileIdentity Identify(SafeFileHandle file)
    {
        if (!GetFileInformationByHandle(file, out var i)) throw new Win32Exception();
        if (i.Links != 1 || (i.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
            throw new IOException("Removal requires a regular file with one link.");
        return new(i.Volume, ((ulong)i.IndexHigh << 32) | i.IndexLow, ((ulong)i.CreatedHigh << 32) | i.CreatedLow);
    }

    internal static void Delete(Entry entry, CancellationToken token)
    {
        PathRules.NoLinks(entry.Path);
        // GENERIC_READ | DELETE. Deny concurrent writers, renames and deletion.
        using var handle = Open(entry.Path, 0x80010000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        if (Identify(handle) != entry.Identity) throw new IOException("Source identity changed.");
        // FileStreamInfo describes all NTFS streams. Fail closed if unsupported.
        var streams = new byte[65536];
        if (!GetFileInformationByHandleEx(handle, 7, streams, (uint)streams.Length)) throw new Win32Exception();
        if (BitConverter.ToUInt32(streams) != 0 || BitConverter.ToUInt32(streams, 4) != 14 ||
            System.Text.Encoding.Unicode.GetString(streams, 24, 14) != "::$DATA")
            throw new IOException("Source has additional data streams.");
        using var source = new FileStream(handle, FileAccess.Read);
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
        token.ThrowIfCancellationRequested();
        byte remove = 1;
        if (!SetFileInformationByHandle(handle, 4, ref remove, 1)) throw new Win32Exception();
    }
}
