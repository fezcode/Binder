using System.Globalization;
using Binder.Core.Places;

namespace Binder.Core.Tests;

public class DriveUsageTests
{
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;
    private static DriveUsage Drive(long total, long free) => new(@"C:\", "Local Disk (C:)", "Local Disk", DriveType.Fixed, "NTFS", total, free);

    [Fact]
    public void UsedFraction_IsUsedOverTotal_AndZeroForADriveWithNoSize()
    {
        Assert.Equal(0.75, Drive(400, 100).UsedFraction);
        Assert.Equal(0, Drive(0, 0).UsedFraction);
        Assert.Equal(1, Drive(100, -5).UsedFraction); // a drive reporting nonsense never leaves 0..1
    }

    [Theory]
    [InlineData(0.0, DriveMood.Roomy)]
    [InlineData(0.49, DriveMood.Roomy)]
    [InlineData(0.5, DriveMood.Cozy)]
    [InlineData(0.75, DriveMood.Snug)]
    [InlineData(0.9, DriveMood.Full)]
    [InlineData(1.0, DriveMood.Full)]
    public void Mood_FollowsHowFullTheDriveIs(double used, DriveMood mood) => Assert.Equal(mood, DriveUsage.MoodOf(used));

    [Fact]
    public void Equivalents_SayWhatTheFreeSpaceHolds_RoundedAndOnlyWhatFits()
    {
        var lines = DriveUsage.Equivalents(126_000_000_000, C);
        Assert.Equal(["Fits about 31,000 more photos", "Fits about 15,000 more songs", "Fits about 31 more HD films", "Fits about 2 more big games"], lines);
        Assert.Equal(["Fits about 1 more photo"], DriveUsage.Equivalents(5_000_000, C));
        Assert.Equal(["Not even room for one more photo"], DriveUsage.Equivalents(1_000, C));
    }

    [Fact]
    public void Summary_AddsUpEveryDrive()
    {
        Assert.Equal("2 drives · 150.00 GB free of 1.50 TB", DriveUsage.Summary([Drive(500_000_000_000, 50_000_000_000), Drive(1_000_000_000_000, 100_000_000_000)], C));
        Assert.Equal("1 drive · 50.00 GB free of 500.00 GB", DriveUsage.Summary([Drive(500_000_000_000, 50_000_000_000)], C));
        Assert.Equal("No drives are ready", DriveUsage.Summary([], C));
    }

    [Fact]
    public void ReadAll_FindsTheSystemDrive_WithSaneSizes()
    {
        string system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var drive = Assert.Single(DriveUsage.ReadAll(), d => string.Equals(d.Root, system, StringComparison.OrdinalIgnoreCase));
        Assert.True(drive.Total > 0 && drive.Free >= 0 && drive.Free <= drive.Total);
    }
}
