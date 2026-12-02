using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

public class NamesTests
{
    private static readonly Func<string, bool> none = _ => false;

    [Fact]
    public void CopyName_FirstAndNumbered()
    {
        Assert.Equal("a - Copy.txt", Names.CopyName("a.txt", none));
        Assert.Equal("a - Copy (2).txt", Names.CopyName("a.txt", n => n == "a - Copy.txt"));
        Assert.Equal("a - Copy (3).txt", Names.CopyName("a.txt", n => n is "a - Copy.txt" or "a - Copy (2).txt"));
        Assert.Equal("Docs - Copy", Names.CopyName("Docs", none));
    }

    [Fact]
    public void KeepBothName_Numbered()
    {
        Assert.Equal("a (2).txt", Names.KeepBothName("a.txt", none));
        Assert.Equal("a (3).txt", Names.KeepBothName("a.txt", n => n == "a (2).txt"));
        Assert.Equal("Docs (2)", Names.KeepBothName("Docs", none));
    }

    [Fact]
    public void NewItemName_FirstAndNumbered()
    {
        Assert.Equal("New folder", Names.NewItemName("New folder", "", none));
        Assert.Equal("New folder (2)", Names.NewItemName("New folder", "", n => n == "New folder"));
        Assert.Equal("New Text Document.txt", Names.NewItemName("New Text Document", ".txt", none));
    }

    [Fact]
    public void Validate_RejectsInvalidNames()
    {
        using var t = new TempTree();
        t.File("taken.txt");
        string dir = t.Root;
        Assert.NotNull(Names.Validate("", dir, "a.txt"));
        Assert.NotNull(Names.Validate("   ", dir, "a.txt"));
        Assert.NotNull(Names.Validate("CON", dir, "a.txt"));
        Assert.NotNull(Names.Validate("con.txt", dir, "a.txt"));
        Assert.NotNull(Names.Validate("LPT1", dir, "a.txt"));
        Assert.NotNull(Names.Validate("trailing.", dir, "a.txt"));
        Assert.NotNull(Names.Validate("trailing ", dir, "a.txt"));
        Assert.NotNull(Names.Validate("a/b", dir, "a.txt"));
        Assert.NotNull(Names.Validate("a:b", dir, "a.txt"));
        Assert.NotNull(Names.Validate(new string('x', 256), dir, "a.txt"));
        Assert.NotNull(Names.Validate("taken.txt", dir, "a.txt"));
        Assert.NotNull(Names.Validate("TAKEN.TXT", dir, "a.txt"));
    }

    [Fact]
    public void Validate_AllowsGoodNames()
    {
        using var t = new TempTree();
        t.File("a.txt");
        Assert.Null(Names.Validate("A.TXT", t.Root, "a.txt")); // case-only rename of itself
        Assert.Null(Names.Validate("fine name.md", t.Root, "a.txt"));
        Assert.Null(Names.Validate(".gitignore", t.Root, null));
        Assert.Null(Names.Validate("console.log", t.Root, null)); // only exact device names are reserved
    }
}
