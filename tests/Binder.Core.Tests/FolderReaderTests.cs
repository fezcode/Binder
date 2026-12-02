using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Binder.Core.Model;
using Binder.Core.Shell;

namespace Binder.Core.Tests;

[Collection(DiskHeavy.Name)]
public class FolderReaderTests
{
    private static readonly FolderReader reader = new(new KindProvider());

    [Fact]
    public async Task Read_ListsFilesAndFolders()
    {
        using var t = new TempTree();
        t.Dir("PROJ-400");
        t.File("monitor.json", 1024);
        var r = await reader.ReadAsync(t.Root, false, default);
        Assert.Equal(ReadStatus.Ok, r.Status);
        var f = r.Entries.Single(e => e.Name == "monitor.json");
        Assert.Equal(1024, f.Size);
        Assert.False(f.IsFolder);
        Assert.False(string.IsNullOrEmpty(f.Kind));
        Assert.Equal(Path.Combine(t.Root, "monitor.json"), f.Path);
        var d = r.Entries.Single(e => e.Name == "PROJ-400");
        Assert.True(d.IsFolder);
        Assert.Equal("Folder", d.Kind);
        Assert.Null(d.Size);
    }

    [Fact]
    public async Task Read_HidesHiddenUnlessAsked()
    {
        using var t = new TempTree();
        string h = t.File("secret.txt");
        File.SetAttributes(h, FileAttributes.Hidden);
        Assert.DoesNotContain((await reader.ReadAsync(t.Root, false, default)).Entries, e => e.Name == "secret.txt");
        var shown = (await reader.ReadAsync(t.Root, true, default)).Entries.Single(e => e.Name == "secret.txt");
        Assert.True(shown.IsHidden);
    }

    [Fact]
    public async Task Read_AccessDenied_ReturnsDeniedResult()
    {
        using var t = new TempTree();
        var dir = new DirectoryInfo(t.Dir("locked"));
        t.File(@"locked\inside.txt");
        var me = WindowsIdentity.GetCurrent().User!;
        var deny = new FileSystemAccessRule(me, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var acl = dir.GetAccessControl();
        acl.AddAccessRule(deny);
        dir.SetAccessControl(acl);
        try
        {
            var r = await reader.ReadAsync(dir.FullName, false, default);
            Assert.Equal(ReadStatus.AccessDenied, r.Status);
            Assert.Empty(r.Entries);
        }
        finally
        {
            acl.RemoveAccessRule(deny);
            dir.SetAccessControl(acl);
        }
    }

    [Fact]
    public async Task Read_Missing_ReturnsNotFound()
    {
        using var t = new TempTree();
        var r = await reader.ReadAsync(Path.Combine(t.Root, "gone"), false, default);
        Assert.Equal(ReadStatus.NotFound, r.Status);
        Assert.Empty(r.Entries);
    }

    [Fact]
    public async Task Read_LongPath_Works()
    {
        using var t = new TempTree();
        string rel = "";
        while (Path.Combine(t.Root, rel).Length < 320) rel = Path.Combine(rel, "a-fairly-long-folder-name");
        t.File(Path.Combine(rel, "deep.txt"), 5);
        var r = await reader.ReadAsync(Path.Combine(t.Root, rel), false, default);
        Assert.Equal(ReadStatus.Ok, r.Status);
        Assert.Equal(5, r.Entries.Single().Size);
    }

    [Fact]
    public async Task Read_NoExtension_KindIsFile()
    {
        using var t = new TempTree();
        t.File("Makefile");
        var r = await reader.ReadAsync(t.Root, false, default);
        Assert.Equal("File", r.Entries.Single().Kind);
    }

    [Fact]
    public async Task Read_TenThousandFiles_UnderOneSecond()
    {
        using var t = new TempTree();
        for (int i = 0; i < 10_000; i++) File.WriteAllBytes(Path.Combine(t.Root, $"f{i}.txt"), []);
        await reader.ReadAsync(t.Root, false, default); // warm
        var sw = Stopwatch.StartNew();
        var r = await reader.ReadAsync(t.Root, false, default);
        sw.Stop();
        Assert.Equal(10_000, r.Entries.Count);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Read_Cancelled_Throws()
    {
        using var t = new TempTree();
        t.File("a.txt");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(t.Root, false, cts.Token));
    }
}
