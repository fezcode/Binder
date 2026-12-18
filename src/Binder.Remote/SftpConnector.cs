using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Binder.Core.Remote;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace Binder.Remote;

/// <summary>
/// Opens signed-in SFTP connections. The server's identity is checked against known_hosts before anything is sent;
/// keys come from the saved server or ~/.ssh; passphrases, passwords and sign-in answers are asked through
/// <see cref="IRemotePrompts"/> every time and never kept.
/// </summary>
/// <param name="sshFolder">Where default keys are looked for; null = ~/.ssh (tests pass their own).</param>
/// <param name="agent">The ssh-agent whose keys are tried first; null = none (tests).</param>
/// <param name="config">~/.ssh/config lookups (alias → HostName, User, Port, IdentityFile); null = none.</param>
public sealed class SftpConnector(KnownHosts hosts, string? sshFolder = null, SshAgent? agent = null, Func<string, SshHostSettings?>? config = null) : IRemoteConnector
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15), KeepAlive = TimeSpan.FromSeconds(30);
    /// <summary>How long SSH.NET waits during key exchange and sign-in, which includes the user reading a fingerprint or
    /// typing a password (reachability is checked separately with <see cref="ConnectTimeout"/>).</summary>
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);
    /// <summary>A request on a connection that silently stopped answering fails (and reconnects) after this.</summary>
    public static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(60);
    private static readonly string[] DefaultKeys = ["id_ed25519", "id_ecdsa", "id_rsa"];

    public async Task<IRemoteFs> OpenAsync(RemoteLocation where, ServerEntry? saved, IRemotePrompts prompts, CancellationToken ct)
    {
        // An ssh_config alias: connect where it says (and check that host's key), name it as the user typed it.
        var cfg = config?.Invoke(where.Host);
        string user = where.User ?? saved?.User ?? cfg?.User ?? Environment.UserName;
        string server = $"{user}@{where.Host}" + (where.Port == 22 ? "" : $":{where.Port}");
        if (cfg is not null)
            where = where with { Host = cfg.HostName ?? where.Host, Port = where.Port == 22 && cfg.Port is { } p ? p : where.Port };
        string? keyFile = saved?.KeyFile ?? (cfg?.IdentityFile is { } id && File.Exists(id) ? id : null);
        var keys = new List<IPrivateKeySource>();
        if (agent is not null) keys.AddRange(await Task.Run(agent.KeySources, ct)); // as ssh does: the agent's keys first
        keys.AddRange(await LoadKeysAsync(keyFile, sshFolder, server, prompts, ct));

        var interactive = new KeyboardInteractiveAuthenticationMethod(user);
        bool cancelled = false;
        interactive.AuthenticationPrompt += (_, e) =>
        {
            foreach (var p in e.Prompts)
            {
                string? answer = cancelled ? null : prompts.AskSecretAsync(server, Prompt(e.Instruction, p.Request), p.IsEchoed).GetAwaiter().GetResult();
                if (answer is null) cancelled = true;
                p.Response = answer ?? "";
            }
        };
        var methods = new List<AuthenticationMethod>();
        if (keys.Count > 0) methods.Add(new PrivateKeyAuthenticationMethod(user, [.. keys]));
        methods.Add(interactive);

        try
        {
            return await ConnectAsync(where, server, new ConnectionInfo(where.Host, where.Port, user, [.. methods]), prompts, ct);
        }
        catch (SshAuthenticationException) when (!cancelled)
        {
            // Keys and keyboard-interactive failed. A server that takes plain passwords says so when asked which
            // methods it accepts (the failure itself often names only the last method tried).
            if (!await AcceptsPasswordAsync(where, user, prompts, ct))
                throw new RemoteException($"{server} refused every sign-in method Binder tried (keys{(keys.Count == 0 ? ": none found" : "")}, password).");
            string? password = await prompts.AskSecretAsync(server, $"Password for {server}", echo: false);
            if (password is null) throw new OperationCanceledException();
            var info = new ConnectionInfo(where.Host, where.Port, user, new PasswordAuthenticationMethod(user, password));
            password = null;
            try { return await ConnectAsync(where, server, info, prompts, ct); }
            catch (SshAuthenticationException) { throw new RemoteException($"{server} didn't accept the password."); }
        }
        catch (SshAuthenticationException)
        {
            throw new OperationCanceledException();
        }
    }

    /// <summary>Asks the server which sign-in methods it accepts (a "none" sign-in, which it refuses with the list).</summary>
    private async Task<bool> AcceptsPasswordAsync(RemoteLocation where, string user, IRemotePrompts prompts, CancellationToken ct)
    {
        try
        {
            await using var fs = await ConnectAsync(where, $"{user}@{where.Host}", new ConnectionInfo(where.Host, where.Port, user, new NoneAuthenticationMethod(user)), prompts, ct);
            return false; // signed in with no credentials at all: nothing to ask
        }
        catch (SshAuthenticationException e)
        {
            int open = e.Message.LastIndexOf('('), close = e.Message.LastIndexOf(')');
            // No list to read: ask anyway (the worst case is a password prompt the server then refuses).
            return open < 0 || close < open || e.Message[(open + 1)..close].Split(',').Any(m => m.Trim() == "password");
        }
    }

    private static string Prompt(string? instruction, string request) =>
        string.IsNullOrWhiteSpace(instruction) ? request.Trim() : $"{instruction.Trim()}\n{request.Trim()}";

    private async Task<IRemoteFs> ConnectAsync(RemoteLocation where, string server, ConnectionInfo info, IRemotePrompts prompts, CancellationToken ct)
    {
        await EnsureReachableAsync(where, ct);
        info.Timeout = SignInTimeout;
        OnlyKnownKeyTypes(info, hosts.KnownTypes(where.Host, where.Port));
        var client = new SftpClient(info) { KeepAliveInterval = KeepAlive, OperationTimeout = OperationTimeout };
        string? refused = null;
        client.HostKeyReceived += (_, e) =>
        {
            byte[] key = e.HostKey;
            string type = KeyType(key) ?? e.HostKeyName;
            string fingerprint = KnownHosts.Fingerprint(key);
            switch (hosts.Check(where.Host, where.Port, type, key))
            {
                case HostKeyStatus.Known:
                    e.CanTrust = true;
                    break;
                case HostKeyStatus.Unknown:
                    bool trust = prompts.TrustNewHostAsync(where.Host, where.Port, type, fingerprint).GetAwaiter().GetResult();
                    if (trust) hosts.Add(where.Host, where.Port, type, key);
                    else refused = "cancelled";
                    e.CanTrust = trust;
                    break;
                case HostKeyStatus.Changed:
                    prompts.HostChangedAsync(where.Host, where.Port, type, fingerprint).GetAwaiter().GetResult();
                    refused = $"The identity of {where.Host} has changed, so Binder didn't connect.";
                    e.CanTrust = false;
                    break;
                default:
                    refused = $"The key {where.Host} presented is revoked in known_hosts, so Binder didn't connect.";
                    e.CanTrust = false;
                    break;
            }
        };
        try
        {
            await client.ConnectAsync(ct);
            return new SftpRemoteFs(client, server);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            client.Dispose();
            if (refused == "cancelled") throw new OperationCanceledException();
            if (refused is not null) throw new RemoteException(refused);
            if (e is SshAuthenticationException) throw;
            throw e switch
            {
                SocketException s => new RemoteException($"Couldn't reach {where.Host}:{where.Port} ({s.Message})", s),
                SshOperationTimeoutException => new RemoteException($"Couldn't reach {where.Host}:{where.Port} (timed out)", e),
                SshException => new RemoteException($"{where.Host}:{where.Port}: {e.Message}", e),
                _ => e,
            };
        }
    }

    private static async Task EnsureReachableAsync(RemoteLocation where, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(where.Host, where.Port, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new RemoteException($"Couldn't reach {where.Host}:{where.Port} (timed out)"); }
        catch (SocketException e) { throw new RemoteException($"Couldn't reach {where.Host}:{where.Port} ({e.Message})", e); }
    }

    /// <summary>
    /// For a host already in known_hosts, offer only the key types recorded for it, as OpenSSH prefers them: otherwise the
    /// server could present another type and Binder could only refuse it as a changed identity.
    /// </summary>
    private static void OnlyKnownKeyTypes(ConnectionInfo info, IReadOnlyList<string> known)
    {
        if (known.Count == 0) return;
        static string KeyTypeOf(string algorithm) => algorithm is "rsa-sha2-256" or "rsa-sha2-512" ? "ssh-rsa" : algorithm;
        var drop = info.HostKeyAlgorithms.Keys.Where(a => !known.Contains(KeyTypeOf(a))).ToList();
        if (drop.Count == info.HostKeyAlgorithms.Count) return; // nothing we know is supported here: the check refuses it
        foreach (var a in drop) info.HostKeyAlgorithms.Remove(a);
    }

    /// <summary>The key type written inside the key blob ("ssh-ed25519", "ssh-rsa"…), as known_hosts records it.</summary>
    public static string? KeyType(byte[] blob)
    {
        if (blob.Length < 4) return null;
        int len = (int)BinaryPrimitives.ReadUInt32BigEndian(blob);
        return len is > 0 and < 64 && blob.Length >= 4 + len ? Encoding.ASCII.GetString(blob, 4, len) : null;
    }

    private static async Task<List<IPrivateKeySource>> LoadKeysAsync(string? keyFile, string? sshFolder, string server, IRemotePrompts prompts, CancellationToken ct)
    {
        string ssh = sshFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var files = keyFile is not null ? [keyFile] : DefaultKeys.Select(k => Path.Combine(ssh, k)).Where(File.Exists).ToList();
        var keys = new List<IPrivateKeySource>();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try { keys.Add(new PrivateKeyFile(file)); continue; }
            catch (SshPassPhraseNullOrEmptyException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SshException or ArgumentException)
            {
                if (keyFile is not null) throw new RemoteException($"Binder couldn't read the key file {file}: {e.Message}", e);
                continue;
            }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                string? passphrase = await prompts.AskSecretAsync(server, attempt == 0 ? $"Passphrase for {file}" : $"That passphrase didn't open {file}. Try again", echo: false);
                if (passphrase is null) break;
                try { keys.Add(new PrivateKeyFile(file, passphrase)); break; }
                catch (SshException) { }
                finally { passphrase = null; }
            }
        }
        return keys;
    }
}
