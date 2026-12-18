using System.Diagnostics;
using Binder.Core.Operations;
using Binder.Core.Remote;
using Binder.Remote;

namespace Binder.Core.Tests.Remote;

/// <summary>Runs only with BINDER_TEST_SFTP=1 (needs Docker): a real OpenSSH SFTP server in a throwaway container.</summary>
public sealed class SftpFactAttribute : FactAttribute
{
    public SftpFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("BINDER_TEST_SFTP") != "1") Skip = "Set BINDER_TEST_SFTP=1 (with Docker running) to run SFTP integration tests.";
    }
}

/// <summary>Starts atmoz/sftp on 127.0.0.1:2222 with user "tester" (password "pass" and a fresh key); removes only that container.</summary>
public sealed class SftpServer : IDisposable
{
    public const int Port = 2222;
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "binder-sftp", Guid.NewGuid().ToString("N"));
    public string Key => Path.Combine(Folder, "id_ed25519");
    public string KeysFolder => Path.Combine(Folder, "nokeys");
    private readonly string? container;

    public SftpServer()
    {
        if (Environment.GetEnvironmentVariable("BINDER_TEST_SFTP") != "1") return;
        Directory.CreateDirectory(KeysFolder);
        Run("ssh-keygen", $"-q -t ed25519 -N \"\" -C binder-test -f \"{Key}\"");
        container = Run("docker", $"run -d --rm -p 127.0.0.1:{Port}:22 -v \"{Key}.pub:/home/tester/.ssh/keys/id.pub:ro\" atmoz/sftp tester:pass:1001::upload").Trim();
        // Wait until sshd answers.
        for (int i = 0; i < 60; i++)
        {
            try
            {
                using var c = new System.Net.Sockets.TcpClient("127.0.0.1", Port);
                using var s = c.GetStream();
                s.ReadTimeout = 2000;
                var buf = new byte[4];
                if (s.Read(buf, 0, 4) == 4 && System.Text.Encoding.ASCII.GetString(buf) == "SSH-") return;
            }
            catch (Exception) { }
            Thread.Sleep(500);
        }
        throw new InvalidOperationException("The SFTP container didn't start.");
    }

    private static string Run(string file, string args)
    {
        var p = Process.Start(new ProcessStartInfo(file, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        string output = p.StandardOutput.ReadToEnd();
        string error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"{file} {args}: {error}");
        return output;
    }

    public void Dispose()
    {
        if (container is { Length: > 0 }) { try { Run("docker", $"rm -f {container}"); } catch (Exception) { } }
        try { Directory.Delete(Folder, true); } catch (Exception) { }
    }
}

public class SftpIntegrationTests(SftpServer server) : IClassFixture<SftpServer>
{
    private sealed class Prompts(bool trust = true, string? password = null, int thinkMs = 0) : IRemotePrompts
    {
        public int Trusts, Changes, Secrets;
        public async Task<bool> TrustNewHostAsync(string host, int port, string keyType, string fingerprint) { Trusts++; await Task.Delay(thinkMs); return trust; }
        public Task HostChangedAsync(string host, int port, string keyType, string fingerprint) { Changes++; return Task.CompletedTask; }
        public Task<string?> AskSecretAsync(string s, string prompt, bool echo) { Secrets++; return Task.FromResult(password); }
    }

    private static readonly RemoteLocation Upload = RemoteLocation.Parse($"sftp://tester@127.0.0.1:{SftpServer.Port}/upload")!;
    private ServerEntry WithKey => new("test", "127.0.0.1", SftpServer.Port, "tester", server.Key);
    private string KnownHostsFile(string name) => Path.Combine(server.Folder, name);

