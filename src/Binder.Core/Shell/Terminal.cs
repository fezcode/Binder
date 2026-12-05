using System.Diagnostics;

namespace Binder.Core.Shell;

public enum TerminalChoice { WindowsTerminal, PowerShell7, WindowsPowerShell, CommandPrompt, Custom }

/// <summary>
/// "Open in Terminal": how to start the chosen terminal in a folder. Every choice also gets the folder as its
/// working directory. Custom is a command line whose <c>{path}</c> is replaced by the folder (quote it yourself:
/// <c>"C:\Tools\alacritty.exe" --working-directory "{path}"</c>).
/// </summary>
public static class Terminal
{
    public static string Title(TerminalChoice c) => c switch
    {
        TerminalChoice.WindowsTerminal => "Windows Terminal",
        TerminalChoice.PowerShell7 => "PowerShell 7",
        TerminalChoice.WindowsPowerShell => "Windows PowerShell",
        TerminalChoice.CommandPrompt => "Command Prompt",
        _ => "Custom",
    };

    public static ProcessStartInfo Command(TerminalChoice choice, string? custom, string folder)
    {
        var psi = new ProcessStartInfo { UseShellExecute = false, WorkingDirectory = folder };
        switch (choice)
        {
            case TerminalChoice.PowerShell7: psi.FileName = "pwsh.exe"; break;
            case TerminalChoice.WindowsPowerShell: psi.FileName = "powershell.exe"; break;
            case TerminalChoice.CommandPrompt: psi.FileName = "cmd.exe"; break;
            case TerminalChoice.Custom when !string.IsNullOrWhiteSpace(custom):
                var (program, rest) = Split(custom.Trim());
                psi.FileName = program;
                psi.Arguments = rest.Replace("{path}", folder, StringComparison.OrdinalIgnoreCase);
                break;
            default:
                psi.FileName = "wt.exe";
                psi.ArgumentList.Add("-d");
                psi.ArgumentList.Add(folder.Replace(";", "\\;")); // wt treats ";" as "new tab"
                break;
        }
        return psi;
    }

    /// <summary>The program (quoted or not) and the rest of a command line.</summary>
    private static (string Program, string Arguments) Split(string line)
    {
        if (line.StartsWith('"'))
        {
            int close = line.IndexOf('"', 1);
            if (close > 0) return (line[1..close], line[(close + 1)..].Trim());
        }
        int space = line.IndexOf(' ');
        return space < 0 ? (line, "") : (line[..space], line[(space + 1)..].Trim());
    }
}
