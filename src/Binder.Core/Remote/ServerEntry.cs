namespace Binder.Core.Remote;

/// <summary>A saved server (Settings > Servers). Holds no secrets: passwords and passphrases are asked at every sign-in.</summary>
/// <param name="User">Null = the Windows user name.</param>
/// <param name="KeyFile">Null = try ~/.ssh/id_ed25519, id_ecdsa, id_rsa.</param>
/// <param name="StartPath">Null = the login folder.</param>
public sealed record ServerEntry(string Name, string Host, int Port = 22, string? User = null, string? KeyFile = null, string? StartPath = null);
