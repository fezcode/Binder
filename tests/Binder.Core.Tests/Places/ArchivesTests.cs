using Binder.Core.Places;

namespace Binder.Core.Tests.Places;

[Collection(DiskHeavy.Name)]
public class ArchivesTests
{
    [Theory]
    [InlineData("a.zip", true)]
    [InlineData("a.7Z", true)]
    [InlineData("a.rar", true)]
    [InlineData("a.tar", true)]
    [InlineData("a.tgz", true)]
    [InlineData("a.gz", true)]
    [InlineData("a.bz2", true)]
    [InlineData("a.xz", true)]
    [InlineData("a.TAR.GZ", true)]
    [InlineData("a.tar.bz2", true)]
    [InlineData("a.tar.xz", true)]
    [InlineData("a.txt", false)]
    [InlineData("zip", false)]
    [InlineData("a.zipx", false)]
    public void IsArchive_KnowsTheExtensions(string name, bool expected) =>
        Assert.Equal(expected, Archives.IsArchive(Path.Combine(@"C:\x", name)));

    private static (string Parent, string Folder) MakeSource(TempTree t, string unicodeName = "çafé.txt")
    {
        string parent = t.Dir("src");
        string folder = Path.Combine(parent, "photos");
        Directory.CreateDirectory(Path.Combine(folder, "nested"));
        File.WriteAllText(Path.Combine(folder, "nested", "deep.txt"), "deep");
        File.WriteAllText(Path.Combine(folder, unicodeName), "unicode");
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        File.WriteAllText(Path.Combine(parent, "loose.txt"), "loose");
        return (parent, folder);
    }

