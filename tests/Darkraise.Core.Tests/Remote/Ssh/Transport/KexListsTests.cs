using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class KexListsTests
{
    private const string KeyExchanges =
        "mlkem768x25519-sha256,curve25519-sha256,curve25519-sha256@libssh.org,"
        + "ecdh-sha2-nistp256,ecdh-sha2-nistp384,ecdh-sha2-nistp521";

    private const string PolicyOrder =
        "ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521,rsa-sha2-512,rsa-sha2-256";

    // Modern on a processor with AES instructions, whatever this one has.
    private static readonly SshAlgorithms Policy = new() { Ciphers = SshAlgorithms.CiphersFor(true) };

    // The markers say that this side takes an EXT_INFO (RFC 8308 section 2.1) and has strict key exchange, under the standard
    // name and the one OpenSSH uses (draft-ietf-sshm-strict-kex section 3.1).
    [Fact]
    public void The_first_offer_holds_the_policy_the_markers_and_no_compression()
    {
        KexLists offer = KexLists.Offer(Policy, [], ChaChaPlace.AsListed);

        Assert.Equal(KeyExchanges + ",ext-info-c,kex-strict-c,kex-strict-c-v00@openssh.com", Join(offer.KeyExchanges));
        Assert.Equal(PolicyOrder, Join(offer.HostKeys));
        Assert.Equal(
            "aes256-gcm@openssh.com,aes128-gcm@openssh.com,chacha20-poly1305@openssh.com,aes256-ctr,aes128-ctr",
            Join(offer.CiphersToServer)
        );
        Assert.Equal(offer.CiphersToServer, offer.CiphersToClient);
        Assert.Equal("hmac-sha2-512-etm@openssh.com,hmac-sha2-256-etm@openssh.com", Join(offer.MacsToServer));
        Assert.Equal(offer.MacsToServer, offer.MacsToClient);
        Assert.Equal("none", Join(offer.CompressionToServer));
        Assert.Equal("none", Join(offer.CompressionToClient));
    }

    // What OpenSSH's order_hostkeyalgs does. The order changes only when the policy's favourite type is not known and another
    // one is, because a changed order tells an observer that this side knows the host (CVE-2020-14145).
    [Theory]
    [InlineData("", PolicyOrder)]
    [InlineData("ssh-ed25519", PolicyOrder)]
    [InlineData("ssh-rsa,ssh-ed25519", PolicyOrder)]
    [InlineData("ssh-rsa", "rsa-sha2-512,rsa-sha2-256,ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521")]
    [InlineData(
        "ecdsa-sha2-nistp384",
        "ecdsa-sha2-nistp384,ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp521,rsa-sha2-512,rsa-sha2-256"
    )]
    [InlineData(
        "ssh-rsa,ecdsa-sha2-nistp256",
        "ecdsa-sha2-nistp256,rsa-sha2-512,rsa-sha2-256,ssh-ed25519,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521"
    )]
    [InlineData("ssh-dss", PolicyOrder)]
    [InlineData("rsa-sha2-512", PolicyOrder)]
    public void The_types_known_for_the_host_come_first(string knownKeyTypes, string expected)
    {
        KexLists offer = KexLists.Offer(
            Policy,
            knownKeyTypes.Split(',', StringSplitOptions.RemoveEmptyEntries),
            ChaChaPlace.AsListed
        );

        Assert.Equal(expected, Join(offer.HostKeys));
    }

    // Nothing enters the offer because the host is known by it.
    [Theory]
    [InlineData("ssh-ed25519", "ssh-ed25519,rsa-sha2-256")]
    [InlineData("ssh-rsa", "rsa-sha2-256,ssh-ed25519")]
    [InlineData("ecdsa-sha2-nistp256", "rsa-sha2-256,ssh-ed25519")]
    public void A_known_type_that_the_policy_does_not_have_is_not_offered(string knownKeyType, string expected)
    {
        SshAlgorithms narrow = Policy with { HostKeys = [SshSignatureAlgorithm.RsaSha256, SshSignatureAlgorithm.Ed25519] };

        Assert.Equal(expected, Join(KexLists.Offer(narrow, [knownKeyType], ChaChaPlace.AsListed).HostKeys));
    }

    [Theory]
    [InlineData(nameof(ChaChaPlace.AsListed), true, "aes256-gcm,aes128-gcm,chacha20-poly1305,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.BehindGcm), true, "aes256-gcm,aes128-gcm,chacha20-poly1305,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.Absent), true, "aes256-gcm,aes128-gcm,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.AsListed), false, "chacha20-poly1305,aes256-gcm,aes128-gcm,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.BehindGcm), false, "aes256-gcm,aes128-gcm,chacha20-poly1305,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.Absent), false, "aes256-gcm,aes128-gcm,aes256-ctr,aes128-ctr")]
    public void Chacha20_stands_where_it_is_put(string place, bool hasAesInstructions, string expected)
    {
        SshAlgorithms policy = Policy with { Ciphers = SshAlgorithms.CiphersFor(hasAesInstructions) };

        KexLists offer = KexLists.Offer(policy, [], Enum.Parse<ChaChaPlace>(place));

        Assert.Equal(expected, Join(offer.CiphersToServer).Replace("@openssh.com", "", StringComparison.Ordinal));
        Assert.Equal(offer.CiphersToServer, offer.CiphersToClient);
    }

    [Fact]
    public void Chacha20_moves_behind_gcm_alone_and_the_others_keep_their_order()
    {
        SshAlgorithms policy = Policy with
        {
            Ciphers =
            [
                SshCipherAlgorithm.ChaCha20Poly1305,
                SshCipherAlgorithm.Aes128Ctr,
                SshCipherAlgorithm.Aes256Gcm,
                SshCipherAlgorithm.Aes256Ctr,
            ],
        };
        SshAlgorithms withoutGcm = Policy with { Ciphers = [SshCipherAlgorithm.ChaCha20Poly1305, SshCipherAlgorithm.Aes256Ctr] };

        Assert.Equal(
            "aes128-ctr,aes256-gcm@openssh.com,chacha20-poly1305@openssh.com,aes256-ctr",
            Join(KexLists.Offer(policy, [], ChaChaPlace.BehindGcm).CiphersToServer)
        );
        Assert.Equal(
            "chacha20-poly1305@openssh.com,aes256-ctr",
            Join(KexLists.Offer(withoutGcm, [], ChaChaPlace.BehindGcm).CiphersToServer)
        );
    }

    [Fact]
    public void A_policy_without_chacha20_never_offers_it()
    {
        SshAlgorithms policy = Policy with { Ciphers = [SshCipherAlgorithm.Aes128Ctr, SshCipherAlgorithm.Aes256Gcm] };
        foreach (ChaChaPlace place in Enum.GetValues<ChaChaPlace>())
        {
            Assert.Equal("aes128-ctr,aes256-gcm@openssh.com", Join(KexLists.Offer(policy, [], place).CiphersToServer));
        }
    }

    // The markers speak in the first exchange alone. OpenSSH has left its own out of the later ones since release 9.7.
    [Fact]
    public void A_later_offer_is_the_same_without_the_markers()
    {
        KexLists first = KexLists.Offer(Policy, ["ssh-rsa"], ChaChaPlace.BehindGcm);

        KexLists later = first.ForRekey();

        Assert.Equal(KeyExchanges, Join(later.KeyExchanges));
        Assert.Equal(first with { KeyExchanges = later.KeyExchanges }, later);
        Assert.Equal(KeyExchanges + ",ext-info-c,kex-strict-c,kex-strict-c-v00@openssh.com", Join(first.KeyExchanges));
        KexLists servers = first with
        {
            KeyExchanges = ["ext-info-s", "curve25519-sha256", "kex-strict-s", "kex-strict-s-v00@openssh.com"],
        };
        Assert.Equal("curve25519-sha256", Join(servers.ForRekey().KeyExchanges));
    }

    private static string Join(IReadOnlyList<string> names) => string.Join(',', names);
}
