using System.IO.Compression;
using Binder.Core.Model;
using Binder.Core.Places;
using Binder.Core.Shell;

namespace Binder.Core.Tests.Places;

public class ZipReaderTests
{
    private static string MakeZip(TempTree t)
    {
        string zip = Path.Combine(t.Root, "pack.zip");
        using var a = ZipFile.Open(zip, ZipArchiveMode.Create);
        void Add(string name, string text) { using var w = new StreamWriter(a.CreateEntry(name).Open()); w.Write(text); }
        Add("readme.txt", "hello");
        Add("docs/guide.md", "# guide");
        Add("docs/deep/notes.txt", "deep");
        a.CreateEntry("empty/"); // an explicit empty folder entry
        return zip;
    }

    [Fact]
    public void Zip_Root_ListsTopLevelFilesAndFolders()
    {
        using var t = new TempTree();
        string zip = MakeZip(t);
        var r = ZipReader.Read(zip, "");
        Assert.Equal(ReadStatus.Ok, r.Status);
        Assert.Equal(["docs", "empty", "readme.txt"], r.Entries.Select(e => e.Name).Order());
        var docs = r.Entries.Single(e => e.Name == "docs");
        Assert.True(docs.IsFolder);
        Assert.Equal(Path.Combine(zip, "docs"), docs.Path);
        Assert.Equal(5, r.Entries.Single(e => e.Name == "readme.txt").Size);
    }

    [Fact]
    public void Zip_Inner_ListsChildren()
    {
        using var t = new TempTree();
        var r = ZipReader.Read(MakeZip(t), "docs");
        Assert.Equal(["deep", "guide.md"], r.Entries.Select(e => e.Name).Order());
    }

    [Fact]
    public void Zip_Corrupt_ReturnsError()
    {
        using var t = new TempTree();
        string bad = t.File("bad.zip", 100);
        var r = ZipReader.Read(bad, "");
        Assert.Equal(ReadStatus.Error, r.Status);
        Assert.False(string.IsNullOrEmpty(r.Message));
    }

    [Fact]
    public async Task Zip_ExtractForOpen_WritesTempFile()
    {
        using var t = new TempTree();
        string zip = MakeZip(t);
        string path = await ZipReader.ExtractForOpenAsync(Path.Combine(zip, "docs", "guide.md"), default);
        Assert.Equal("# guide", File.ReadAllText(path));
        Assert.Equal("guide.md", Path.GetFileName(path));
    }

    [Fact]
    public async Task Zip_ExtractAll_NewUniqueFolder()
    {
        using var t = new TempTree();
        string zip = MakeZip(t);
        t.Dir("pack"); // the obvious name is taken
        string folder = await ZipReader.ExtractAllAsync(zip, default);
        Assert.Equal(Path.Combine(t.Root, "pack (2)"), folder);
        Assert.True(File.Exists(Path.Combine(folder, "docs", "deep", "notes.txt")));
        Assert.True(Directory.Exists(Path.Combine(folder, "empty")));
    }

    [Fact]
    public async Task LocationReader_ReadsZipLocations()
    {
        using var t = new TempTree();
        string zip = MakeZip(t);
        var r = await new LocationReader(new FolderReader(new KindProvider())).ReadAsync(Path.Combine(zip, "docs"), false, default);
        Assert.Contains(r.Entries, e => e.Name == "guide.md");
    }
}
