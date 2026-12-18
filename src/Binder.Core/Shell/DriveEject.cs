using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Binder.Core.Shell;

/// <summary>How a disk is attached (Windows' STORAGE_BUS_TYPE).</summary>
public enum StorageBus
{
    Unknown = 0, Scsi, Atapi, Ata, Ieee1394, Ssa, Fibre, Usb, Raid, Iscsi, Sas, Sata, Sd, Mmc, Virtual, FileBackedVirtual, Spaces, Nvme,
}

/// <summary>Ejects a drive the way Explorer does: the shell's own "Eject" verb on the drive in This PC.</summary>
public static class DriveEject
{
    /// <summary>
    /// Asks Windows to eject <paramref name="root"/> ("E:\") and waits up to <paramref name="wait"/> for it to go.
    /// Returns true once the drive is gone. If something still has files open there, Windows shows its own
    /// "Problem ejecting" notice and this returns false.
    /// </summary>
    public static async Task<bool> EjectAsync(string root, TimeSpan wait)
    {
        root = root.TrimEnd('\\') + "\\";
        if (root.Length != 3 || !Directory.Exists(root)) return false;
        bool invoked = await RunOnSta(() =>
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null) return false;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic? drives = null, item = null;
            try
            {
                drives = shell.Namespace(17 /* ssfDRIVES */);
                item = drives?.ParseName(root);
                if (item is null) return false;
                item.InvokeVerb("Eject");
                return true;
            }
            finally
            {
                foreach (object? com in new object?[] { item, drives, shell })
                    if (com is not null && System.Runtime.InteropServices.Marshal.IsComObject(com)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(com);
            }
        });
        if (!invoked) return false;
        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            if (!IsReady(root)) return true;
            await Task.Delay(200);
        }
        return !IsReady(root);
    }

    /// <summary>
    /// Drives Explorer offers to eject: removable media and disc drives, plus disks Windows calls "fixed" that are
    /// really external (USB, FireWire, SD/MMC readers) or a mounted VHD/disc image. Internal disks and network drives
    /// are not (a network drive is disconnected, not ejected).
    /// </summary>
    public static bool IsEjectable(DriveType type, StorageBus bus) =>
        type is DriveType.Removable or DriveType.CDRom
        || (type == DriveType.Fixed && bus is StorageBus.Usb or StorageBus.Ieee1394 or StorageBus.Sd or StorageBus.Mmc or StorageBus.FileBackedVirtual);

    /// <summary>Whether <paramref name="root"/> ("E:\") is a drive that can be ejected now.</summary>
    public static bool CanEject(string root)
    {
        root = (root ?? "").TrimEnd('\\') + "\\";
        if (root.Length != 3 || root[1] != ':') return false;
        try
        {
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return false;
            return drive.DriveType is DriveType.Removable or DriveType.CDRom || IsEjectable(drive.DriveType, BusOf(root));
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>How the disk holding <paramref name="root"/> is attached; Unknown when Windows won't say. Asks the
    /// volume with no access rights (IOCTL_STORAGE_QUERY_PROPERTY), so it needs no admin rights and spins nothing up.</summary>
    public static StorageBus BusOf(string root)
    {
        root = (root ?? "").TrimEnd('\\');
        if (root.Length != 2 || root[1] != ':') return StorageBus.Unknown;
        using var volume = CreateFile(@"\\.\" + root, 0, 3 /* share read|write */, 0, 3 /* OPEN_EXISTING */, 0, 0);
        if (volume.IsInvalid) return StorageBus.Unknown;
        var query = new byte[12]; // STORAGE_PROPERTY_QUERY: StorageDeviceProperty (0), PropertyStandardQuery (0)
        var descriptor = new byte[1024];
        if (!DeviceIoControl(volume, 0x2D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */, query, query.Length, descriptor, descriptor.Length, out int got, 0) || got < 32)
            return StorageBus.Unknown;
        int bus = BitConverter.ToInt32(descriptor, 28); // STORAGE_DEVICE_DESCRIPTOR.BusType
        return Enum.IsDefined(typeof(StorageBus), bus) ? (StorageBus)bus : StorageBus.Unknown;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, nint overlapped);

    private static bool IsReady(string root)
    {
        try { return new DriveInfo(root).IsReady; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    private static Task<bool> RunOnSta(Func<bool> work)
    {
        var done = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            try { done.SetResult(work()); }
            // A raw thread: anything escaping would end the whole app, so every failure is just "not ejected".
            catch (Exception) { done.TrySetResult(false); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return done.Task;
    }
}
