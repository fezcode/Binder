using System.Security.Cryptography;
using System.Text;
using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

public class KnownHostsTests
{
    // A throwaway ed25519 public key; its fingerprint as `ssh-keygen -lf` printed it.
    private const string KeyB64 = "AAAAC3NzaC1lZDI1NTE5AAAAIIxDahVDmNXXdIT0LEVAzyFxLF6Cg2JMtHggpNM3Jbn7";
    private const string KeyFingerprint = "SHA256:ym6NDti8OJse5W0Xv2h7v0RKEFvsUwui6fPTplMgpVA";
    private static readonly byte[] Key = Convert.FromBase64String(KeyB64);
    private static readonly byte[] Other = [.. Key[..^1], (byte)(Key[^1] ^ 1)];
    private const string Ed = "ssh-ed25519";

    private static KnownHosts With(TempTree t, params string[] lines)
    {
        string file = Path.Combine(t.Root, "known_hosts");
        File.WriteAllText(file, string.Join("\n", lines) + "\n");
        return new KnownHosts(file);
    }

    [Fact]
    public void Plain_HostAndKey_IsKnown()
    {
        using var t = new TempTree();
        var k = With(t, "# comment", "", $"alpha,beta.example {Ed} {KeyB64} me@pc", "garbage line");
        Assert.Equal(HostKeyStatus.Known, k.Check("alpha", 22, Ed, Key));
        Assert.Equal(HostKeyStatus.Known, k.Check("BETA.example", 22, Ed, Key));
        Assert.Equal(HostKeyStatus.Unknown, k.Check("gamma", 22, Ed, Key));
    }

    [Fact]
    public void PortForm_OnlyMatchesThatPort()
    {
        using var t = new TempTree();
        var k = With(t, $"[alpha]:2222 {Ed} {KeyB64}");
        Assert.Equal(HostKeyStatus.Known, k.Check("alpha", 2222, Ed, Key));
        Assert.Equal(HostKeyStatus.Unknown, k.Check("alpha", 22, Ed, Key));
    }

    [Fact]
    public void Hashed_Entry_Matches()
    {
        using var t = new TempTree();
        byte[] salt = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        string hash = Convert.ToBase64String(new HMACSHA1(salt).ComputeHash(Encoding.ASCII.GetBytes("[alpha]:2222")));
        var k = With(t, $"|1|{Convert.ToBase64String(salt)}|{hash} {Ed} {KeyB64}");
        Assert.Equal(HostKeyStatus.Known, k.Check("alpha", 2222, Ed, Key));
        Assert.Equal(HostKeyStatus.Unknown, k.Check("alpha", 22, Ed, Key));
    }

    [Fact]
    public void DifferentKeySameType_IsChanged()
    {
        using var t = new TempTree();
        var k = With(t, $"alpha {Ed} {KeyB64}");
        Assert.Equal(HostKeyStatus.Changed, k.Check("alpha", 22, Ed, Other));
    }

    [Fact]
    public void OtherKeyTypeOnly_IsAChangedIdentity_NotAFirstContact()
    {
        // A server we know (by another key type) must not be presented as one never seen.
        using var t = new TempTree();
        var k = With(t, $"alpha ecdsa-sha2-nistp256 {KeyB64}");
        Assert.Equal(HostKeyStatus.Changed, k.Check("alpha", 22, Ed, Key));
    }

    [Fact]
    public void KnownTypes_ListsWhatIsRecorded()
    {
        using var t = new TempTree();
        var k = With(t, $"alpha ecdsa-sha2-nistp256 {KeyB64}", $"alpha {Ed} {KeyB64}", $"beta ssh-rsa {KeyB64}");
        Assert.Equal(["ecdsa-sha2-nistp256", Ed], k.KnownTypes("alpha", 22).Order());
        Assert.Empty(k.KnownTypes("gamma", 22));
    }

    [Fact]
    public void Revoked_Refuses()
    {
        using var t = new TempTree();
        var k = With(t, $"@revoked * {Ed} {KeyB64}", $"alpha {Ed} {KeyB64}");
        Assert.Equal(HostKeyStatus.Revoked, k.Check("alpha", 22, Ed, Key));
        Assert.Equal(HostKeyStatus.Changed, k.Check("alpha", 22, Ed, Other));
    }

    [Fact]
    public void CertAuthority_IsIgnored()
    {
        using var t = new TempTree();
        var k = With(t, $"@cert-authority alpha {Ed} {KeyB64}");
        Assert.Equal(HostKeyStatus.Unknown, k.Check("alpha", 22, Ed, Key));
    }

    [Fact]
    public void Wildcard_AndNegation()
    {
        using var t = new TempTree();
        var k = With(t, $"*.example.com,!bad.example.com,host? {Ed} {KeyB64}");
        Assert.Equal(HostKeyStatus.Known, k.Check("a.example.com", 22, Ed, Key));
        Assert.Equal(HostKeyStatus.Known, k.Check("host1", 22, Ed, Key));
        Assert.Equal(HostKeyStatus.Unknown, k.Check("bad.example.com", 22, Ed, Key));
        Assert.Equal(HostKeyStatus.Unknown, k.Check("host12", 22, Ed, Key));
    }

    [Fact]
    public void Add_AppendsOpenSshLine_AndThenIsKnown()
    {
        using var t = new TempTree();
        string file = Path.Combine(t.Root, "ssh", "known_hosts");
        var k = new KnownHosts(file);
        Assert.Equal(HostKeyStatus.Unknown, k.Check("alpha", 22, Ed, Key));
        k.Add("alpha", 22, Ed, Key);
        k.Add("beta", 2222, Ed, Key);
        Assert.Equal([$"alpha {Ed} {KeyB64}", $"[beta]:2222 {Ed} {KeyB64}"], File.ReadAllLines(file));
        Assert.Equal(HostKeyStatus.Known, k.Check("alpha", 22, Ed, Key));
        Assert.Equal(HostKeyStatus.Known, k.Check("beta", 2222, Ed, Key));
    }

    [Fact]
    public void Add_KeepsExistingLines_WhenTheFileLacksAFinalNewline()
    {
        using var t = new TempTree();
        string file = Path.Combine(t.Root, "known_hosts");
        File.WriteAllText(file, $"old {Ed} {KeyB64}");
        new KnownHosts(file).Add("alpha", 22, Ed, Key);
        Assert.Equal([$"old {Ed} {KeyB64}", $"alpha {Ed} {KeyB64}"], File.ReadAllLines(file));
    }

    [Fact]
    public void Fingerprint_MatchesOpenSsh() => Assert.Equal(KeyFingerprint, KnownHosts.Fingerprint(Key));
}
