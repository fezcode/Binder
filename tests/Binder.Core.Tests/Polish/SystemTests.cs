using System.Diagnostics;
using Binder.Core.Polish;
using Microsoft.Win32;

namespace Binder.Core.Tests.Polish;

/// <summary>Registry tests run under a throwaway HKCU\Software\BinderTests root, never the real settings.</summary>
public sealed class DefaultFileManagerTests : IDisposable
{
    private readonly string root = @"Software\BinderTests\" + Guid.NewGuid().ToString("N");
    private DefaultFileManager Manager() => new($@"{root}\Classes", $@"{root}\Run", $@"{root}\Saved");

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\BinderTests");
        if (parent is { SubKeyCount: 0, ValueCount: 0 })
        {
            parent.Close();
            try { Registry.CurrentUser.DeleteSubKey(@"Software\BinderTests", throwOnMissingSubKey: false); }
            catch (InvalidOperationException) { } // another test created a child meanwhile
        }
    }

    [Fact]
    public void Enable_SetsVerbsAndRun()
    {
        var m = Manager();
        Assert.False(m.IsEnabled);
        m.Enable(@"C:\Apps\Binder\Binder.exe");
        Assert.True(m.IsEnabled);
        foreach (var cls in new[] { "Directory", "Drive", "Folder" })
        {
            using var shell = Registry.CurrentUser.OpenSubKey($@"{root}\Classes\{cls}\shell")!;
            Assert.Equal("BinderOpen", shell.GetValue(""));
            using var cmd = Registry.CurrentUser.OpenSubKey($@"{root}\Classes\{cls}\shell\BinderOpen\command")!;
            Assert.Equal("\"C:\\Apps\\Binder\\Binder.exe\" \"%V\"", cmd.GetValue(""));
        }
        using var run = Registry.CurrentUser.OpenSubKey($@"{root}\Run")!;
        Assert.Equal("\"C:\\Apps\\Binder\\Binder.exe\" --background", run.GetValue("Binder"));
    }

    [Fact]
    public void Restore_PutsBackPreviousDefaultVerb()
    {
        using (var shell = Registry.CurrentUser.CreateSubKey($@"{root}\Classes\Folder\shell")) shell.SetValue("", "opennewwindow");
        var m = Manager();
        m.Enable(@"C:\Apps\Binder\Binder.exe");
        m.Restore();
        Assert.False(m.IsEnabled);
        using (var shell = Registry.CurrentUser.OpenSubKey($@"{root}\Classes\Folder\shell")!)
        {
            Assert.Equal("opennewwindow", shell.GetValue(""));
            Assert.Null(shell.OpenSubKey("BinderOpen"));
        }
        using (var dir = Registry.CurrentUser.OpenSubKey($@"{root}\Classes\Directory\shell"))
            Assert.True(dir is null || (dir.GetValue("") is null && dir.OpenSubKey("BinderOpen") is null));
        using var run = Registry.CurrentUser.OpenSubKey($@"{root}\Run");
        Assert.Null(run?.GetValue("Binder"));
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"{root}\Saved")); // nothing left behind
    }

    [Fact]
    public void Restore_WhenNeverEnabled_IsHarmless()
    {
        var m = Manager();
        m.Restore();
        Assert.False(m.IsEnabled);
    }
}

public class InstancePipeTests
{
    [Fact]
    public async Task Pipe_SendsPathToServer()
    {
        string name = "BinderTest." + Guid.NewGuid().ToString("N");
        var got = new TaskCompletionSource<string>();
        using var server = new InstancePipe(name).Serve(p => got.TrySetResult(p));
        await Task.Delay(100);
        // Generous timeouts: under the parallel suite a sibling test holds a pool thread for seconds.
        Assert.True(InstancePipe.TrySend(name, @"C:\Some Folder", TimeSpan.FromSeconds(10)));
        Assert.Equal(@"C:\Some Folder", await got.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Pipe_HungInstance_IsNotTreatedAsHandedOff()
    {
        // The server accepts the connection but its handler never confirms (a hung UI thread).
        string name = "BinderTest." + Guid.NewGuid().ToString("N");
        using var server = new InstancePipe(name).Serve(_ => { Thread.Sleep(5000); return true; });
        await Task.Delay(100);
        var sw = Stopwatch.StartNew();
        Assert.False(InstancePipe.TrySend(name, "x", TimeSpan.FromMilliseconds(800)));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Pipe_DeclinedPath_ReturnsFalse()
    {
        string name = "BinderTest." + Guid.NewGuid().ToString("N");
        using var server = new InstancePipe(name).Serve(_ => false);
        await Task.Delay(100);
        Assert.False(InstancePipe.TrySend(name, "x", TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Send_ASlowButAliveInstance_IsHandedOff_AndGetsThePathOnce()
    {
        // A cold Binder takes seconds to open its first window; the new launch must wait, not give up and resend.
        string name = "BinderTest." + Guid.NewGuid().ToString("N");
        int calls = 0;
        using var server = new InstancePipe(name).Serve(_ => { Interlocked.Increment(ref calls); Thread.Sleep(2000); return true; });
        await Task.Delay(100);
        Assert.Equal(HandOff.Done, InstancePipe.Send(name, "x", TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)));
        await Task.Delay(300);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Send_TellsAnUnconfirmedHandOff_FromNoInstanceAtAll()
    {
        string name = "BinderTest." + Guid.NewGuid().ToString("N");
        Assert.Equal(HandOff.NoInstance, InstancePipe.Send(name, "x", TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(5)));
        using var server = new InstancePipe(name).Serve(_ => { Thread.Sleep(5000); return true; });
        await Task.Delay(100);
        // It received the path: the caller must not send it again (that opened a second window).
        Assert.Equal(HandOff.Unconfirmed, InstancePipe.Send(name, "x", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(800)));
    }

    [Fact]
    public void Pipe_NoServer_ReturnsFalseQuickly()
    {
        var sw = Stopwatch.StartNew();
        Assert.False(InstancePipe.TrySend("BinderTest.nobody." + Guid.NewGuid().ToString("N"), "x", TimeSpan.FromMilliseconds(300)));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
    }
}
