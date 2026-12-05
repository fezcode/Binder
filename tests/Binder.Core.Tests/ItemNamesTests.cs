using Binder.Core.Operations;

namespace Binder.Core.Tests;

public class ItemNamesTests
{
    private static Func<string, bool> Existing(params string[] names)
    {
        var set = new HashSet<string>(names.Select(n => Path.Combine(@"C:\D", n)), StringComparer.OrdinalIgnoreCase);
        return set.Contains;
    }

    [Fact]
    public void Preferred_name_when_free()
        => Assert.Equal("Stuff", ItemNames.UniqueChildName(@"C:\D", "Stuff", Existing("Other")));

    [Fact]
    public void Numbers_folders_from_2()
    {
        Assert.Equal("Stuff 2", ItemNames.UniqueChildName(@"C:\D", "Stuff", Existing("stuff")));
        Assert.Equal("Stuff 4", ItemNames.UniqueChildName(@"C:\D", "Stuff", Existing("Stuff", "Stuff 2", "Stuff 3")));
    }

    [Fact]
    public void Folders_treat_dots_as_part_of_the_name()
        => Assert.Equal("v1.2 2", ItemNames.UniqueChildName(@"C:\D", "v1.2", Existing("v1.2")));

    [Fact]
    public void Files_keep_their_extension()
    {
        Assert.Equal("a 2.txt", ItemNames.UniqueChildName(@"C:\D", "a.txt", Existing("a.txt"), isFolder: false));
        Assert.Equal("a 3.txt", ItemNames.UniqueChildName(@"C:\D", "a.txt", Existing("a.txt", "a 2.txt"), isFolder: false));
        Assert.Equal(".gitignore 2", ItemNames.UniqueChildName(@"C:\D", ".gitignore", Existing(".gitignore"), isFolder: false));
    }

    [Fact]
    public void New_folder_with_items_name()
        => Assert.Equal("New Folder With Items", ItemNames.NewFolderWithItems);
}
