using Binder.Core.Model;
using Binder.Core.Settings;

namespace Binder.Core.Tests;

public class ViewOptionsTests
{
    private static FileEntry F(string name, bool folder) => new(@"C:\x\" + name, name, folder, folder ? null : 1, DateTime.Now, folder ? "Folder" : "File", false);

    [Fact]
    public void FoldersFirst_IsTheDefault()
    {
        var spec = SortSpec.Default;
        Assert.True(spec.FoldersFirst);
        Assert.True(spec.Compare(F("zeta", true), F("alpha.txt", false)) < 0);
    }

    [Fact]
    public void FoldersMixedIn_SortsByNameOnly()
    {
        var spec = SortSpec.Default with { FoldersFirst = false };
        Assert.True(spec.Compare(F("zeta", true), F("alpha.txt", false)) > 0);
        Assert.True(spec.Compare(F("alpha", true), F("beta.txt", false)) < 0);
    }

    [Fact]
    public void OldSettingsWithoutFoldersFirst_KeepFoldersOnTop()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        File.WriteAllText(file, """{ "Sort": { "Column": "Size", "Ascending": false } }""");
        var s = BinderSettings.Load(file);
        Assert.Equal(new SortSpec(SortColumn.Size, false), s.Sort);
        Assert.True(s.Sort.FoldersFirst);
    }

    [Fact]
    public void Settings_ShowExtensions_DefaultsOn_AndRoundTrips()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        Assert.True(new BinderSettings().ShowExtensions);
        new BinderSettings { ShowExtensions = false }.Save(file);
        Assert.False(BinderSettings.Load(file).ShowExtensions);
    }

    [Theory]
    [InlineData("report.pdf", false, false, "report")]
    [InlineData("report.pdf", false, true, "report.pdf")]
    [InlineData("archive.tar.gz", false, false, "archive.tar")]
    [InlineData(".gitignore", false, false, ".gitignore")] // nothing left without the dot part
    [InlineData("My.Folder", true, false, "My.Folder")]    // folders keep their whole name
    public void DisplayName_HidesOnlyFileExtensions(string name, bool folder, bool show, string expected) =>
        Assert.Equal(expected, Binder.Core.Formatting.DisplayNames.Display(name, folder, show));
}
