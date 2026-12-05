using Binder.Core.Polish;

namespace Binder.Core.Tests.Polish;

public class CloudStateTests
{
    private const FileAttributes Pinned = (FileAttributes)0x00080000, Recall = (FileAttributes)0x00400000;

    [Theory]
    [InlineData(FileAttributes.Normal, false, CloudState.None)]                         // not in a cloud folder
    [InlineData(FileAttributes.Offline, false, CloudState.OnlineOnly)]                  // placeholders say so anywhere
    [InlineData(FileAttributes.Archive | Recall, true, CloudState.OnlineOnly)]
    [InlineData(FileAttributes.Archive | Pinned, true, CloudState.AlwaysOnDevice)]
    [InlineData(FileAttributes.Archive, true, CloudState.OnDevice)]
    [InlineData(FileAttributes.Directory, true, CloudState.None)]                       // folders: no state of their own here
    public void StateFollowsTheAttributes(FileAttributes attributes, bool inSyncRoot, CloudState expected) =>
        Assert.Equal(expected, CloudFiles.State(attributes, inSyncRoot));

    [Fact]
    public void SyncRoots_IncludeOneDrive_WhenSet()
    {
        string? od = Environment.GetEnvironmentVariable("OneDrive");
        if (string.IsNullOrEmpty(od)) return; // nothing to check on machines without OneDrive
        Assert.True(CloudFiles.InSyncRoot(Path.Combine(od, "x.txt")));
        Assert.False(CloudFiles.InSyncRoot(@"Q:\elsewhere\x.txt"));
    }
}
