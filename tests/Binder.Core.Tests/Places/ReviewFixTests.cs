using System.Diagnostics;
using System.IO.Compression;
using Binder.Core.Places;

namespace Binder.Core.Tests.Places;

public class ReviewFixTests
{
    private const string Zone = "[ZoneTransfer]\r\nZoneId=3\r\n";

    private static string DownloadedZip(TempTree t)
    {
        string src = t.Dir("src");
        File.WriteAllText(Path.Combine(src, "run.cmd"), "echo hi");
        Directory.CreateDirectory(Path.Combine(src, "inner"));
        File.WriteAllText(Path.Combine(src, "inner", "doc.txt"), "x");
        string zip = Path.Combine(t.Root, "pack.zip");
        ZipFile.CreateFromDirectory(src, zip);
        File.WriteAllText(zip + ":Zone.Identifier", Zone); // as a browser download would have it
        return zip;
    }

    [Fact]
    public async Task ExtractForOpen_KeepsMarkOfTheWeb()
    {
        using var t = new TempTree();
        string zip = DownloadedZip(t);
        string extracted = await ZipReader.ExtractForOpenAsync(Path.Combine(zip, "run.cmd"), default);
        Assert.Equal(Zone, File.ReadAllText(extracted + ":Zone.Identifier"));
    }

    [Fact]
    public async Task ExtractAll_KeepsMarkOfTheWeb_OnEveryFile()
    {
        using var t = new TempTree();
        string zip = DownloadedZip(t);
        string folder = await ZipReader.ExtractAllAsync(zip, default);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            Assert.Equal(Zone, File.ReadAllText(file + ":Zone.Identifier"));
    }

    [Fact]
    public async Task ContextMenuExtract_Zip_KeepsMarkOfTheWeb_OnEveryFile()
    {
        using var t = new TempTree();
        string zip = DownloadedZip(t);
        string folder = await Archives.ExtractAsync(zip, default);
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList();
        Assert.Equal(2, files.Count);
        foreach (var file in files) Assert.Equal(Zone, File.ReadAllText(file + ":Zone.Identifier"));
    }

    [Fact]
    public async Task ContextMenuExtract_Tar_KeepsMarkOfTheWeb_OnEveryFile()
    {
        using var t = new TempTree();
        string src = t.Dir("tsrc");
        File.WriteAllText(Path.Combine(src, "run.cmd"), "echo hi");
        string tar = Path.Combine(t.Root, "pack.tar");
        System.Formats.Tar.TarFile.CreateFromDirectory(src, tar, includeBaseDirectory: false);
        File.WriteAllText(tar + ":Zone.Identifier", Zone);
        string folder = await Archives.ExtractAsync(tar, default);
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList();
        Assert.Single(files);
        Assert.Equal(Zone, File.ReadAllText(files[0] + ":Zone.Identifier"));
    }

    [Fact]
    public async Task Extract_FromLocalZip_AddsNoMark()
    {
        using var t = new TempTree();
        string zip = DownloadedZip(t);
        File.Delete(zip + ":Zone.Identifier");
        string extracted = await ZipReader.ExtractForOpenAsync(Path.Combine(zip, "run.cmd"), default);
        Assert.False(File.Exists(extracted + ":Zone.Identifier"));
    }

    [Fact]
    public void KindOf_PathWithoutZip_DoesNoDiskIo()
    {
        // An unreachable share: any existence check would block for seconds.
        var sw = Stopwatch.StartNew();
        Assert.Equal(LocationKind.Folder, Location.KindOf(@"\\192.0.2.1\share\folder\sub"));
        Assert.True(sw.ElapsedMilliseconds < 300, $"took {sw.ElapsedMilliseconds} ms");
    }
}
