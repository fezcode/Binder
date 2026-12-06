using Binder.Core.Shell;

namespace Binder.Core.Tests.Shell;

public class TerminalTests
{
    private static System.Diagnostics.ProcessStartInfo Ok(TerminalChoice choice, string? custom, string folder)
    {
        Assert.True(Terminal.TryCommand(choice, custom, folder, out var psi, out var error), error);
        return psi!;
    }

    private static string Refused(string custom, string folder = @"D:\Work")
    {
        Assert.False(Terminal.TryCommand(TerminalChoice.Custom, custom, folder, out _, out var error));
        return error!;
    }

    [Fact]
    public void WindowsTerminal_StartsInTheFolder_WithoutShellExecute()
    {
        var psi = Ok(TerminalChoice.WindowsTerminal, null, @"C:\Users\me\My Docs");
        Assert.EndsWith("wt.exe", psi.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.False(psi.UseShellExecute); // ArgumentList can't be used with shell execute (the original bug: it threw)
        Assert.Equal(["-d", @"C:\Users\me\My Docs"], psi.ArgumentList);
        Assert.Equal(@"C:\Users\me\My Docs", psi.WorkingDirectory);
    }

    [Fact]
    public void WindowsTerminal_EscapesSemicolons_ItTreatsAsCommandSeparators() =>
        Assert.Equal(["-d", @"C:\a\;b"], Ok(TerminalChoice.WindowsTerminal, null, @"C:\a;b").ArgumentList);

    [Theory]
    [InlineData(TerminalChoice.WindowsPowerShell, "powershell.exe")]
    [InlineData(TerminalChoice.CommandPrompt, "cmd.exe")]
    public void BuiltInShells_AreRunFromSystem32_NeverFoundInTheCurrentFolder(TerminalChoice choice, string exe)
    {
        var psi = Ok(choice, null, @"D:\Work");
        Assert.True(Path.IsPathFullyQualified(psi.FileName));
        Assert.StartsWith(Environment.SystemDirectory, psi.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(exe, psi.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"D:\Work", psi.WorkingDirectory);
    }

    [Fact]
    public void EveryTerminal_GetsTheFolderAsBINDER_PATH() =>
        Assert.Equal(@"D:\Work", Ok(TerminalChoice.CommandPrompt, null, @"D:\Work").Environment["BINDER_PATH"]);

    // ---- Custom: {path} is one whole argument, however often it's used and whatever the folder is called ------

    [Fact]
    public void Custom_PathTwice_EachIsOneArgument()
    {
        var psi = Ok(TerminalChoice.Custom, @"""C:\Windows\System32\cmd.exe"" --a {path} --b ""{path}""", @"D:\My Work");
        Assert.Equal(["--a", @"D:\My Work", "--b", @"D:\My Work"], psi.ArgumentList);
    }

    [Fact]
    public void Custom_AFolderNameCannotAddArguments()
    {
        // Spaces and dashes in a folder name stay inside the one argument (raw text substitution split them).
        var psi = Ok(TerminalChoice.Custom, @"C:\Windows\System32\cmd.exe --cwd {path}", @"D:\x --run calc");
        Assert.Equal(["--cwd", @"D:\x --run calc"], psi.ArgumentList);
    }

    [Fact]
    public void Custom_DriveRoot_TrailingBackslash_DoesNotEatTheQuote()
    {
        var psi = Ok(TerminalChoice.Custom, @"C:\Windows\System32\cmd.exe --cwd ""{path}"" --title x", @"C:\");
        Assert.Equal(["--cwd", @"C:\", "--title", "x"], psi.ArgumentList);
    }

    [Fact]
    public void Custom_PathInsideAnArgument_IsKeptTogether() =>
        Assert.Equal(["--working-directory=D:\\My Work"],
            Ok(TerminalChoice.Custom, @"C:\Windows\System32\cmd.exe --working-directory={path}", @"D:\My Work").ArgumentList);

    [Fact]
    public void Custom_PathAsTheProgram_IsRefused() =>
        Assert.Contains("program", Refused(@"{path}\run.exe"));

    [Theory]
    [InlineData(@"cmd.exe /k cd /d {path}")]                         // cmd re-reads its command line: a&calc would run calc
    [InlineData(@"cmd /c ""cd {path} && dir""")]
    [InlineData(@"powershell.exe -NoExit -Command Set-Location ""{path}""")] // $(calc) or '; calc' in a folder name
    [InlineData(@"pwsh -c ""cd '{path}'""")]
    [InlineData(@"wsl.exe bash -c ""cd {path}""")]
    [InlineData(@"bash -c ""cd {path}""")]
    public void Custom_PathInsideShellCode_IsRefused_InFavourOfBINDER_PATH(string custom) =>
        Assert.Contains("BINDER_PATH", Refused(custom));

    [Theory]
    [InlineData(@"powershell.exe -NoExit Set-Location {path}")]           // Windows PowerShell runs loose arguments as -Command
    [InlineData(@"powershell -NoProfile -ExecutionPolicy Bypass cd {path}")]
    public void Custom_WindowsPowerShell_LooseArguments_AreCode(string custom) =>
        Assert.Contains("BINDER_PATH", Refused(custom));

    [Fact]
    public void Custom_WindowsPowerShell_ValuesAndFileArguments_AreNotCode()
    {
        Ok(TerminalChoice.Custom, @"powershell.exe -NoExit -ExecutionPolicy Bypass -WorkingDirectory {path}", @"D:\Work");
        Ok(TerminalChoice.Custom, @"powershell.exe -File C:\Tools\open.ps1 {path}", @"D:\Work"); // arguments to a script file
    }

    [Fact]
    public void Custom_WindowsTerminal_EscapesSemicolons_InThePath()
    {
        string wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
        if (!File.Exists(wt)) return; // Windows Terminal isn't installed here
        var psi = Ok(TerminalChoice.Custom, $"\"{wt}\" -d {{path}}", @"D:\a;calc");
        Assert.Equal(["-d", @"D:\a\;calc"], psi.ArgumentList); // wt reads a bare ";" as "new tab"
    }

    [Fact]
    public void Custom_ShellWithoutPathInCode_IsFine()
    {
        Ok(TerminalChoice.Custom, @"powershell.exe -NoExit -Command Set-Location $env:BINDER_PATH", @"D:\Work");
        Ok(TerminalChoice.Custom, @"powershell.exe -NoExit -WorkingDirectory {path}", @"D:\Work"); // a plain argument, not code
    }

    [Fact]
    public void Custom_ProgramIsFoundOnPath_NotInTheCurrentFolder()
    {
        using var t = new TempTree();
        string planted = Path.Combine(t.Root, "binder-planted-term.exe");
        File.WriteAllBytes(planted, [0x4D, 0x5A]); // looks like a program, sits in the current folder
        string before = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = t.Root;
            Assert.Contains("find", Refused("binder-planted-term --cwd {path}"));
        }
        finally { Environment.CurrentDirectory = before; }
        Assert.EndsWith(@"System32\cmd.exe", Ok(TerminalChoice.Custom, "cmd.exe", @"D:\Work").FileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Custom_Empty_FallsBackToWindowsTerminal() =>
        Assert.EndsWith("wt.exe", Ok(TerminalChoice.Custom, "  ", @"D:\Work").FileName, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Custom_UnclosedQuote_IsRefused() =>
        Assert.Contains("quote", Refused(@"""C:\Tools\term.exe --cwd {path}"));
}
