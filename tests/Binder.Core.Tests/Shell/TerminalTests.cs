using Binder.Core.Shell;

namespace Binder.Core.Tests.Shell;

public class TerminalTests
{
    [Fact]
    public void WindowsTerminal_StartsInTheFolder_WithoutShellExecute()
    {
        var psi = Terminal.Command(TerminalChoice.WindowsTerminal, null, @"C:\Users\me\My Docs");
        Assert.Equal("wt.exe", psi.FileName);
        Assert.False(psi.UseShellExecute); // ArgumentList can't be used with shell execute (the bug: it threw)
        Assert.Equal(["-d", @"C:\Users\me\My Docs"], psi.ArgumentList);
        Assert.Equal(@"C:\Users\me\My Docs", psi.WorkingDirectory);
    }

    [Fact]
    public void WindowsTerminal_EscapesSemicolons_ItTreatsAsCommandSeparators()
    {
        var psi = Terminal.Command(TerminalChoice.WindowsTerminal, null, @"C:\a;b");
        Assert.Equal(["-d", @"C:\a\;b"], psi.ArgumentList);
    }

    [Theory]
    [InlineData(TerminalChoice.PowerShell7, "pwsh.exe")]
    [InlineData(TerminalChoice.WindowsPowerShell, "powershell.exe")]
    [InlineData(TerminalChoice.CommandPrompt, "cmd.exe")]
    public void Shells_StartInTheFolder(TerminalChoice choice, string exe)
    {
        var psi = Terminal.Command(choice, null, @"D:\Work");
        Assert.Equal(exe, psi.FileName);
        Assert.Equal(@"D:\Work", psi.WorkingDirectory);
        Assert.False(psi.UseShellExecute);
    }

    [Fact]
    public void Custom_SplitsTheProgram_AndFillsInThePath()
    {
        var psi = Terminal.Command(TerminalChoice.Custom, "\"C:\\Program Files\\Alacritty\\alacritty.exe\" --working-directory \"{path}\"", @"D:\My Work");
        Assert.Equal(@"C:\Program Files\Alacritty\alacritty.exe", psi.FileName);
        Assert.Equal("--working-directory \"D:\\My Work\"", psi.Arguments);
        Assert.Equal(@"D:\My Work", psi.WorkingDirectory);

        var bare = Terminal.Command(TerminalChoice.Custom, "wezterm start --cwd {path}", @"D:\Work");
        Assert.Equal("wezterm", bare.FileName);
        Assert.Equal(@"start --cwd D:\Work", bare.Arguments);
    }

    [Fact]
    public void Custom_Empty_FallsBackToWindowsTerminal() =>
        Assert.Equal("wt.exe", Terminal.Command(TerminalChoice.Custom, "  ", @"D:\Work").FileName);
}
