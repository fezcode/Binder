using System.Text.RegularExpressions;

namespace Binder.Core.Remote;

/// <summary>What OpenSSH's config says about one host (null = not set).</summary>
public sealed record SshHostSettings(string? HostName, string? User, int? Port, string? IdentityFile);

/// <summary>
/// The user's <c>~/.ssh/config</c>, read the way <c>ssh</c> reads it for the parts Binder uses: <c>Host</c> blocks with
/// patterns (<c>*</c>, <c>?</c>, <c>!negation</c>), and HostName, User, Port and IdentityFile, the first value found for each
/// winning. <c>Match</c> blocks and <c>Include</c> are not followed. Nothing here ever runs a command.
/// </summary>
public sealed class SshConfig
{
    private sealed record Block(IReadOnlyList<string> Patterns, Dictionary<string, string> Values);

    private readonly List<Block> blocks;
    private readonly string home;

    private SshConfig(List<Block> blocks, string home) { this.blocks = blocks; this.home = home; }

    /// <summary><c>%USERPROFILE%\.ssh\config</c>; a test run may point <c>BINDER_TEST_SSH_CONFIG</c> elsewhere.</summary>
    public static string DefaultFile =>
        Environment.GetEnvironmentVariable("BINDER_TEST_SSH_CONFIG") is { Length: > 0 } test ? test
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");

    public static SshConfig Load(string file, string? home = null)
    {
        string text;
        try { text = File.Exists(file) ? File.ReadAllText(file) : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { text = ""; }
        return Parse(text, home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    public static SshConfig Parse(string text, string home)
    {
        var blocks = new List<Block>();
        Block? current = null;
        bool inMatch = false;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var m = Regex.Match(line, @"^(\S+?)\s*(?:=\s*|\s+)(.*)$");
            if (!m.Success) continue;
            string key = m.Groups[1].Value.ToLowerInvariant(), value = m.Groups[2].Value.Trim();
            if (key == "host")
            {
                inMatch = false;
                current = new Block(Words(value).ToList(), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                blocks.Add(current);
                continue;
            }
            if (key == "match") { inMatch = true; current = null; continue; }
            if (inMatch) continue;
            // Lines before the first Host apply to every host.
            current ??= AddGlobal(blocks);
            if (key is "hostname" or "user" or "port" or "identityfile" && !current.Values.ContainsKey(key))
                current.Values[key] = Words(value).FirstOrDefault() ?? "";
        }
        return new SshConfig(blocks, home);
    }

    private static Block AddGlobal(List<Block> blocks)
    {
        var b = new Block(["*"], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        blocks.Add(b);
        return b;
    }

    /// <summary>Space-separated words; double quotes keep spaces inside one.</summary>
    private static IEnumerable<string> Words(string value) =>
        Regex.Matches(value, "\"([^\"]*)\"|(\\S+)").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);

    /// <summary>Host names given without wildcards or negation: the hosts to offer in the sidebar.</summary>
    public IReadOnlyList<string> Aliases =>
        blocks.SelectMany(b => b.Patterns).Where(p => p.IndexOfAny(['*', '?', '!']) < 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The settings for <paramref name="host"/>, or null when no block matches it.</summary>
    public SshHostSettings? Resolve(string host)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool any = false;
        foreach (var b in blocks.Where(b => Matches(b.Patterns, host)))
        {
            any = true;
            foreach (var (k, v) in b.Values) values.TryAdd(k, v);
        }
        if (!any) return null;
        int? port = values.TryGetValue("port", out var p) && int.TryParse(p, out int n) && n is >= 1 and <= 65535 ? n : null;
        return new SshHostSettings(values.GetValueOrDefault("hostname"), values.GetValueOrDefault("user"), port,
            values.TryGetValue("identityfile", out var id) ? ExpandHome(id) : null);
    }

    private string ExpandHome(string path) =>
        path.StartsWith('~') ? Path.GetFullPath(Path.Join(home, path[1..].TrimStart('/', '\\'))) : path;

    private static bool Matches(IReadOnlyList<string> patterns, string host)
    {
        bool matched = false;
        foreach (var pattern in patterns)
        {
            bool negated = pattern.StartsWith('!');
            string p = negated ? pattern[1..] : pattern;
            if (!Regex.IsMatch(host, "^" + Regex.Escape(p).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
            if (negated) return false;
            matched = true;
        }
        return matched;
    }
}
