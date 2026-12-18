using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Binder.Core.Remote;

public enum HostKeyStatus { Known, Unknown, Changed, Revoked }

/// <summary>
/// The user's OpenSSH <c>known_hosts</c>: the same file <c>ssh</c> uses, so a server trusted in one is trusted in the
/// other. Reads plain, <c>[host]:port</c>, wildcard/negated and hashed (<c>|1|salt|hash</c>) entries and
/// <c>@revoked</c> markers; <c>@cert-authority</c> lines are ignored. Malformed lines are skipped.
/// </summary>
public sealed class KnownHosts(string file)
{
    /// <summary><c>%USERPROFILE%\.ssh\known_hosts</c>; a test run may point <c>BINDER_TEST_KNOWN_HOSTS</c> elsewhere.</summary>
    public static string DefaultFile =>
        Environment.GetEnvironmentVariable("BINDER_TEST_KNOWN_HOSTS") is { Length: > 0 } test ? test
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "known_hosts");

    public string File { get; } = file;

    private sealed record Entry(string? Marker, string Hosts, string KeyType, byte[] Key);

    /// <summary>The name OpenSSH looks a host up by: "host" on port 22, else "[host]:port"; lower case.</summary>
    public static string LookupName(string host, int port) => port == 22 ? host.ToLowerInvariant() : $"[{host.ToLowerInvariant()}]:{port}";

    public HostKeyStatus Check(string host, int port, string keyType, byte[] key)
    {
        string name = LookupName(host, port);
        bool hostSeen = false, known = false;
        foreach (var e in Read())
        {
            if (!HostsMatch(e.Hosts, name)) continue;
            bool keyMatches = e.KeyType == keyType && e.Key.AsSpan().SequenceEqual(key);
            if (e.Marker == "@revoked")
            {
                if (keyMatches) return HostKeyStatus.Revoked;
                continue;
            }
            if (e.Marker is not null) continue; // @cert-authority and anything else we don't use
            // A host known by any key is not a first contact: a key of a type not on record is treated as a change.
            hostSeen = true;
            if (keyMatches) known = true;
        }
        return known ? HostKeyStatus.Known : hostSeen ? HostKeyStatus.Changed : HostKeyStatus.Unknown;
    }

    /// <summary>The key types recorded for this host (to ask a server only for a kind of key Binder can check).</summary>
    public IReadOnlyList<string> KnownTypes(string host, int port)
    {
        string name = LookupName(host, port);
        return Read().Where(e => e.Marker is null && HostsMatch(e.Hosts, name)).Select(e => e.KeyType).Distinct().ToList();
    }

    /// <summary>Appends an OpenSSH line for the host, creating the folder and file if needed.</summary>
    public void Add(string host, int port, string keyType, byte[] key)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(File))!);
        string prefix = "";
        if (System.IO.File.Exists(File))
        {
            var bytes = System.IO.File.ReadAllBytes(File);
            if (bytes.Length > 0 && bytes[^1] != (byte)'\n') prefix = "\n";
        }
        System.IO.File.AppendAllText(File, $"{prefix}{LookupName(host, port)} {keyType} {Convert.ToBase64String(key)}\n", new UTF8Encoding(false));
    }

    /// <summary>"SHA256:…" as <c>ssh</c> and <c>ssh-keygen -l</c> print it.</summary>
    public static string Fingerprint(byte[] key) => "SHA256:" + Convert.ToBase64String(SHA256.HashData(key)).TrimEnd('=');

    private IEnumerable<Entry> Read()
    {
        string[] lines;
        try { lines = System.IO.File.Exists(File) ? System.IO.File.ReadAllLines(File) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lines = []; }
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            string? marker = null;
            int i = 0;
            if (parts.Length > 0 && parts[0].StartsWith('@')) { marker = parts[0].ToLowerInvariant(); i = 1; }
            if (parts.Length < i + 3) continue;
            byte[] key;
            try { key = Convert.FromBase64String(parts[i + 2]); }
            catch (FormatException) { continue; }
            yield return new Entry(marker, parts[i], parts[i + 1], key);
        }
    }

    private static bool HostsMatch(string hosts, string name)
    {
        if (hosts.StartsWith("|1|", StringComparison.Ordinal))
        {
            var bits = hosts.Split('|');
            if (bits.Length != 4) return false;
            try
            {
                byte[] salt = Convert.FromBase64String(bits[2]), hash = Convert.FromBase64String(bits[3]);
                return CryptographicOperations.FixedTimeEquals(HMACSHA1.HashData(salt, Encoding.ASCII.GetBytes(name)), hash);
            }
            catch (FormatException) { return false; }
        }
        bool matched = false;
        foreach (var pattern in hosts.Split(','))
        {
            bool negated = pattern.StartsWith('!');
            string p = negated ? pattern[1..] : pattern;
            if (!Wildcard(p, name)) continue;
            if (negated) return false;
            matched = true;
        }
        return matched;
    }

    private static bool Wildcard(string pattern, string name) =>
        Regex.IsMatch(name, "^" + Regex.Escape(pattern.ToLowerInvariant()).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.CultureInvariant);
}
