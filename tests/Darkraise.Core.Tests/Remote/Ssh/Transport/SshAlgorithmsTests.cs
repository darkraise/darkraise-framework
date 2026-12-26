using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class SshAlgorithmsTests
{
    private const string ModernSignatures =
        "ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521,rsa-sha2-512,rsa-sha2-256,"
        + "sk-ssh-ed25519@openssh.com,sk-ecdsa-sha2-nistp256@openssh.com";

    // The names as they go over the wire, written out: a member that an enum gains later must not turn up here by itself.
    [Fact]
    public void Modern_holds_these_names_in_this_order()
    {
        SshAlgorithms modern = SshAlgorithms.Modern;

        Assert.Equal(
            "mlkem768x25519-sha256,curve25519-sha256,curve25519-sha256@libssh.org,"
                + "ecdh-sha2-nistp256,ecdh-sha2-nistp384,ecdh-sha2-nistp521",
            string.Join(',', modern.KeyExchanges.Select(SshAlgorithms.NameOf))
        );
        Assert.Equal(ModernSignatures, string.Join(',', modern.HostKeys.Select(SshAlgorithms.NameOf)));
        Assert.Equal(ModernSignatures, string.Join(',', modern.UserKeys.Select(SshAlgorithms.NameOf)));
        Assert.Null(modern.HostCertificates);
        Assert.Null(modern.AuthoritySignatures);
        Assert.Null(modern.UserCertificates);
        Assert.Equal(ModernSignatures, Names(modern.HostCertificatesInEffect));
        Assert.Equal(ModernSignatures, Names(modern.AuthoritySignaturesInEffect));
        Assert.Equal(ModernSignatures, Names(modern.UserCertificatesInEffect));
        Assert.Equal(
            "hmac-sha2-512-etm@openssh.com,hmac-sha2-256-etm@openssh.com",
            string.Join(',', modern.Macs.Select(SshAlgorithms.NameOf))
        );
        Assert.Equal(2048, modern.MinimumRsaKeySize);
    }

    [Fact]
    public void Modern_puts_aes_first_only_where_the_processor_has_instructions_for_it()
    {
        const string WithInstructions =
            "aes256-gcm@openssh.com,aes128-gcm@openssh.com,chacha20-poly1305@openssh.com,aes256-ctr,aes128-ctr";
        const string WithoutInstructions =
            "chacha20-poly1305@openssh.com,aes256-gcm@openssh.com,aes128-gcm@openssh.com,aes256-ctr,aes128-ctr";

        Assert.Equal(WithInstructions, string.Join(',', SshAlgorithms.CiphersFor(true).Select(SshAlgorithms.NameOf)));
        Assert.Equal(WithoutInstructions, string.Join(',', SshAlgorithms.CiphersFor(false).Select(SshAlgorithms.NameOf)));
        Assert.Equal(
            KernelAcceleration.Aes ? WithInstructions : WithoutInstructions,
            string.Join(',', SshAlgorithms.Modern.Ciphers.Select(SshAlgorithms.NameOf))
        );
    }

    // The names are those of the IANA registry "SSH Protocol Parameters" and of OpenSSH's PROTOCOL.
    [Theory]
    [InlineData(SshKeyExchangeAlgorithm.MLKem768X25519Sha256, "mlkem768x25519-sha256")]
    [InlineData(SshKeyExchangeAlgorithm.Curve25519Sha256, "curve25519-sha256")]
    [InlineData(SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh, "curve25519-sha256@libssh.org")]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP256, "ecdh-sha2-nistp256")]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP384, "ecdh-sha2-nistp384")]
    [InlineData(SshKeyExchangeAlgorithm.EcdhNistP521, "ecdh-sha2-nistp521")]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512, "diffie-hellman-group16-sha512")]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512, "diffie-hellman-group18-sha512")]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256, "diffie-hellman-group14-sha256")]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256, "diffie-hellman-group-exchange-sha256")]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, "diffie-hellman-group14-sha1")]
    public void A_key_exchange_method_has_its_registered_name(SshKeyExchangeAlgorithm algorithm, string name)
    {
        Assert.Equal(name, SshAlgorithms.NameOf(algorithm));
        Assert.True(SshAlgorithmNames.TryParse(name, out SshKeyExchangeAlgorithm parsed));
        Assert.Equal(algorithm, parsed);
    }

    [Theory]
    [InlineData(SshCipherAlgorithm.Aes256Gcm, "aes256-gcm@openssh.com")]
    [InlineData(SshCipherAlgorithm.Aes128Gcm, "aes128-gcm@openssh.com")]
    [InlineData(SshCipherAlgorithm.ChaCha20Poly1305, "chacha20-poly1305@openssh.com")]
    [InlineData(SshCipherAlgorithm.Aes256Ctr, "aes256-ctr")]
    [InlineData(SshCipherAlgorithm.Aes128Ctr, "aes128-ctr")]
    public void A_cipher_has_its_registered_name(SshCipherAlgorithm algorithm, string name)
    {
        Assert.Equal(name, SshAlgorithms.NameOf(algorithm));
        Assert.True(SshAlgorithmNames.TryParse(name, out SshCipherAlgorithm parsed));
        Assert.Equal(algorithm, parsed);
    }

    [Theory]
    [InlineData(SshMacAlgorithm.HmacSha512Etm, "hmac-sha2-512-etm@openssh.com")]
    [InlineData(SshMacAlgorithm.HmacSha256Etm, "hmac-sha2-256-etm@openssh.com")]
    [InlineData(SshMacAlgorithm.HmacSha1Etm, "hmac-sha1-etm@openssh.com")]
    [InlineData(SshMacAlgorithm.HmacSha512, "hmac-sha2-512")]
    [InlineData(SshMacAlgorithm.HmacSha256, "hmac-sha2-256")]
    [InlineData(SshMacAlgorithm.HmacSha1, "hmac-sha1")]
    public void A_mac_has_its_registered_name(SshMacAlgorithm algorithm, string name)
    {
        Assert.Equal(name, SshAlgorithms.NameOf(algorithm));
        Assert.True(SshAlgorithmNames.TryParse(name, out SshMacAlgorithm parsed));
        Assert.Equal(algorithm, parsed);
    }

    [Fact]
    public void Every_member_has_a_name_of_its_own()
    {
        string[] names =
        [
            .. Enum.GetValues<SshKeyExchangeAlgorithm>().Select(SshAlgorithms.NameOf),
            .. Enum.GetValues<SshCipherAlgorithm>().Select(SshAlgorithms.NameOf),
            .. Enum.GetValues<SshMacAlgorithm>().Select(SshAlgorithms.NameOf),
            .. Enum.GetValues<SshSignatureAlgorithm>().Select(SshAlgorithms.NameOf),
        ];

        Assert.Equal(names.Length, names.Distinct().Count());
        Assert.DoesNotContain(string.Empty, names);
    }

    // Names are compared byte by byte (RFC 4251 section 6), so one in capitals is another one.
    [Theory]
    [InlineData("")]
    [InlineData("none")]
    [InlineData("CURVE25519-SHA256")]
    [InlineData("AES256-CTR")]
    [InlineData("aes256-ctr ")]
    [InlineData("aes192-ctr")]
    [InlineData("aes256-cbc")]
    [InlineData("hmac-md5")]
    [InlineData("diffie-hellman-group1-sha1")]
    [InlineData("ext-info-c")]
    [InlineData("kex-strict-c")]
    public void A_name_the_module_does_not_have_is_not_read(string name)
    {
        Assert.False(SshAlgorithmNames.TryParse(name, out SshKeyExchangeAlgorithm _));
        Assert.False(SshAlgorithmNames.TryParse(name, out SshCipherAlgorithm _));
        Assert.False(SshAlgorithmNames.TryParse(name, out SshMacAlgorithm _));
    }

    [Fact]
    public void A_value_that_is_not_defined_has_no_name()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SshAlgorithms.NameOf((SshKeyExchangeAlgorithm)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => SshAlgorithms.NameOf((SshCipherAlgorithm)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => SshAlgorithms.NameOf((SshMacAlgorithm)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => SshAlgorithms.NameOf((SshSignatureAlgorithm)99));
    }

    [Fact]
    public void A_list_that_is_empty_repeats_itself_or_holds_an_undefined_value_is_refused_by_name()
    {
        Refuses(
            nameof(SshAlgorithms.KeyExchanges),
            list => new SshAlgorithms { KeyExchanges = list },
            SshKeyExchangeAlgorithm.EcdhNistP256,
            (SshKeyExchangeAlgorithm)99
        );
        Refuses(
            nameof(SshAlgorithms.Ciphers),
            list => new SshAlgorithms { Ciphers = list },
            SshCipherAlgorithm.Aes128Ctr,
            (SshCipherAlgorithm)99
        );
        Refuses(
            nameof(SshAlgorithms.Macs),
            list => new SshAlgorithms { Macs = list },
            SshMacAlgorithm.HmacSha256Etm,
            (SshMacAlgorithm)99
        );
        RefusesList<SshSignatureAlgorithm>(
            nameof(SshAlgorithms.AuthoritySignatures),
            list => new SshAlgorithms { AuthoritySignatures = list },
            [],
            [SshSignatureAlgorithm.RsaSha256, SshSignatureAlgorithm.RsaSha256],
            [SshSignatureAlgorithm.RsaSha256, (SshSignatureAlgorithm)99]
        );
    }

    // No key and certificates alone, or no certificate at all. An empty list is not the null that follows the keys.
    [Fact]
    public void The_lists_of_keys_and_of_certificates_may_be_empty_and_refuse_the_rest_by_name()
    {
        (
            string Property,
            Func<IReadOnlyList<SshSignatureAlgorithm>, SshAlgorithms> Set,
            Func<SshAlgorithms, IReadOnlyList<SshSignatureAlgorithm>?> Get
        )[] lists =
        [
            (
                nameof(SshAlgorithms.HostKeys),
                static list => new SshAlgorithms { HostKeys = list },
                static policy => policy.HostKeys
            ),
            (
                nameof(SshAlgorithms.UserKeys),
                static list => new SshAlgorithms { UserKeys = list },
                static policy => policy.UserKeys
            ),
            (
                nameof(SshAlgorithms.HostCertificates),
                static list => new SshAlgorithms { HostCertificates = list },
                static policy => policy.HostCertificates
            ),
            (
                nameof(SshAlgorithms.UserCertificates),
                static list => new SshAlgorithms { UserCertificates = list },
                static policy => policy.UserCertificates
            ),
        ];
        foreach (
            (
                string property,
                Func<IReadOnlyList<SshSignatureAlgorithm>, SshAlgorithms> set,
                Func<SshAlgorithms, IReadOnlyList<SshSignatureAlgorithm>?> get
            ) in lists
        )
        {
            IReadOnlyList<SshSignatureAlgorithm>? empty = get(set([]));
            Assert.NotNull(empty);
            Assert.Empty(empty);
            RefusesList(
                property,
                set,
                [SshSignatureAlgorithm.RsaSha256, SshSignatureAlgorithm.RsaSha256],
                [SshSignatureAlgorithm.RsaSha256, (SshSignatureAlgorithm)99]
            );
        }

        Assert.Equal(
            nameof(SshAlgorithms.HostKeys),
            Assert.Throws<ArgumentNullException>(static () => new SshAlgorithms { HostKeys = null! }).ParamName
        );
        Assert.Equal(
            nameof(SshAlgorithms.UserKeys),
            Assert.Throws<ArgumentNullException>(static () => new SshAlgorithms { UserKeys = null! }).ParamName
        );
    }

    // Whoever narrowed the keys before there were certificates stays as narrow, authorities included. The user's side and the
    // host's have nothing to do with each other.
    [Fact]
    public void A_list_of_certificates_that_is_not_set_follows_the_keys()
    {
        var hosts = new SshAlgorithms { HostKeys = [SshSignatureAlgorithm.RsaSha256, SshSignatureAlgorithm.Ed25519] };
        Assert.Equal("rsa-sha2-256,ssh-ed25519", Names(hosts.HostCertificatesInEffect));
        Assert.Equal("rsa-sha2-256,ssh-ed25519", Names(hosts.AuthoritySignaturesInEffect));
        Assert.Equal(ModernSignatures, Names(hosts.UserCertificatesInEffect));

        var users = new SshAlgorithms { UserKeys = [SshSignatureAlgorithm.EcdsaNistP256] };
        Assert.Equal("ecdsa-sha2-nistp256", Names(users.UserCertificatesInEffect));
        Assert.Equal(ModernSignatures, Names(users.HostCertificatesInEffect));
        Assert.Equal(ModernSignatures, Names(users.AuthoritySignaturesInEffect));

        // It is worked out when it is read, so a copy with other keys follows those.
        SshAlgorithms copy = hosts with
        {
            HostKeys = [SshSignatureAlgorithm.EcdsaNistP521],
        };
        Assert.Equal("ecdsa-sha2-nistp521", Names(copy.HostCertificatesInEffect));
        Assert.Equal("ecdsa-sha2-nistp521", Names(copy.AuthoritySignaturesInEffect));
    }

    [Fact]
    public void A_list_of_certificates_that_is_set_holds_whatever_the_keys_are_and_wherever_it_stands()
    {
        var before = new SshAlgorithms
        {
            HostCertificates = [SshSignatureAlgorithm.RsaSha512],
            AuthoritySignatures = [SshSignatureAlgorithm.EcdsaNistP384, SshSignatureAlgorithm.Ed25519],
            UserCertificates = [SshSignatureAlgorithm.SecurityKeyEd25519],
            HostKeys = [SshSignatureAlgorithm.Ed25519],
            UserKeys = [],
        };
        var behind = new SshAlgorithms
        {
            HostKeys = [SshSignatureAlgorithm.Ed25519],
            UserKeys = [],
            HostCertificates = [SshSignatureAlgorithm.RsaSha512],
            AuthoritySignatures = [SshSignatureAlgorithm.EcdsaNistP384, SshSignatureAlgorithm.Ed25519],
            UserCertificates = [SshSignatureAlgorithm.SecurityKeyEd25519],
        };
        foreach (SshAlgorithms policy in new[] { before, behind })
        {
            Assert.Equal("rsa-sha2-512", Names(policy.HostCertificatesInEffect));
            Assert.Equal("ecdsa-sha2-nistp384,ssh-ed25519", Names(policy.AuthoritySignaturesInEffect));
            Assert.Equal("sk-ssh-ed25519@openssh.com", Names(policy.UserCertificatesInEffect));
            Assert.Equal("ssh-ed25519", Names(policy.HostKeys));
            Assert.Empty(policy.UserKeys);
        }
    }

    // Certificates alone: with no key to go by, every algorithm that certificates have holds for the authority.
    [Fact]
    public void Without_host_keys_an_authority_may_sign_with_everything_unless_a_list_says_otherwise()
    {
        var policy = new SshAlgorithms { HostKeys = [], HostCertificates = [SshSignatureAlgorithm.Ed25519] };
        Assert.Equal("ssh-ed25519", Names(policy.HostCertificatesInEffect));
        Assert.Equal(ModernSignatures, Names(policy.AuthoritySignaturesInEffect));

        SshAlgorithms narrow = policy with { AuthoritySignatures = [SshSignatureAlgorithm.RsaSha512] };
        Assert.Equal("rsa-sha2-512", Names(narrow.AuthoritySignaturesInEffect));

        var none = new SshAlgorithms { HostCertificates = [], UserCertificates = [] };
        Assert.Empty(none.HostCertificatesInEffect);
        Assert.Empty(none.UserCertificatesInEffect);
        Assert.Equal(ModernSignatures, Names(none.AuthoritySignaturesInEffect));
        Assert.Empty(new SshAlgorithms { HostKeys = [], UserKeys = [] }.HostCertificatesInEffect);
        Assert.Empty(new SshAlgorithms { HostKeys = [], UserKeys = [] }.UserCertificatesInEffect);
    }

    [Fact]
    public void A_policy_keeps_a_copy_of_the_list_it_was_given()
    {
        List<SshCipherAlgorithm> given = [SshCipherAlgorithm.Aes256Ctr, SshCipherAlgorithm.Aes128Ctr];
        var policy = new SshAlgorithms { Ciphers = given };

        given.Clear();
        given.Add(SshCipherAlgorithm.ChaCha20Poly1305);

        Assert.Equal("aes256-ctr,aes128-ctr", string.Join(',', policy.Ciphers.Select(SshAlgorithms.NameOf)));
        Assert.Throws<NotSupportedException>(() => ((IList<SshCipherAlgorithm>)policy.Ciphers).Clear());

        SshCipherAlgorithm[] array = [SshCipherAlgorithm.Aes256Ctr, SshCipherAlgorithm.Aes128Ctr];
        policy = new SshAlgorithms { Ciphers = array };
        array[0] = SshCipherAlgorithm.ChaCha20Poly1305;
        Assert.Equal("aes256-ctr,aes128-ctr", string.Join(',', policy.Ciphers.Select(SshAlgorithms.NameOf)));

        SshSignatureAlgorithm[] signatures = [SshSignatureAlgorithm.Ed25519];
        policy = new SshAlgorithms
        {
            HostCertificates = signatures,
            AuthoritySignatures = signatures,
            UserCertificates = signatures,
        };
        signatures[0] = SshSignatureAlgorithm.RsaSha256;
        Assert.Equal("ssh-ed25519", Names(policy.HostCertificatesInEffect));
        Assert.Equal("ssh-ed25519", Names(policy.AuthoritySignaturesInEffect));
        Assert.Equal("ssh-ed25519", Names(policy.UserCertificatesInEffect));
    }

    [Fact]
    public void An_initializer_that_sets_one_list_leaves_the_others_whole()
    {
        SshAlgorithms modern = SshAlgorithms.Modern;
        var narrow = new SshAlgorithms { HostKeys = [SshSignatureAlgorithm.Ed25519] };
        SshAlgorithms strict = narrow with { MinimumRsaKeySize = 4096 };

        foreach (SshAlgorithms policy in new[] { narrow, strict })
        {
            Assert.Equal(SshSignatureAlgorithm.Ed25519, Assert.Single(policy.HostKeys));
            Assert.Equal(modern.UserKeys, policy.UserKeys);
            Assert.Equal(modern.KeyExchanges, policy.KeyExchanges);
            Assert.Equal(modern.Ciphers, policy.Ciphers);
            Assert.Equal(modern.Macs, policy.Macs);
        }

        Assert.Equal(2048, narrow.MinimumRsaKeySize);
        Assert.Equal(4096, strict.MinimumRsaKeySize);
        Assert.Equal(8, modern.HostKeys.Count);
    }

    [Fact]
    public void The_least_rsa_key_has_from_1024_to_16384_bits()
    {
        Assert.Equal(1024, new SshAlgorithms { MinimumRsaKeySize = 1024 }.MinimumRsaKeySize);
        Assert.Equal(16_384, new SshAlgorithms { MinimumRsaKeySize = 16_384 }.MinimumRsaKeySize);
        foreach (int size in new[] { int.MinValue, 0, 1023, 16_385, int.MaxValue })
        {
            ArgumentOutOfRangeException refused = Assert.Throws<ArgumentOutOfRangeException>(() =>
                new SshAlgorithms { MinimumRsaKeySize = size }
            );
            Assert.Equal(nameof(SshAlgorithms.MinimumRsaKeySize), refused.ParamName);
        }
    }

    private static void Refuses<T>(string property, Func<IReadOnlyList<T>, SshAlgorithms> set, T member, T undefined)
    {
        Assert.Equal(property, Assert.Throws<ArgumentNullException>(() => set(null!)).ParamName);
        RefusesList(property, set, [], [member, member], [member, undefined]);
    }

    private static void RefusesList<T>(string property, Func<IReadOnlyList<T>, SshAlgorithms> set, params T[][] lists)
    {
        foreach (T[] list in lists)
        {
            Assert.Equal(property, Assert.Throws<ArgumentException>(() => set(list)).ParamName);
        }
    }

    private static string Names(IReadOnlyList<SshSignatureAlgorithm> algorithms) =>
        string.Join(',', algorithms.Select(SshAlgorithms.NameOf));
}
