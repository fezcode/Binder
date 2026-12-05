using Binder.Core.Model;

namespace Binder.Core.Tests;

public class SelectionPatternTests
{
    [Theory]
    [InlineData("photo.jpg", "*.jpg", true)]
    [InlineData("PHOTO.JPG", "*.jpg", true)]
    [InlineData("photo.jpeg", "*.jpg", false)]
    [InlineData("photo.jpg", "photo.jpg", true)]
    [InlineData("photo.jpg", "photo", false)]
    [InlineData("a1.txt", "a?.txt", true)]
    [InlineData("a12.txt", "a?.txt", false)]
    [InlineData("a.txt", "a?.txt", false)]
    [InlineData("anything", "*", true)]
    [InlineData("", "*", true)]
    [InlineData("report-2024-final.docx", "report*final*", true)]
    [InlineData("report-2024.docx", "report*final*", false)]
    [InlineData("a.png", "*.jpg; *.png", true)]
    [InlineData("a.jpg", "*.jpg,*.png", true)]
    [InlineData("a.gif", "*.jpg; *.png", false)]
    [InlineData("a.png", "  *.png  ", true)]
    [InlineData("a+b(1).txt", "a+b(1).*", true)]
    [InlineData("abc", "a**c", true)]
    [InlineData("README", "*.*", false)]
    public void Matches(string name, string pattern, bool expected)
        => Assert.Equal(expected, SelectionPattern.Matches(name, pattern));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" ; , ")]
    public void Empty_pattern_matches_nothing(string pattern)
        => Assert.False(SelectionPattern.Matches("a.txt", pattern));
}
