using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

public class RemoteNamesTests
{
    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a\0b")]
    public void Invalid_RemoteNames(string n) => Assert.False(RemoteNames.IsValid(n));

    [Theory]
    [InlineData("report.pdf\nC:\\Users\\me\\.ssh")]
    [InlineData("a\rb")]
    [InlineData("tab\tname")]
    [InlineData("bell\u0007")]
    public void ControlCharacters_AreNeverValid(string n) => Assert.False(RemoteNames.IsValid(n));

    [Theory]
    [InlineData("report.pdf")]
    [InlineData(".bashrc")]
    [InlineData("a:b")]
    [InlineData(@"back\slash")]
    public void Valid_RemoteNames(string n) => Assert.True(RemoteNames.IsValid(n));

    [Theory]
    [InlineData("a:b")]
    [InlineData("x.")]
    [InlineData("x ")]
    [InlineData("CON")]
    [InlineData("con.txt")]
    [InlineData("COM1")]
    [InlineData("lpt9.log")]
    [InlineData("a*b")]
    [InlineData("q?")]
    [InlineData("tab\tname")]
    [InlineData(@"back\slash")]
    public void WindowsProblem_NamesTheReason(string n) => Assert.False(string.IsNullOrWhiteSpace(RemoteNames.WindowsProblem(n)));

    [Theory]
    [InlineData("report.pdf")]
    [InlineData(".bashrc")]
    [InlineData("CONSOLE.txt")]
    [InlineData("COM10")]
    public void WindowsProblem_IsNullForOrdinaryNames(string n) => Assert.Null(RemoteNames.WindowsProblem(n));

    [Theory]
    [InlineData("..")]
    [InlineData(@"..\x")]
    [InlineData(@"C:\Windows\x")]
    [InlineData(@"\\srv\s\x")]
    [InlineData("C:x")]
    [InlineData("a/b")]
    [InlineData("")]
    [InlineData("CON")]
    public void LocalTarget_NeverLeavesTheDestination(string n) => Assert.Null(RemoteNames.LocalTarget(@"D:\Dest", n));

    [Fact]
    public void LocalTarget_IsTheChildForAnOrdinaryName()
    {
        Assert.Equal(@"D:\Dest\report.pdf", RemoteNames.LocalTarget(@"D:\Dest", "report.pdf"));
        Assert.Equal(@"D:\Dest\.bashrc", RemoteNames.LocalTarget(@"D:\Dest\", ".bashrc"));
    }
}
