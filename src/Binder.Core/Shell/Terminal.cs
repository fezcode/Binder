using System.Diagnostics;

namespace Binder.Core.Shell;

public enum TerminalChoice { WindowsTerminal, PowerShell7, WindowsPowerShell, CommandPrompt, Custom }

/// <summary>
/// "Open in Terminal": how to start the chosen terminal in a folder, safely whatever the folder is called.
/// <list type="bullet">
/// <item>Every terminal starts with the folder as its working directory and as the <c>BINDER_PATH</c> variable.</item>
/// <item>Programs are run by full path: built-ins from their system locations, custom ones found on PATH (never in the
/// current folder, where a planted <c>cmd.exe</c> could be waiting).</item>
/// <item>A custom command is split into arguments first, as Windows splits command lines, and <c>{path}</c> is filled in
/// inside each argument; each is then passed as exactly one argument, so a folder name can't add or break any.</item>
/// <item><c>{path}</c> is refused as the program, and inside code a shell would run (<c>cmd /k</c>, <c>pwsh -Command</c>,
/// <c>bash -c</c>…), where folder names like <c>a&amp;calc</c> or <c>$(calc)</c> would run commands. Use the
/// <c>BINDER_PATH</c> variable there (<c>$env:BINDER_PATH</c>, <c>"$BINDER_PATH"</c>, <c>"!BINDER_PATH!"</c>).</item>
/// </list>
/// </summary>
public static class Terminal
{
    public const string PathVariable = "BINDER_PATH";

    public static string Title(TerminalChoice c) => c switch
    {
        TerminalChoice.WindowsTerminal => "Windows Terminal",
        TerminalChoice.PowerShell7 => "PowerShell 7",
        TerminalChoice.WindowsPowerShell => "Windows PowerShell",
        TerminalChoice.CommandPrompt => "Command Prompt",
        _ => "Custom",
    };

