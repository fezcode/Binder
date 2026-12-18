using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using Binder.Remote;
using Renci.SshNet;
using Renci.SshNet.Security;

namespace Binder.Core.Tests.Remote;

/// <summary>A stand-in for the Windows OpenSSH agent: answers identity and sign requests over a private pipe, signing
/// with a key it read from disk (as the real agent holds keys in memory).</summary>
public sealed class FakeAgent : IDisposable
{
    public string PipeName { get; } = "binder-test-agent-" + Guid.NewGuid().ToString("N");
    public string KeyFile { get; }
    public int SignRequests;
    private readonly PrivateKeyFile key;
    private readonly CancellationTokenSource stop = new();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "binder-agent", Guid.NewGuid().ToString("N"));

    /// <param name="existingKey">A key to hold (its .pub beside it); null = a fresh one.</param>
    public FakeAgent(string? existingKey = null)
    {
        Directory.CreateDirectory(folder);
        KeyFile = existingKey ?? Path.Combine(folder, "id_ed25519");
        if (existingKey is null)
        {
            var p = Process.Start(new ProcessStartInfo("ssh-keygen", $"-q -t ed25519 -N \"\" -C agent-test -f \"{KeyFile}\"") { UseShellExecute = false, CreateNoWindow = true })!;
            p.WaitForExit();
        }
        key = new PrivateKeyFile(KeyFile);
        next = NewPipe(); // listening before the constructor returns: a client never arrives too early
        _ = Task.Run(ServeAsync);
    }

    public byte[] PublicBlob => Convert.FromBase64String(File.ReadAllText(KeyFile + ".pub").Split(' ')[1]);

    private NamedPipeServerStream next;

    private NamedPipeServerStream NewPipe() =>
        new(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    private async Task ServeAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            var pipe = next;
            try { await pipe.WaitForConnectionAsync(stop.Token); next = NewPipe(); }
            catch (OperationCanceledException) { pipe.Dispose(); return; }
            _ = Task.Run(async () => { using (pipe) await AnswerAsync(pipe); });
        }
    }

    private async Task AnswerAsync(Stream pipe)
    {
        while (true)
        {
            var len = new byte[4];
            if (await pipe.ReadAtLeastAsync(len, 4, throwOnEndOfStream: false) < 4) return;
            var msg = new byte[BinaryPrimitives.ReadUInt32BigEndian(len)];
            await pipe.ReadExactlyAsync(msg);
            byte[] reply;
            if (msg[0] == 11) reply = [12, .. U32(1), .. Str(PublicBlob), .. Str("agent-test"u8.ToArray())];
            else if (msg[0] == 13)
            {
                Interlocked.Increment(ref SignRequests);
                int at = 1;
                Read(msg, ref at); // key blob
                var data = Read(msg, ref at);
                var sig = key.Key.Sign(data);
                reply = [14, .. Str([.. Str("ssh-ed25519"u8.ToArray()), .. Str(sig)])];
            }
            else reply = [5]; // failure
            await pipe.WriteAsync((byte[])[.. U32((uint)reply.Length), .. reply]);
        }
    }

    private static byte[] U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); return b; }
    private static byte[] Str(byte[] s) => [.. U32((uint)s.Length), .. s];
    private static byte[] Read(byte[] m, ref int at) { int n = (int)BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at)); var r = m[(at + 4)..(at + 4 + n)]; at += 4 + n; return r; }

    public void Dispose()
    {
        stop.Cancel();
        key.Dispose();
        try { Directory.Delete(folder, true); } catch (Exception) { }
    }
}

public class SshAgentTests
{
    [Fact]
    public void NoAgent_MeansNoKeys()
    {
        var agent = new SshAgent("binder-no-such-agent-" + Guid.NewGuid().ToString("N"));
        Assert.Empty(agent.Identities());
        Assert.Empty(agent.KeySources());
    }

    [Fact]
    public void Identities_AreListed()
    {
        using var fake = new FakeAgent();
        var ids = new SshAgent(fake.PipeName).Identities();
        var id = Assert.Single(ids);
        Assert.Equal(fake.PublicBlob, id.Blob);
        Assert.Equal("agent-test", id.Comment);
    }

    [Fact]
    public void AgentKeys_SignVerifiably_WithoutThePrivateKey()
    {
        using var fake = new FakeAgent();
        var source = Assert.Single(new SshAgent(fake.PipeName).KeySources());
        var alg = (KeyHostAlgorithm)Assert.Single(source.HostKeyAlgorithms);
        Assert.Equal("ssh-ed25519", alg.Name);
        byte[] data = "session data to sign"u8.ToArray();
        byte[] signed = alg.Sign(data);
        Assert.True(new KeyHostAlgorithm("ssh-ed25519", new ED25519Key(new SshKeyData(fake.PublicBlob))).VerifySignature(data, signed));
        Assert.Equal(1, fake.SignRequests);
    }
}
