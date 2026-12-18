using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Security;
using Renci.SshNet.Security.Cryptography;

namespace Binder.Remote;

/// <summary>
/// The Windows OpenSSH agent (<c>\\.\pipe\openssh-ssh-agent</c>): lists the keys it holds and signs with them, so Binder
/// can sign in with keys that are only in the agent (or on hardware). Private keys never leave the agent. SSH.NET has
/// no agent support; this speaks the agent protocol's two requests Binder needs.
/// </summary>
public sealed class SshAgent(string pipeName = SshAgent.WindowsPipe)
{
    public const string WindowsPipe = "openssh-ssh-agent";
    private const byte RequestIdentities = 11, IdentitiesAnswer = 12, SignRequest = 13, SignResponse = 14;
    private const uint RsaSha256 = 2, RsaSha512 = 4;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(500);

    public sealed record Identity(byte[] Blob, string Comment);

    /// <summary>The agent's keys; empty when there is no agent (or it doesn't answer).</summary>
    public IReadOnlyList<Identity> Identities()
    {
        try
        {
            var reply = Request([RequestIdentities]);
            if (reply is not [IdentitiesAnswer, ..]) return [];
            int at = 1;
            uint count = ReadU32(reply, ref at);
            var list = new List<Identity>();
            for (uint i = 0; i < count && i < 64; i++)
                list.Add(new Identity(ReadString(reply, ref at), Encoding.UTF8.GetString(ReadString(reply, ref at))));
            return list;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException) { return []; }
    }

    /// <summary>The agent's keys as SSH.NET key sources (signing goes to the agent). Key types SSH.NET can't use are left out.</summary>
    public IReadOnlyList<IPrivateKeySource> KeySources()
    {
        var sources = new List<IPrivateKeySource>();
        foreach (var id in Identities())
        {
            try
            {
                var data = new SshKeyData(id.Blob);
                var algorithms = new List<HostAlgorithm>();
                switch (data.Name)
                {
                    case "ssh-ed25519":
                        algorithms.Add(new KeyHostAlgorithm("ssh-ed25519", new ED25519Key(data), new AgentSignature(this, id.Blob, 0)));
                        break;
                    case "ssh-rsa":
                        var rsa = new RsaKey(data);
                        algorithms.Add(new KeyHostAlgorithm("rsa-sha2-512", rsa, new AgentSignature(this, id.Blob, RsaSha512)));
                        algorithms.Add(new KeyHostAlgorithm("rsa-sha2-256", rsa, new AgentSignature(this, id.Blob, RsaSha256)));
                        algorithms.Add(new KeyHostAlgorithm("ssh-rsa", rsa, new AgentSignature(this, id.Blob, 0)));
                        break;
                    case "ecdsa-sha2-nistp256" or "ecdsa-sha2-nistp384" or "ecdsa-sha2-nistp521":
                        algorithms.Add(new KeyHostAlgorithm(data.Name, new EcdsaKey(data), new AgentSignature(this, id.Blob, 0)));
                        break;
                    default:
                        continue; // security keys (sk-…), certificates: not usable through SSH.NET
                }
                sources.Add(new AgentKeySource(algorithms));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or SshException) { }
        }
        return sources;
    }

    /// <summary>Asks the agent to sign; answers the signature's raw bytes (inside its algorithm wrapper).</summary>
    internal byte[] Sign(byte[] keyBlob, byte[] data, uint flags)
    {
        var reply = Request([SignRequest, .. String(keyBlob), .. String(data), .. U32(flags)]);
        if (reply is not [SignResponse, ..]) throw new SshException("The ssh-agent refused to sign (the key may need confirming, or it was removed).");
        int at = 1;
        var signature = ReadString(reply, ref at);
        int inner = 0;
        ReadString(signature, ref inner); // algorithm name
        return ReadString(signature, ref inner);
    }

    private byte[] Request(byte[] message)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
        pipe.Connect((int)ConnectTimeout.TotalMilliseconds);
        pipe.Write([.. U32((uint)message.Length), .. message]);
        var len = new byte[4];
        pipe.ReadExactly(len);
        uint n = BinaryPrimitives.ReadUInt32BigEndian(len);
        if (n is 0 or > 256 * 1024) throw new IOException("The ssh-agent sent an answer Binder can't read.");
        var reply = new byte[n];
        pipe.ReadExactly(reply);
        return reply;
    }

    private static byte[] U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); return b; }
    private static byte[] String(byte[] s) => [.. U32((uint)s.Length), .. s];
    private static uint ReadU32(byte[] m, ref int at) { uint v = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at, 4)); at += 4; return v; }
    private static byte[] ReadString(byte[] m, ref int at)
    {
        int n = checked((int)ReadU32(m, ref at));
        if (n < 0 || at + n > m.Length) throw new IndexOutOfRangeException();
        var r = m[at..(at + n)];
        at += n;
        return r;
    }

    private sealed class AgentKeySource(IReadOnlyCollection<HostAlgorithm> algorithms) : IPrivateKeySource
    {
        public IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms => algorithms;
    }

    /// <summary>Signs through the agent; Binder never verifies with it (verifying uses the public key alone).</summary>
    private sealed class AgentSignature(SshAgent agent, byte[] blob, uint flags) : DigitalSignature
    {
        public override byte[] Sign(byte[] input) => agent.Sign(blob, input, flags);
        public override bool Verify(byte[] input, byte[] signature) => throw new NotSupportedException();
    }
}
