using Binder.Core.Operations;

namespace Binder.Core.Tests.Remote;

[Collection(DiskHeavy.Name)]
public class RemoteClipboardTests
{
    [Fact]
    public void RemotePaths_StayInBinder_NotOnTheWindowsClipboard()
    {
        Assert.True(FileClipboard.SetFiles(["sftp://me@h/a.txt", "sftp://me@h/b"], cut: true));
        var clip = FileClipboard.GetFiles();
        Assert.NotNull(clip);
        Assert.Equal(["sftp://me@h/a.txt", "sftp://me@h/b"], clip.Value.Paths);
        Assert.True(clip.Value.Cut);
        Assert.True(FileClipboard.HasFiles());
        Assert.False(FileClipboard.HasWindowsFiles()); // nothing a server path could confuse in another app
        FileClipboard.Clear();
        Assert.Null(FileClipboard.GetFiles());
    }

    [Fact]
    public void WindowsClipboardChange_WinsOverAnOlderRemoteCopy()
    {
        using var t = new TempTree();
        string local = t.File("x.txt", 1);
        FileClipboard.SetFiles(["sftp://me@h/a.txt"], cut: false);
        FileClipboard.SetFiles([local], cut: false);
        Assert.Equal([local], FileClipboard.GetFiles()!.Value.Paths);

        FileClipboard.SetFiles(["sftp://me@h/a.txt"], cut: false);
        FileClipboard.SetTextForTests("something another app copied");
        Assert.Null(FileClipboard.GetFiles());
        Assert.False(FileClipboard.HasFiles());
        FileClipboard.Clear();
    }
}