    /// <summary>The start info for the terminal, or false with why it can't be started (not installed, an unsafe command).</summary>
    public static bool TryCommand(TerminalChoice choice, string? custom, string folder, out ProcessStartInfo? psi, out string? error)
    {
        psi = new ProcessStartInfo { UseShellExecute = false, WorkingDirectory = folder };
        psi.Environment[PathVariable] = folder;
        error = null;
        switch (choice)
        {
            case TerminalChoice.CommandPrompt:
                psi.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                return true;
            case TerminalChoice.WindowsPowerShell:
                psi.FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                return true;
            case TerminalChoice.PowerShell7:
                string? pwsh = FindOnPath("pwsh.exe") ?? Existing(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"));
                if (pwsh is not null)
                {
                    psi.FileName = pwsh;
                    return true;
                }
                return Fail(out psi, out error, "PowerShell 7 isn't installed.");
            case TerminalChoice.Custom when !string.IsNullOrWhiteSpace(custom):
                return Custom(custom, folder, psi, out error) || Fail(out psi, out error, error!);
            default:
                string? wt = Existing(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe")) ?? FindOnPath("wt.exe");
                if (wt is null) return Fail(out psi, out error, "Windows Terminal isn't installed.");
                psi.FileName = wt;
                psi.ArgumentList.Add("-d");
                psi.ArgumentList.Add(folder.Replace(";", "\\;")); // wt treats ";" as "new tab"
                return true;
        }
    }

    private static bool Fail(out ProcessStartInfo? psi, out string? error, string why)
    {
        psi = null;
        error = why;
        return false;
    }

    private static bool Custom(string command, string folder, ProcessStartInfo psi, out string? error)
    {
        if (Split(command) is not { Count: > 0 } tokens) { error = "The custom command has a quote that isn't closed."; return false; }
        string program = tokens[0];
        if (program.Contains("{path}", StringComparison.OrdinalIgnoreCase))
        {
            error = "{path} can't be the program: that would run a program from the folder you're looking at.";
            return false;
        }
        // The safety check comes first: an unsafe command is refused whether or not its program is installed.
        if (PathInShellCode(tokens) is { } shell)
        {
            error = $"{{path}} is inside code {shell} would run, where a folder name could run commands. Use the {PathVariable} variable there instead (PowerShell: $env:{PathVariable}, cmd: \"!{PathVariable}!\", bash: \"${PathVariable}\").";
            return false;
        }
        if (Resolve(program) is not { } exe) { error = $"Couldn't find \"{program}\". Give its full path, or a program on PATH."; return false; }
        psi.FileName = exe;
        // Windows Terminal reads a bare ";" in its arguments as "new tab", so a folder named "a;calc" would run calc.
        string value = Path.GetFileNameWithoutExtension(exe).Equals("wt", StringComparison.OrdinalIgnoreCase) ? folder.Replace(";", "\\;") : folder;
        foreach (string token in tokens.Skip(1))
            psi.ArgumentList.Add(token.Replace("{path}", value, StringComparison.OrdinalIgnoreCase));
        error = null;
        return true;
    }

    /// <summary>
    /// The shell whose code would contain {path}, or null. cmd re-reads everything after /c, /k or /r as a command;
    /// PowerShell runs -Command / -EncodedCommand text; Unix shells run -c text; wsl runs its arguments through the
    /// Linux shell (apart from --cd's folder).
    /// </summary>
    private static string? PathInShellCode(IReadOnlyList<string> tokens)
    {
        string? shell = null;
        bool code = false, takesValue = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = tokens[i];
            // Windows PowerShell runs its first loose argument (and everything after it) as -Command; -File's
            // arguments go to the script instead. A parameter's value isn't loose.
            if (shell == "powershell" && !code)
            {
                string p = t.ToLowerInvariant();
                if (takesValue) { takesValue = false; continue; }
                if (p.StartsWith('-') || p.StartsWith('/'))
                {
                    string bare = p.TrimStart('-', '/');
                    if (bare.Length > 0 && "file".StartsWith(bare, StringComparison.Ordinal)) return null;
                    takesValue = PowerShellValueParameters.Any(v => v.StartsWith(bare, StringComparison.Ordinal) && bare.Length >= 2)
                                 || bare is "ep" or "ex" or "wd";
                    if (!IsPrefix(p, "-command", 2) && !IsPrefix(p, "/command", 2) && !IsPrefix(p, "-encodedcommand", 2) && p is not ("-ec" or "/ec")) continue;
                }
                else code = true;
            }
            string name = Path.GetFileNameWithoutExtension(t.TrimEnd('\\', '/')).ToLowerInvariant();
            if (!code && name is "cmd" or "powershell" or "pwsh" or "bash" or "sh" or "zsh" or "fish" or "dash" or "wsl")
            {
                shell = name;
                code = name == "wsl"; // wsl hands its arguments to the Linux shell
                continue;
            }
            string a = t.ToLowerInvariant();
            if (shell is not null && !code)
                code = shell switch
                {
                    "cmd" => a is "/c" or "/k" or "/r",
                    "powershell" or "pwsh" => IsPrefix(a, "-command", 2) || IsPrefix(a, "/command", 2) || IsPrefix(a, "-encodedcommand", 2) || a is "-ec" or "/ec",
                    _ => a.StartsWith('-') && !a.StartsWith("--") && a.Contains('c'), // -c, -lc, -ic…
                };
            if (code && t.Contains("{path}", StringComparison.OrdinalIgnoreCase))
            {
                if (shell == "wsl" && i > 0 && tokens[i - 1].Equals("--cd", StringComparison.OrdinalIgnoreCase)) continue;
                return shell == "cmd" ? "Command Prompt" : shell is "powershell" or "pwsh" ? "PowerShell" : shell;
            }
        }
        return null;
    }

    // Windows PowerShell parameters followed by a value (powershell.exe -?).
    private static readonly string[] PowerShellValueParameters =
        ["executionpolicy", "workingdirectory", "windowstyle", "version", "psconsolefile", "outputformat", "inputformat",
         "configurationname", "custompipename", "settingsfile"];

    private static bool IsPrefix(string arg, string full, int min) => arg.Length >= min && full.StartsWith(arg, StringComparison.Ordinal);

    /// <summary>A full path that exists, or a bare name found on PATH (adding .exe). Relative paths and the current folder are never used.</summary>
    private static string? Resolve(string program)
    {
        if (Path.IsPathFullyQualified(program)) return Existing(program) ?? Existing(program + ".exe");
        if (program.Contains('\\') || program.Contains('/')) return null; // relative to what? never guess
        return FindOnPath(Path.HasExtension(program) ? program : program + ".exe");
    }

    private static string? FindOnPath(string file)
    {
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string d = Environment.ExpandEnvironmentVariables(dir.Trim('"'));
            if (!Path.IsPathFullyQualified(d)) continue; // "." and other relative entries would mean the current folder
            if (Existing(Path.Combine(d, file)) is { } hit) return hit;
        }
        return null;
    }

    private static string? Existing(string path) => File.Exists(path) ? path : null;

    /// <summary>Splits a command line as Windows programs do (CommandLineToArgvW rules); null for an unclosed quote.</summary>
    internal static List<string>? Split(string line)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\')
            {
                int n = 0;
                while (i < line.Length && line[i] == '\\') { n++; i++; }
                if (i < line.Length && line[i] == '"')
                {
                    current.Append('\\', n / 2);
                    if (n % 2 == 1) current.Append('"'); // \" is a literal quote
                    else { quoted = !quoted; any = true; }
                }
                else { current.Append('\\', n); i--; }
                any = true;
                continue;
            }
            if (c == '"') { quoted = !quoted; any = true; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any) { tokens.Add(current.ToString()); current.Clear(); any = false; }
                continue;
            }
            current.Append(c);
            any = true;
        }
        if (quoted) return null;
        if (any) tokens.Add(current.ToString());
        return tokens;
    }
}
