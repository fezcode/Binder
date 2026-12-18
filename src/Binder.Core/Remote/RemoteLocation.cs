namespace Binder.Core.Remote;

/// <summary>
/// A place on an SFTP server: <c>sftp://user@host:port/abs/path</c> (port left out when 22, user optional).
/// <see cref="Path"/> is always absolute POSIX with no trailing slash except the root; "." and ".." never appear.
/// </summary>
public sealed record RemoteLocation(string? User, string Host, int Port, string Path)
{
    public const string Scheme = "sftp://";

    /// <summary>The user a place without one signs in as (the app: the saved server's user); null = the Windows user.</summary>
    public static Func<RemoteLocation, string?> UserFor { get; set; } = _ => null;

    public static bool IsRemote(string location) => location.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    public static RemoteLocation? Parse(string location)
    {
        if (!IsRemote(location)) return null;
        string rest = location[Scheme.Length..];
        int slash = rest.IndexOf('/');
        string authority = slash < 0 ? rest : rest[..slash];
        string path = slash < 0 ? "/" : rest[slash..];

        string? user = null;
        int at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            user = authority[..at];
            authority = authority[(at + 1)..];
            // "user:password@host" is refused: Binder asks for passwords and never keeps them (an address is saved
            // in history and settings).
            if (user.Length == 0 || user.Contains(':')) return null;
        }

        string host;
        int port = 22;
        if (authority.StartsWith('['))
        {
            int close = authority.IndexOf(']');
            if (close < 0) return null;
            host = authority[1..close];
            string after = authority[(close + 1)..];
            if (after.Length > 0 && (!after.StartsWith(':') || !TryPort(after[1..], out port))) return null;
        }
        else
        {
            int colon = authority.LastIndexOf(':');
            host = colon < 0 ? authority : authority[..colon];
            if (colon >= 0 && !TryPort(authority[(colon + 1)..], out port)) return null;
        }
        if (host.Length == 0 || host.Any(c => char.IsWhiteSpace(c) || c is '/' or '@')) return null;

        var segments = new List<string>();
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!ValidName(part)) return null;
            segments.Add(part);
        }
        return new RemoteLocation(user, host, port, "/" + string.Join('/', segments));
    }

    private static bool TryPort(string text, out int port) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    /// <summary>A single remote name: not empty, not "." or "..", no "/" and no control characters (a newline in a
    /// name could otherwise split one path into two wherever Binder joins paths with line breaks).</summary>
    internal static bool ValidName(string name) => name.Length > 0 && name is not ("." or "..") && name.IndexOf('/') < 0 && !name.Any(char.IsControl);

    private string HostPart => Host.Contains(':') ? $"[{Host}]" : Host;

    /// <summary><c>user@host[:port]</c> with a lower-case host and the user it really signs in as: one SSH connection per
    /// server, however the address was spelled.</summary>
    public string Server => (User ?? UserFor(this) ?? Environment.UserName) + "@" + HostPart.ToLowerInvariant() + (Port == 22 ? "" : ":" + Port);

    public string Format() => Scheme + (User is null ? "" : User + "@") + HostPart + (Port == 22 ? "" : ":" + Port) + Path;

    public override string ToString() => Format();

    /// <summary>The last path segment; "" at the root.</summary>
    public string Name => Path == "/" ? "" : Path[(Path.LastIndexOf('/') + 1)..];

    /// <summary>The folder above; null at the root.</summary>
    public RemoteLocation? Parent => Path == "/" ? null : this with { Path = Path.LastIndexOf('/') is 0 ? "/" : Path[..Path.LastIndexOf('/')] };

    public RemoteLocation Child(string name)
    {
        if (!ValidName(name)) throw new ArgumentException($"“{name}” isn't a safe name.", nameof(name));
        return this with { Path = Path == "/" ? "/" + name : Path + "/" + name };
    }
}
