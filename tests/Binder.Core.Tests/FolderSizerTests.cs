using System.Diagnostics;
using Binder.Core.Model;

namespace Binder.Core.Tests;

[Collection(DiskHeavy.Name)]
public class FolderSizerTests
{
    [Fact]
    public async Task Sums_nested_files()
    {
        using var t = new TempTree();
        t.File("a.bin", 100);
        t.File(@"sub\b.bin", 2000);
        t.File(@"sub\deeper\c.bin", 30);
        t.Dir("empty");
        Assert.Equal(2130L, await FolderSizer.SizeAsync(t.Root, CancellationToken.None));
    }

    [Fact]
    public async Task Empty_folder_is_zero_and_missing_folder_is_null()
    {
        using var t = new TempTree();
        Assert.Equal(0L, await FolderSizer.SizeAsync(t.Root, CancellationToken.None));
        Assert.Null(await FolderSizer.SizeAsync(Path.Combine(t.Root, "nope"), CancellationToken.None));
    }

    [Fact]
    public async Task Does_not_follow_junctions()
    {
        using var t = new TempTree();
        t.File(@"sub\a.bin", 50);
        string loop = Path.Combine(t.Root, "sub", "loop");
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{loop}\" \"{t.Root}\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var p = Process.Start(psi)!) p.WaitForExit();
        Assert.True(Directory.Exists(loop));
        try
        {
            Assert.Equal(50L, await FolderSizer.SizeAsync(t.Root, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(loop); // removes the junction only, never its target
        }
    }

    [Fact]
    public async Task Cancellation_throws()
    {
        using var t = new TempTree();
        t.File("a.bin", 1);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FolderSizer.SizeAsync(t.Root, cts.Token));
    }
}

public class FolderSizeCacheTests
{
    [Fact]
    public void Set_and_get_ignore_case_and_trailing_backslash()
    {
        var c = new FolderSizeCache();
        c.Set(@"C:\Data\Photos\", 42);
        Assert.True(c.TryGet(@"c:\data\PHOTOS", out var size));
        Assert.Equal(42L, size);
        c.Set(@"C:\Locked", null);
        Assert.True(c.TryGet(@"C:\Locked\", out var none));
        Assert.Null(none);
        Assert.False(c.TryGet(@"C:\Other", out _));
    }

    [Fact]
    public void Invalidate_drops_the_path_and_its_ancestors_but_not_siblings()
    {
        var c = new FolderSizeCache();
        foreach (var p in new[] { @"C:\", @"C:\Data", @"C:\Data\Photos", @"C:\Data\Photos\2024", @"C:\Data\Music", @"C:\Data\Photos2" })
            c.Set(p, 1);

        c.Invalidate(@"c:\data\photos\2024\IMG_1.jpg");

        Assert.False(c.TryGet(@"C:\", out _));
        Assert.False(c.TryGet(@"C:\Data", out _));
        Assert.False(c.TryGet(@"C:\Data\Photos", out _));
        Assert.False(c.TryGet(@"C:\Data\Photos\2024", out _));
        Assert.True(c.TryGet(@"C:\Data\Music", out _));
        Assert.True(c.TryGet(@"C:\Data\Photos2", out _));
    }

    [Fact]
    public void Invalidate_a_cached_folder_itself()
    {
        var c = new FolderSizeCache();
        c.Set(@"C:\Data\Photos", 1);
        c.Set(@"C:\Data\Photos\2024", 1);
        c.Invalidate(@"C:\Data\Photos\");
        Assert.False(c.TryGet(@"C:\Data\Photos", out _));
        Assert.True(c.TryGet(@"C:\Data\Photos\2024", out _));
    }

    [Fact]
    public void Concurrent_use_is_safe()
    {
        var c = new FolderSizeCache();
        Parallel.For(0, 2000, i =>
        {
            c.Set($@"C:\D\{i % 50}", i);
            c.TryGet($@"C:\D\{(i + 7) % 50}", out _);
            if (i % 10 == 0) c.Invalidate($@"C:\D\{i % 50}\x");
        });
    }
}