    [SftpFact]
    public async Task UnknownHost_AsksThenTrustAppends()
    {
        var hosts = new KnownHosts(KnownHostsFile("kh-trust"));
        var prompts = new Prompts();
        await using (var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, prompts, default)) { }
        Assert.Equal(1, prompts.Trusts);
        Assert.StartsWith($"[127.0.0.1]:{SftpServer.Port} ", File.ReadAllText(hosts.File));
        await using (var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, prompts, default)) { }
        Assert.Equal(1, prompts.Trusts);
    }

    [SftpFact]
    public async Task NotTrusted_DoesNotConnect()
    {
        var hosts = new KnownHosts(KnownHostsFile("kh-refuse"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, new Prompts(trust: false), default));
        Assert.False(File.Exists(hosts.File));
    }

    [SftpFact]
    public async Task ChangedHost_Refuses()
    {
        var hosts = new KnownHosts(KnownHostsFile("kh-changed"));
        await using (var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, new Prompts(), default)) { }
        var parts = File.ReadAllText(hosts.File).Trim().Split(' ');
        var key = Convert.FromBase64String(parts[2]);
        key[^1] ^= 1;
        File.WriteAllText(hosts.File, $"{parts[0]} {parts[1]} {Convert.ToBase64String(key)}\n");
        var prompts = new Prompts();
        var e = await Assert.ThrowsAsync<RemoteException>(() => new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, prompts, default));
        Assert.Contains("changed", e.Message);
        Assert.Equal(1, prompts.Changes);
    }

    [SftpFact]
    public async Task ListUploadDownload_RoundTrip()
    {
        using var t = new TempTree();
        string file = t.File("big.bin", 5_000_000);
        var hosts = new KnownHosts(KnownHostsFile("kh-roundtrip"));
        await using var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, new Prompts(), default);
        var answers = new NoClash();
        var up = await RemoteTransfer.RunAsync(TransferKind.Copy, [file], Upload.Format(), (_, _) => Task.FromResult(fs), answers, null, default);
        Assert.Empty(up.Result.Failures);
        Assert.Contains(await fs.ListAsync("/upload", default), i => i.Name == "big.bin" && i.Size == 5_000_000);
        string down = t.Dir("down");
        var back = await RemoteTransfer.RunAsync(TransferKind.Copy, [Upload.Child("big.bin").Format()], down, (_, _) => Task.FromResult(fs), answers, null, default);
        Assert.Empty(back.Result.Failures);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(down, "big.bin")));
        Assert.Empty((await RemoteActions.DeleteAsync(fs, [Upload.Child("big.bin")], null, default)).Failures);
    }

    [SftpFact]
    public async Task Password_IsAskedEveryTime()
    {
        var hosts = new KnownHosts(KnownHostsFile("kh-password"));
        var prompts = new Prompts(password: "pass");
        var noKey = WithKey with { KeyFile = null };
        await using (var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, noKey, prompts, default)) { }
        await using (var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, noKey, prompts, default)) { }
        Assert.Equal(2, prompts.Secrets);
        await Assert.ThrowsAsync<RemoteException>(() => new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, noKey, new Prompts(password: "wrong"), default));
    }

    [SftpFact]
    public async Task LinkDelete_IsRefused_TargetKept()
    {
        var hosts = new KnownHosts(KnownHostsFile("kh-link"));
        await using var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, new Prompts(), default);
        await using (var w = await fs.CreateAsync("/upload/precious.txt", default)) w.Write([1, 2, 3]);
        // Make a link with the library directly (an SFTP request, not a shell).
        using (var raw = new Renci.SshNet.SftpClient("127.0.0.1", SftpServer.Port, "tester", "pass"))
        {
            raw.HostKeyReceived += (_, e) => e.CanTrust = true;
            raw.Connect();
            raw.SymbolicLink("/upload/precious.txt", "/upload/link.txt");
        }
        var e = await Assert.ThrowsAsync<RemoteException>(() => fs.DeleteFileAsync("/upload/link.txt", default));
        Assert.Contains("link", e.Message);
        await Assert.ThrowsAsync<RemoteException>(() => fs.RenameAsync("/upload/link.txt", "/upload/moved.txt", default));
        Assert.NotNull(await fs.StatAsync("/upload/precious.txt", default));
        Assert.Contains((await RemoteActions.DeleteAsync(fs, [Upload.Child("link.txt")], null, default)).Failures, f => f.Message.Contains("link"));
        Assert.NotNull(await fs.StatAsync("/upload/precious.txt", default));
        await fs.DeleteFileAsync("/upload/precious.txt", default);
    }

    [SftpFact]
    public async Task ReadingTheFingerprintSlowly_DoesNotTimeOut()
    {
        // Someone reading the fingerprint for 20 s: longer than the 15 s reachability limit.
        var hosts = new KnownHosts(KnownHostsFile("kh-slow"));
        await using var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, new Prompts(thinkMs: 20_000), default);
        Assert.Equal("/", fs.HomePath[..1]);
    }

    [SftpFact]
    public async Task Create_NeverWritesThroughALinkAtThePartName()
    {
        var hosts = new KnownHosts(KnownHostsFile("kh-excl"));
        await using var fs = await new SftpConnector(hosts, server.KeysFolder).OpenAsync(Upload, WithKey, new Prompts(), default);
        await using (var w = await fs.CreateAsync("/upload/victim.txt", default)) w.Write([1, 2, 3]);
        using (var raw = new Renci.SshNet.SftpClient("127.0.0.1", SftpServer.Port, "tester", "pass"))
        {
            raw.HostKeyReceived += (_, e) => e.CanTrust = true;
            raw.Connect();
            raw.SymbolicLink("/upload/victim.txt", "/upload/planted.binderpart");
        }
        await Assert.ThrowsAnyAsync<RemoteException>(() => fs.CreateAsync("/upload/planted.binderpart", default));
        Assert.Equal(3, (await fs.StatAsync("/upload/victim.txt", default))!.Size);
    }

    [SftpFact] // #15
    public async Task AnSshConfigAlias_SignsInWithAKeyOnlyInTheAgent()
    {
        using var agent = new FakeAgent(server.Key);
        var config = SshConfig.Parse($"Host testbox\n  HostName 127.0.0.1\n  Port {SftpServer.Port}\n  User tester\n", "C:\\nowhere");
        var hosts = new KnownHosts(KnownHostsFile("kh-alias"));
        var connector = new SftpConnector(hosts, server.KeysFolder, new SshAgent(agent.PipeName), config.Resolve);
        await using var fs = await connector.OpenAsync(RemoteLocation.Parse("sftp://testbox/upload")!, null, new Prompts(), default);
        Assert.NotNull(await fs.StatAsync("/upload", default));
        Assert.True(agent.SignRequests >= 1);
        Assert.StartsWith($"[127.0.0.1]:{SftpServer.Port} ", File.ReadAllText(hosts.File)); // the real host's key, as ssh records it
    }

    private sealed class NoClash : IClashResolver
    {
        public Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct) => Task.FromResult((Resolution.Replace, true));
    }
}
