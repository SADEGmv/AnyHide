using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AnyHide.Core;

internal static class LocalStorage
{
    // DRIVE_FIXED alone includes some USB disks. A failed query never grants the exception.
    internal enum StorageBus : uint
    {
        Ata = 3, Usb = 7, Raid = 8, Sas = 10, Sata = 11, Nvme = 17, Ufs = 19
    }

    internal static bool IsInternal(DriveType type, StorageBus bus, bool removable, bool hotplug)
        => type == DriveType.Fixed && !removable && !hotplug &&
           bus is StorageBus.Ata or StorageBus.Sata or StorageBus.Nvme or StorageBus.Sas or StorageBus.Raid or StorageBus.Ufs;

    private const uint QueryProperty = 0x002D1400; // IOCTL_STORAGE_QUERY_PROPERTY
    private const uint GetHotplugInfo = 0x002D0C14; // IOCTL_STORAGE_GET_HOTPLUG_INFO

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern DriveType GetDriveType(string root);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share,
        IntPtr security, FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input,
        int inputLength, [Out] byte[] output, int outputLength, out int returned, IntPtr overlapped);

    internal static bool IsInternal(string resolved)
    {
        if (!OperatingSystem.IsWindows()) return false;
        // Use the GUID root already bound to this restore, never a reassigned drive letter.
        string volume = RestoreDestination.VolumeRoot(resolved);
        DriveType type = GetDriveType(volume);
        if (type != DriveType.Fixed) return false;
        using var device = CreateFile(volume[..^1], 0, FileShare.ReadWrite, IntPtr.Zero,
            FileMode.Open, 0, IntPtr.Zero);
        if (device.IsInvalid) return false;

        // STORAGE_PROPERTY_QUERY: StorageDeviceProperty, PropertyStandardQuery.
        var query = new byte[12];
        var descriptor = new byte[4096];
        if (!DeviceIoControl(device, QueryProperty, query, query.Length, descriptor, descriptor.Length,
                out int count, IntPtr.Zero) || count < 36 || BitConverter.ToUInt32(descriptor, 4) < 36)
            return false;
        // STORAGE_DEVICE_DESCRIPTOR.RemovableMedia and .BusType
        bool removable = descriptor[10] != 0;
        var bus = (StorageBus)BitConverter.ToUInt32(descriptor, 28);
        var info = new byte[8]; // STORAGE_HOTPLUG_INFO
        if (!DeviceIoControl(device, GetHotplugInfo, null, 0, info, info.Length, out count, IntPtr.Zero)
            || count != info.Length || BitConverter.ToUInt32(info) != info.Length)
            return false;
        return IsInternal(type, bus, removable || info[4] != 0, info[5] != 0 || info[6] != 0);
    }
}
