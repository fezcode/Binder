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
public sealed class SftpConnector(KnownHosts hosts, string? sshFolder = null) : IRemoteConnector
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15), KeepAlive = TimeSpan.FromSeconds(30);
    private static readonly string[] DefaultKeys = ["id_ed25519", "id_ecdsa", "id_rsa"];

    public async Task<IRemoteFs> OpenAsync(RemoteLocation where, ServerEntry? saved, IRemotePrompts prompts, CancellationToken ct)
    {
        string user = where.User ?? saved?.User ?? Environment.UserName;
        string server = $"{user}@{where.Host}" + (where.Port == 22 ? "" : $":{where.Port}");
        var keys = await LoadKeysAsync(saved?.KeyFile, sshFolder, server, prompts, ct);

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
        catch (SshAuthenticationException e) when (!cancelled && e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            // The server takes plain passwords and nothing else worked: ask (every time; nothing is kept).
            string? password = await prompts.AskSecretAsync(server, $"Password for {server}", echo: false);
            if (password is null) throw new OperationCanceledException();
            var info = new ConnectionInfo(where.Host, where.Port, user, new PasswordAuthenticationMethod(user, password));
            password = null;
            try { return await ConnectAsync(where, server, info, prompts, ct); }
            catch (SshAuthenticationException) { throw new RemoteException($"{server} didn't accept the password."); }
        }
        catch (SshAuthenticationException)
        {
            if (cancelled) throw new OperationCanceledException();
            throw new RemoteException($"{server} refused every sign-in method Binder tried (keys{(keys.Count == 0 ? ": none found" : "")}, password).");
        }
    }

    private static string Prompt(string? instruction, string request) =>
        string.IsNullOrWhiteSpace(instruction) ? request.Trim() : $"{instruction.Trim()}\n{request.Trim()}";

    private async Task<IRemoteFs> ConnectAsync(RemoteLocation where, string server, ConnectionInfo info, IRemotePrompts prompts, CancellationToken ct)
    {
        info.Timeout = ConnectTimeout;
        var client = new SftpClient(info) { KeepAliveInterval = KeepAlive };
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
