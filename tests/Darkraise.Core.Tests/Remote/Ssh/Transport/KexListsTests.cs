using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class KexListsTests
{
    private const string KeyExchanges =
        "mlkem768x25519-sha256,curve25519-sha256,curve25519-sha256@libssh.org,"
        + "ecdh-sha2-nistp256,ecdh-sha2-nistp384,ecdh-sha2-nistp521";

    private const string SecurityKeys = "sk-ssh-ed25519@openssh.com,sk-ecdsa-sha2-nistp256@openssh.com";

    private const string PolicyOrder =
        "ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521,rsa-sha2-512,rsa-sha2-256," + SecurityKeys;

    private const string EcdsaCertificates =
        "ecdsa-sha2-nistp256-cert-v01@openssh.com,ecdsa-sha2-nistp384-cert-v01@openssh.com,"
        + "ecdsa-sha2-nistp521-cert-v01@openssh.com";

    private const string RsaCertificates = "rsa-sha2-512-cert-v01@openssh.com,rsa-sha2-256-cert-v01@openssh.com";

    private const string SecurityKeyCertificates =
        "sk-ssh-ed25519-cert-v01@openssh.com,sk-ecdsa-sha2-nistp256-cert-v01@openssh.com";

    private const string Certificates =
        "ssh-ed25519-cert-v01@openssh.com," + EcdsaCertificates + "," + RsaCertificates + "," + SecurityKeyCertificates;

    // What a verifier names for a host that one of its authorities covers: the types inside the blobs, where RSA has one alone.
    private const string EveryCertificateType =
        "ssh-ed25519-cert-v01@openssh.com," + EcdsaCertificates + ",ssh-rsa-cert-v01@openssh.com," + SecurityKeyCertificates;

    private const string RsaFirst =
        "rsa-sha2-512,rsa-sha2-256,ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521," + SecurityKeys;

    // Modern on a processor with AES instructions, whatever this one has.
    private static readonly SshAlgorithms Policy = new() { Ciphers = SshAlgorithms.CiphersFor(true) };

    // The markers say that this side takes an EXT_INFO (RFC 8308 section 2.1) and has strict key exchange, under the standard
    // name and the one OpenSSH uses (draft-ietf-sshm-strict-kex section 3.1).
    [Fact]
    public void The_first_offer_holds_the_policy_the_markers_and_no_compression()
    {
        KexLists offer = KexLists.Offer(Policy, [], ChaChaPlace.AsListed);

        Assert.Equal(KeyExchanges + ",ext-info-c,kex-strict-c,kex-strict-c-v00@openssh.com", Join(offer.KeyExchanges));
        Assert.Equal(PolicyOrder + "," + Certificates, Join(offer.HostKeys));
        Assert.Equal(16, offer.HostKeys.Count);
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
    // one is, because a changed order tells an observer that this side knows the host (CVE-2020-14145). The certificates stand
    // behind all of them while nobody asks for one.
    [Theory]
    [InlineData("", PolicyOrder)]
    [InlineData("ssh-ed25519", PolicyOrder)]
    [InlineData("ssh-rsa,ssh-ed25519", PolicyOrder)]
    [InlineData("ssh-ed25519,ssh-rsa", PolicyOrder)]
    [InlineData("ssh-rsa", RsaFirst)]
    [InlineData(
        "ecdsa-sha2-nistp384",
        "ecdsa-sha2-nistp384,ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp521,rsa-sha2-512,rsa-sha2-256," + SecurityKeys
    )]
    [InlineData(
        "ssh-rsa,ecdsa-sha2-nistp256",
        "ecdsa-sha2-nistp256,rsa-sha2-512,rsa-sha2-256,ssh-ed25519,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521," + SecurityKeys
    )]
    [InlineData(
        "sk-ssh-ed25519@openssh.com",
        "sk-ssh-ed25519@openssh.com,ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521,"
            + "rsa-sha2-512,rsa-sha2-256,sk-ecdsa-sha2-nistp256@openssh.com"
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

        Assert.Equal(expected + "," + Certificates, Join(offer.HostKeys));
    }

    // Three groups: the certificates of the types that the verifier named, the keys, and the other certificates. The first and
    // the last keep the policy's order, whatever order the verifier has, and the plain names stand as if no certificate had been
    // named.
    [Theory]
    [InlineData(EveryCertificateType, Certificates + "," + PolicyOrder)]
    [InlineData(EveryCertificateType + ",ssh-rsa", Certificates + "," + RsaFirst)]
    [InlineData("ssh-rsa,ssh-ed25519," + EveryCertificateType, Certificates + "," + PolicyOrder)]
    [InlineData(
        "ssh-rsa-cert-v01@openssh.com",
        RsaCertificates
            + ","
            + PolicyOrder
            + ",ssh-ed25519-cert-v01@openssh.com,"
            + EcdsaCertificates
            + ","
            + SecurityKeyCertificates
    )]
    [InlineData(
        "ssh-rsa-cert-v01@openssh.com,ssh-rsa,ssh-ed25519-cert-v01@openssh.com",
        "ssh-ed25519-cert-v01@openssh.com,"
            + RsaCertificates
            + ","
            + RsaFirst
            + ","
            + EcdsaCertificates
            + ","
            + SecurityKeyCertificates
    )]
    // The name of an algorithm is no type, and nobody has a type like the last one.
    [InlineData("rsa-sha2-512-cert-v01@openssh.com", PolicyOrder + "," + Certificates)]
    [InlineData("ssh-ed25519-cert", PolicyOrder + "," + Certificates)]
    public void A_certificate_that_was_asked_for_leads_and_the_others_stand_behind_the_keys(string knownKeyTypes, string expected)
    {
        KexLists offer = KexLists.Offer(Policy, knownKeyTypes.Split(','), ChaChaPlace.AsListed);

        Assert.Equal(expected, Join(offer.HostKeys));
    }

    // Each of the two lists stands for itself, and an empty one is an empty group.
    [Theory]
    [InlineData("", false)]
    [InlineData("ssh-ed25519-cert-v01@openssh.com", true)]
    [InlineData("ssh-rsa-cert-v01@openssh.com", false)]
    [InlineData("ssh-rsa", false)]
    public void The_offer_holds_the_keys_and_the_certificates_of_the_policy_and_no_others(string knownKeyType, bool leads)
    {
        string[] known = knownKeyType.Length == 0 ? [] : [knownKeyType];
        SshAlgorithms certificates = Policy with
        {
            HostKeys = [],
            HostCertificates = [SshSignatureAlgorithm.EcdsaNistP256, SshSignatureAlgorithm.Ed25519],
        };
        SshAlgorithms both = certificates with { HostKeys = [SshSignatureAlgorithm.EcdsaNistP384] };
        SshAlgorithms keys = certificates with { HostKeys = [SshSignatureAlgorithm.Ed25519], HostCertificates = [] };
        SshAlgorithms nothing = Policy with { HostKeys = [] };

        const string Ecdsa = "ecdsa-sha2-nistp256-cert-v01@openssh.com";
        const string Ed25519 = "ssh-ed25519-cert-v01@openssh.com";
        Assert.Equal(leads ? $"{Ed25519},{Ecdsa}" : $"{Ecdsa},{Ed25519}", Offered(certificates));
        Assert.Equal(leads ? $"{Ed25519},ecdsa-sha2-nistp384,{Ecdsa}" : $"ecdsa-sha2-nistp384,{Ecdsa},{Ed25519}", Offered(both));
        Assert.Equal("ssh-ed25519", Offered(keys));
        Assert.Equal("", Offered(nothing));

        string Offered(SshAlgorithms policy) => Join(KexLists.Offer(policy, known, ChaChaPlace.AsListed).HostKeys);
    }

    // Nothing enters the offer because the host is known by it.
    [Theory]
    [InlineData("ssh-ed25519", "ssh-ed25519,rsa-sha2-256")]
    [InlineData("ssh-rsa", "rsa-sha2-256,ssh-ed25519")]
    [InlineData("ecdsa-sha2-nistp256", "rsa-sha2-256,ssh-ed25519")]
    [InlineData("ssh-ed25519-cert-v01@openssh.com", "rsa-sha2-256,ssh-ed25519")]
    public void A_known_type_that_the_policy_does_not_have_is_not_offered(string knownKeyType, string expected)
    {
        SshAlgorithms narrow = Policy with
        {
            HostKeys = [SshSignatureAlgorithm.RsaSha256, SshSignatureAlgorithm.Ed25519],
            HostCertificates = [],
        };

        Assert.Equal(expected, Join(KexLists.Offer(narrow, [knownKeyType], ChaChaPlace.AsListed).HostKeys));
    }

    [Theory]
    [InlineData(nameof(ChaChaPlace.AsListed), true, "aes256-gcm,aes128-gcm,chacha20-poly1305,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.BehindGcm), true, "aes256-gcm,aes128-gcm,chacha20-poly1305,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.Absent), true, "aes256-gcm,aes128-gcm,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.BehindCtr), true, "aes256-gcm,aes128-gcm,aes256-ctr,aes128-ctr,chacha20-poly1305")]
    [InlineData(nameof(ChaChaPlace.AsListed), false, "chacha20-poly1305,aes256-gcm,aes128-gcm,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.BehindGcm), false, "aes256-gcm,aes128-gcm,chacha20-poly1305,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.Absent), false, "aes256-gcm,aes128-gcm,aes256-ctr,aes128-ctr")]
    [InlineData(nameof(ChaChaPlace.BehindCtr), false, "aes256-gcm,aes128-gcm,aes256-ctr,aes128-ctr,chacha20-poly1305")]
    public void Chacha20_stands_where_it_is_put(string place, bool hasAesInstructions, string expected)
    {
        SshAlgorithms policy = Policy with { Ciphers = SshAlgorithms.CiphersFor(hasAesInstructions) };

        KexLists offer = KexLists.Offer(policy, [], Enum.Parse<ChaChaPlace>(place));

        Assert.Equal(expected, Join(offer.CiphersToServer).Replace("@openssh.com", "", StringComparison.Ordinal));
        Assert.Equal(offer.CiphersToServer, offer.CiphersToClient);
    }

    [Fact]
    public void Chacha20_moves_behind_the_ciphers_it_is_put_behind_and_the_others_keep_their_order()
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
        Assert.Equal(
            "aes128-ctr,aes256-gcm@openssh.com,aes256-ctr,chacha20-poly1305@openssh.com",
            Join(KexLists.Offer(policy, [], ChaChaPlace.BehindCtr).CiphersToServer)
        );

        // Behind the last cipher in counter mode, and no further.
        SshAlgorithms gcmLast = Policy with
        {
            Ciphers = [SshCipherAlgorithm.Aes256Ctr, SshCipherAlgorithm.ChaCha20Poly1305, SshCipherAlgorithm.Aes128Gcm],
        };
        Assert.Equal(
            "aes256-ctr,chacha20-poly1305@openssh.com,aes128-gcm@openssh.com",
            Join(KexLists.Offer(gcmLast, [], ChaChaPlace.BehindCtr).CiphersToServer)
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

    [Theory]
    [InlineData("ext-info-c", true)]
    [InlineData("ext-info-s", true)]
    [InlineData("kex-strict-c", true)]
    [InlineData("kex-strict-s", true)]
    [InlineData("kex-strict-c-v00@openssh.com", true)]
    [InlineData("kex-strict-s-v00@openssh.com", true)]
    [InlineData("curve25519-sha256", false)]
    [InlineData("diffie-hellman-group14-sha1", false)]
    [InlineData("EXT-INFO-C", false)]
    [InlineData("", false)]
    public void A_marker_is_known_by_its_whole_name(string name, bool isMarker) =>
        Assert.Equal(isMarker, KexLists.IsMarker(name));

    private static string Join(IReadOnlyList<string> names) => string.Join(',', names);
}
