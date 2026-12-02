using System.IO.Compression;
using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

[Collection(DiskHeavy.Name)] // the clipboard is global: keep these tests from running alongside each other
public class FileClipboardTests : IDisposable
{
    private readonly string? savedText = FileClipboard.GetTextForTests();

    public void Dispose() => FileClipboard.SetTextForTests(savedText);

    [Fact]
    public void Clipboard_RoundTrip_Copy()
    {
        Assert.True(FileClipboard.SetFiles([@"C:\x\a.txt", @"C:\x\b"], cut: false));
        Assert.True(FileClipboard.HasFiles());
        var got = FileClipboard.GetFiles();
        Assert.NotNull(got);
        Assert.Equal([@"C:\x\a.txt", @"C:\x\b"], got!.Value.Paths);
        Assert.False(got.Value.Cut);
    }

    [Fact]
    public void Clipboard_RoundTrip_Cut() => Assert.True(Set(cut: true)!.Value.Cut);

    [Fact]
    public void Clipboard_UnicodePaths()
    {
        FileClipboard.SetFiles([@"C:\x\Café ☕.txt"], cut: false);
        Assert.Equal(@"C:\x\Café ☕.txt", Assert.Single(FileClipboard.GetFiles()!.Value.Paths));
    }

    [Fact]
    public void Clipboard_TextOnly_HasNoFiles()
    {
        FileClipboard.SetTextForTests("just text");
        Assert.False(FileClipboard.HasFiles());
        Assert.Null(FileClipboard.GetFiles());
    }

    private static (IReadOnlyList<string> Paths, bool Cut)? Set(bool cut)
    {
        FileClipboard.SetFiles([@"C:\x\a.txt"], cut);
        return FileClipboard.GetFiles();
    }
}

public class ZipMakerTests
{
    [Fact]
    public async Task Zip_SingleFolder_NamedAfterIt()
    {
        using var t = new TempTree();
        string docs = t.Dir("Docs"); t.File(@"Docs\a.txt", 5); t.File(@"Docs\sub\b.txt", 5);
        string zip = await ZipMaker.CreateAsync([docs], t.Root, null, default);
        Assert.Equal(Path.Combine(t.Root, "Docs.zip"), zip);
        using var archive = ZipFile.OpenRead(zip);
        Assert.Contains(archive.Entries, e => e.FullName == "Docs/a.txt");
        Assert.Contains(archive.Entries, e => e.FullName == "Docs/sub/b.txt");
    }

    [Fact]
    public async Task Zip_SingleFile_NamedAfterIt()
    {
        using var t = new TempTree();
        string a = t.File("report.txt", 5);
        Assert.Equal(Path.Combine(t.Root, "report.zip"), await ZipMaker.CreateAsync([a], t.Root, null, default));
    }

    [Fact]
    public async Task Zip_Multiple_IsArchiveZip_AndUniquified()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"), b = t.File("b.txt");
        t.File("Archive.zip");
        string zip = await ZipMaker.CreateAsync([a, b], t.Root, null, default);
        Assert.Equal(Path.Combine(t.Root, "Archive (2).zip"), zip);
        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(["a.txt", "b.txt"], archive.Entries.Select(e => e.FullName).Order());
    }

    [Fact]
    public async Task Zip_Cancelled_LeavesNoFile()
    {
        using var t = new TempTree();
        string a = t.File("a.txt", 10);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ZipMaker.CreateAsync([a], t.Root, null, cts.Token));
        Assert.False(File.Exists(Path.Combine(t.Root, "a.zip")));
    }
}