    // Windows' bsdtar (used for 7z) can't handle names outside the ANSI code page, so 7z gets a Latin-1 name.
    public static TheoryData<ArchiveFormat, string, string> Formats => new()
    {
        { ArchiveFormat.TarGz, "out.tar.gz", "çafé ☕ 日本.txt" },
        { ArchiveFormat.Zip, "out.zip", "çafé ☕ 日本.txt" },
        { ArchiveFormat.SevenZip, "out.7z", "çafé ü.txt" },
    };

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task Create_ThenExtract_RoundTrips(ArchiveFormat format, string archiveName, string unicodeName)
    {
        using var t = new TempTree();
        var (parent, folder) = MakeSource(t, unicodeName);
        string archive = Path.Combine(t.Dir("out"), archiveName);
        var items = new[] { folder, Path.Combine(parent, "loose.txt") };

        if (!Archives.CanCreate(format))
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => Archives.CreateAsync(items, archive, format, default));
            return;
        }

        await Archives.CreateAsync(items, archive, format, default);
        Assert.True(File.Exists(archive));

        string extracted = await Archives.ExtractAsync(archive, default);
        Assert.Equal(Path.Combine(t.Root, "out", "out"), extracted);
        Assert.Equal("deep", File.ReadAllText(Path.Combine(extracted, "photos", "nested", "deep.txt")));
        Assert.Equal("unicode", File.ReadAllText(Path.Combine(extracted, "photos", unicodeName)));
        Assert.True(Directory.Exists(Path.Combine(extracted, "photos", "empty")));
        Assert.Equal("loose", File.ReadAllText(Path.Combine(extracted, "loose.txt")));
        // The sources were only read.
        Assert.True(File.Exists(Path.Combine(parent, "loose.txt")));
    }

    [Fact]
    public async Task Extract_NameTaken_GetsANumber()
    {
        using var t = new TempTree();
        var (parent, _) = MakeSource(t);
        string archive = Path.Combine(t.Root, "photos.tar.gz");
        await Archives.CreateAsync(new[] { Path.Combine(parent, "loose.txt") }, archive, ArchiveFormat.TarGz, default);
        string taken = t.Dir("photos");
        File.WriteAllText(Path.Combine(taken, "keep.txt"), "mine");

        string first = await Archives.ExtractAsync(archive, default);
        string second = await Archives.ExtractAsync(archive, default);

        Assert.Equal(Path.Combine(t.Root, "photos 2"), first);
        Assert.Equal(Path.Combine(t.Root, "photos 3"), second);
        Assert.Equal(new[] { Path.Combine(taken, "keep.txt") }, Directory.GetFileSystemEntries(taken));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(taken, "keep.txt")));
        Assert.True(File.Exists(Path.Combine(first, "loose.txt")));
    }

    [Fact]
    public async Task Create_DestinationExists_Throws()
    {
        using var t = new TempTree();
        var (parent, _) = MakeSource(t);
        string archive = t.File("taken.zip");
        File.WriteAllText(archive, "precious");

        await Assert.ThrowsAsync<IOException>(() =>
            Archives.CreateAsync(new[] { Path.Combine(parent, "loose.txt") }, archive, ArchiveFormat.Zip, default));
        Assert.Equal("precious", File.ReadAllText(archive));
    }

    [Fact]
    public async Task Create_ItemsFromDifferentFolders_Throws()
    {
        using var t = new TempTree();
        string a = t.File("one/a.txt", 3);
        string b = t.File("two/b.txt", 3);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Archives.CreateAsync(new[] { a, b }, Path.Combine(t.Root, "x.zip"), ArchiveFormat.Zip, default));
        Assert.False(File.Exists(Path.Combine(t.Root, "x.zip")));
    }

    [Fact]
    public async Task Extract_PlainGz_GivesTheSingleFile()
    {
        using var t = new TempTree();
        string archive = Path.Combine(t.Root, "note.txt.gz");
        using (var gz = new System.IO.Compression.GZipStream(File.Create(archive), System.IO.Compression.CompressionLevel.Optimal))
            gz.Write("hello\nworld\n"u8);

        string folder = await Archives.ExtractAsync(archive, default);

        Assert.Equal(Path.Combine(t.Root, "note.txt"), folder);
        Assert.Equal(new[] { Path.Combine(folder, "note.txt") }, Directory.GetFileSystemEntries(folder));
        Assert.Equal("hello\nworld\n", File.ReadAllText(Path.Combine(folder, "note.txt")));
    }

    [Fact]
    public async Task Extract_TarNamedGz_IsExtractedAsATar()
    {
        using var t = new TempTree();
        var (parent, _) = MakeSource(t);
        string tgz = Path.Combine(t.Root, "made.tar.gz");
        await Archives.CreateAsync(new[] { Path.Combine(parent, "loose.txt") }, tgz, ArchiveFormat.TarGz, default);
        string archive = Path.Combine(t.Root, "bundle.gz");
        File.Move(tgz, archive);

        string folder = await Archives.ExtractAsync(archive, default);

        Assert.Equal(new[] { Path.Combine(folder, "loose.txt") }, Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public async Task Extract_ZipEntryEscapingTheFolder_IsRefused()
    {
        using var t = new TempTree();
        string archive = Path.Combine(t.Dir("inner"), "evil.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("../escaped.txt").Open()))
            w.Write("gotcha");

        await Assert.ThrowsAsync<IOException>(() => Archives.ExtractAsync(archive, default));
        Assert.False(File.Exists(Path.Combine(t.Root, "escaped.txt")));
        Assert.False(Directory.Exists(Path.Combine(t.Root, "inner", "evil")));
    }

    [Fact]
    public async Task Extract_TarBz2_GoesThroughWindowsTar()
    {
        using var t = new TempTree();
        File.WriteAllText(t.File("src/hello.txt"), "hi");
        string archive = Path.Combine(t.Root, "bundle.tar.bz2");
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe")) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-cjf", archive, "-C", Path.Combine(t.Root, "src"), "hello.txt" }) psi.ArgumentList.Add(a);
        using (var p = System.Diagnostics.Process.Start(psi)!) p.WaitForExit();

        string folder = await Archives.ExtractAsync(archive, default);
        Assert.Equal(Path.Combine(t.Root, "bundle"), folder);
        Assert.Equal("hi", File.ReadAllText(Path.Combine(folder, "hello.txt")));
    }

    [Fact]
    public async Task Extract_CorruptArchiveViaTar_ThrowsWithTarsMessage()
    {
        using var t = new TempTree();
        string archive = Path.Combine(t.Root, "broken.7z");
        File.WriteAllBytes(archive, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 1, 2, 3, 4, 5, 6, 7, 8]);

        var ex = await Assert.ThrowsAsync<IOException>(() => Archives.ExtractAsync(archive, default));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.Equal(new[] { archive }, Directory.GetFileSystemEntries(t.Root));
    }

    [Fact]
    public async Task Extract_CorruptArchive_ThrowsAndLeavesNoFolder()
    {
        using var t = new TempTree();
        string archive = Path.Combine(t.Root, "broken.tar.gz");
        var junk = new byte[4096];
        new Random(7).NextBytes(junk);
        junk[0] = 0x1f; junk[1] = 0x8b; // gzip magic, then garbage
        File.WriteAllBytes(archive, junk);

        var ex = await Assert.ThrowsAsync<IOException>(() => Archives.ExtractAsync(archive, default));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.False(Directory.Exists(Path.Combine(t.Root, "broken")));
        Assert.Equal(new[] { archive }, Directory.GetFileSystemEntries(t.Root));
    }

    [Fact]
    public void ExtractFolderFor_names_the_folder_extract_will_make()
    {
        string root = Directory.CreateTempSubdirectory("binder-extract-name-").FullName;
        try
        {
            Assert.Equal(Path.Combine(root, "photos"), Archives.ExtractFolderFor(Path.Combine(root, "photos.tar.gz")));
            Directory.CreateDirectory(Path.Combine(root, "photos"));
            Assert.Equal(Path.Combine(root, "photos 2"), Archives.ExtractFolderFor(Path.Combine(root, "photos.zip")));
        }
        finally { Directory.Delete(root, true); }
    }
}
