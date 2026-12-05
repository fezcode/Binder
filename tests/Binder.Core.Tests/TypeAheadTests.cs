using System.Globalization;
using Binder.Core.Model;
using Binder.Core.Polish;

namespace Binder.Core.Tests;

public class TypeAheadTests
{
    private static readonly string?[] Names = ["Images", "index.html", null /* a note row */, "Invoices", "notes.txt", "ılık.txt"];

    [Fact]
    public void Find_FirstMatch_FromTheTop_WhenNothingIsSelected() =>
        Assert.Equal(0, TypeAhead.Find(Names, -1, "i"));

    [Fact]
    public void Find_SameLetterAgain_CyclesToTheNextMatch_SkippingNotes()
    {
        Assert.Equal(1, TypeAhead.Find(Names, 0, "i"));
        Assert.Equal(3, TypeAhead.Find(Names, 1, "i")); // index 2 is a note row
        Assert.Equal(0, TypeAhead.Find(Names, 3, "i")); // wraps round
    }

    [Fact]
    public void Find_LongerPrefix_SearchesFromTheSelectedRow() =>
        Assert.Equal(3, TypeAhead.Find(Names, 3, "inv"));

    [Fact]
    public void Find_NoMatch_IsMinusOne() => Assert.Equal(-1, TypeAhead.Find(Names, 0, "zz"));

    [Fact]
    public void Matches_IgnoresCase_EvenUnderTurkishRules()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            // Under Turkish rules "i" and "I" are different letters; typing either must still find both names.
            Assert.True(TypeAhead.Matches("Images", "i"));
            Assert.True(TypeAhead.Matches("index.html", "I"));
            Assert.True(TypeAhead.Matches("ılık.txt", "ı")); // the dotless i still works for itself
            Assert.Equal(0, TypeAhead.Find(Names, -1, "I"));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void TextPreview_CanReadMoreThanTheDefault_ForQuickLook()
    {
        using var t = new TempTree();
        string path = t.File("big.txt", 0);
        File.WriteAllText(path, new string('a', 200_000));
        Assert.Equal(65_536, TextPreview.Read(path)!.Length);
        Assert.Equal(200_000, TextPreview.Read(path, 1_000_000)!.Length);
    }
}
