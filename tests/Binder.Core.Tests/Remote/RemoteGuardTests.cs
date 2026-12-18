using System.Text.RegularExpressions;

namespace Binder.Core.Tests.Remote;

/// <summary>The rules that keep the SSH library's risky parts out of Binder.</summary>
public class RemoteGuardTests
{
    private static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    [Fact]
    public void SshNet_IsAtLeast_2026_0_1()
    {
        string csproj = File.ReadAllText(Path.Combine(Repo(), "src", "Binder.Remote", "Binder.Remote.csproj"));
        var m = Regex.Match(csproj, "PackageReference\\s+Include=\"SSH\\.NET\"\\s+Version=\"([^\"]+)\"");
        Assert.True(m.Success, "Binder.Remote must reference SSH.NET with an explicit version");
        Assert.True(Version.Parse(m.Groups[1].Value) >= new Version(2026, 0, 1), "SSH.NET before 2026.0.1 has known vulnerabilities");
    }

    [Fact]
    public void NoScpOrShellCommands()
    {
        var banned = new Regex(@"\b(ScpClient|SshClient|RunCommand|SshCommand|CreateCommand|ShellStream|CreateShell)\b");
        var hits = Directory.EnumerateFiles(Path.Combine(Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => banned.IsMatch(File.ReadAllText(f))).ToList();
        Assert.Empty(hits);
    }

    [Fact]
    public void OnlyBinderRemote_ReferencesSshNet()
    {
        var refs = Directory.EnumerateFiles(Path.Combine(Repo(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("\"SSH.NET\"")).Select(Path.GetFileName);
        Assert.Equal(["Binder.Remote.csproj"], refs);
    }
}
