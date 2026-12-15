using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace AnyHide.Core;

public enum RestorePolicy { Standard, Secure }

public enum RestoreBlock { Unknown, Unencrypted, Inactive, Locked, AccessDenied, ConsentDenied }

public sealed class RestoreBlockedException(RestoreBlock reason) : IOException(reason switch
{
    RestoreBlock.Unencrypted => "The destination drive is not encrypted.",
    RestoreBlock.Inactive => "BitLocker encryption is incomplete or protection is suspended.",
    RestoreBlock.Locked => "Unlock the destination drive first.",
    RestoreBlock.AccessDenied => "Windows denied access to the BitLocker status.",
    RestoreBlock.ConsentDenied => "Permission to check BitLocker was declined.",
    _ => "Destination encryption could not be verified."
})
{
    public RestoreBlock Reason { get; } = reason;
}

internal readonly record struct VolumeProtection(uint Conversion, uint Protection, uint Lock)
{
    internal void RequireProtected()
    {
        if (Lock == 1) throw new RestoreBlockedException(RestoreBlock.Locked);
        if (Lock != 0 || Conversion > 5 || Protection > 1)
            throw new RestoreBlockedException(RestoreBlock.Unknown);
        if (Conversion == 0 && Protection == 0)
            throw new RestoreBlockedException(RestoreBlock.Unencrypted);
        if (Conversion != 1 || Protection != 1)
            throw new RestoreBlockedException(RestoreBlock.Inactive);
    }
}

internal static class RestoreDestination
{
    private const int VolumeRootLength = 49; // \\?\Volume{GUID}\

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder name, int capacity);

    // All subsequent filesystem operations use the checked volume, even if the drive letter changes.
    internal static string Resolve(string final)
    {
        if (!OperatingSystem.IsWindows()) throw new RestoreBlockedException(RestoreBlock.Unknown);
        string? root = Path.GetPathRoot(final);
        if (root is not { Length: 3 } || !char.IsAsciiLetter(root[0]))
            throw new RestoreBlockedException(RestoreBlock.Unknown);
        var name = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPoint(root, name, name.Capacity))
            throw new RestoreBlockedException(RestoreBlock.Unknown);
        string volume = name.ToString();
        if (volume.Length != VolumeRootLength || !volume.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) ||
            !volume.EndsWith(@"}\") || !Guid.TryParseExact(volume.AsSpan(11, 36), "D", out _))
            throw new RestoreBlockedException(RestoreBlock.Unknown);
        string resolved = volume + final[root.Length..];
        try { PathRules.NoLinks(Path.GetDirectoryName(resolved)!); }
        catch (UnauthorizedAccessException) { throw new RestoreBlockedException(RestoreBlock.AccessDenied); }
        catch (IOException) { throw new RestoreBlockedException(RestoreBlock.Unknown); }
        return resolved;
    }

    internal static string VolumeRoot(string resolved) => resolved[..VolumeRootLength];

    internal static bool IsVolumePath(string path)
    {
        if (path.Length < VolumeRootLength || !path.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(path.AsSpan(11, 36), "D", out _) || path[47] != '}' || path[48] != '\\') return false;
        foreach (var component in path.AsSpan(VolumeRootLength).Split('\\'))
        {
            var name = path.AsSpan(VolumeRootLength)[component];
            if (name.IsEmpty || name.SequenceEqual(".") || name.SequenceEqual("..") || name.ContainsAny('/', ':')) return false;
        }
        return true;
    }

    internal static VolumeProtection Read(string resolved)
    {
        if (!OperatingSystem.IsWindows()) throw new RestoreBlockedException(RestoreBlock.Unknown);
        try
        {
            return Query(VolumeRoot(resolved));
        }
        catch (UnauthorizedAccessException) { throw new RestoreBlockedException(RestoreBlock.AccessDenied); }
        catch (COMException ex) when (ex.HResult is unchecked((int)0x80041003) or unchecked((int)0x80070005))
        {
            throw new RestoreBlockedException(RestoreBlock.AccessDenied);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FormatException or
            OverflowException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or TypeLoadException)
        {
            throw new RestoreBlockedException(RestoreBlock.Unknown);
        }
    }

    [SupportedOSPlatform("windows")]
    private static VolumeProtection Query(string volume)
    {
        // Use the local BitLocker provider with packet privacy. Query current method results,
        // never the cached ProtectionStatus property or an encryption percentage.
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        locator.Security_.AuthenticationLevel = 6;
        dynamic service = locator.ConnectServer(".", @"root\CIMV2\Security\MicrosoftVolumeEncryption");
        foreach (dynamic item in service.ExecQuery("SELECT * FROM Win32_EncryptableVolume"))
        {
            string? id = item.Properties_.Item("DeviceID").Value as string;
            if (!volume.Equals(id, StringComparison.OrdinalIgnoreCase)) continue;
            uint locked = Status(item, "GetLockStatus", "LockStatus");
            if (locked != 0) return new VolumeProtection(0, 0, locked);
            return new VolumeProtection(Status(item, "GetConversionStatus", "ConversionStatus"),
                Status(item, "GetProtectionStatus", "ProtectionStatus"), locked);
        }
        throw new RestoreBlockedException(RestoreBlock.Unknown);
    }

    private static uint Status(dynamic volume, string method, string property)
    {
        dynamic result = volume.ExecMethod_(method);
        object? code = result.Properties_.Item("ReturnValue").Value;
        object? value = result.Properties_.Item(property).Value;
        if (code == null) throw new RestoreBlockedException(RestoreBlock.Unknown);
        uint status = code is int signed ? unchecked((uint)signed) : Convert.ToUInt32(code);
        if (status is 5 or 0x80070005 or 0x80041003)
            throw new RestoreBlockedException(RestoreBlock.AccessDenied);
        if (status != 0 || value == null)
            throw new RestoreBlockedException(RestoreBlock.Unknown);
        return Convert.ToUInt32(value);
    }
}
