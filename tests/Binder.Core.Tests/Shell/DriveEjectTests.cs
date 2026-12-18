using Binder.Core.Shell;

namespace Binder.Core.Tests.Shell;

public class DriveEjectTests
{
    [Theory]
    [InlineData(@"Q:\")]          // no such drive here
    [InlineData(@"C:\Windows")]   // not a drive root
    [InlineData("")]
    public async Task NotAnEjectableRoot_ReturnsFalse_WithoutAsking(string root) =>
        Assert.False(await DriveEject.EjectAsync(root, TimeSpan.FromMilliseconds(100)));

    [Theory]
    [InlineData(DriveType.Removable, StorageBus.Unknown, true)]   // USB stick, SD card
    [InlineData(DriveType.CDRom, StorageBus.Sata, true)]          // a disc drive
    [InlineData(DriveType.Fixed, StorageBus.Usb, true)]           // a USB hard disk: Windows calls it fixed
    [InlineData(DriveType.Fixed, StorageBus.Ieee1394, true)]
    [InlineData(DriveType.Fixed, StorageBus.Sd, true)]
    [InlineData(DriveType.Fixed, StorageBus.Mmc, true)]
    [InlineData(DriveType.Fixed, StorageBus.FileBackedVirtual, true)] // a mounted VHD or disc image
    [InlineData(DriveType.Fixed, StorageBus.Nvme, false)]         // internal disks
    [InlineData(DriveType.Fixed, StorageBus.Sata, false)]
    [InlineData(DriveType.Fixed, StorageBus.Spaces, false)]
    [InlineData(DriveType.Network, StorageBus.Unknown, false)]    // disconnected, not ejected
    [InlineData(DriveType.Fixed, StorageBus.Unknown, false)]
    public void IsEjectable_FollowsExplorer(DriveType type, StorageBus bus, bool expected) =>
        Assert.Equal(expected, DriveEject.IsEjectable(type, bus));

    [Fact]
    public void BusOf_ReadsTheSystemDrive_AndItIsNotEjectable()
    {
        string system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var bus = DriveEject.BusOf(system);
        Assert.NotEqual(StorageBus.Unknown, bus); // the query works without admin rights
        Assert.False(DriveEject.CanEject(system));
    }

    [Theory]
    [InlineData(@"Q:\")]
    [InlineData(@"C:\Windows")]
    [InlineData("")]
    public void CanEject_IsFalse_ForMissingOrNonRoots(string root) => Assert.False(DriveEject.CanEject(root));
}
