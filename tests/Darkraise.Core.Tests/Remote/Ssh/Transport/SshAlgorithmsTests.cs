using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class SshAlgorithmsTests
{
    private const string ModernSignatures =
        "ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521,rsa-sha2-512,rsa-sha2-256";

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
    [InlineData("hmac-sha2-256")]
    [InlineData("diffie-hellman-group14-sha256")]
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
        Refuses(
            nameof(SshAlgorithms.HostKeys),
            list => new SshAlgorithms { HostKeys = list },
            SshSignatureAlgorithm.RsaSha256,
            (SshSignatureAlgorithm)99
        );
        Refuses(
            nameof(SshAlgorithms.UserKeys),
            list => new SshAlgorithms { UserKeys = list },
            SshSignatureAlgorithm.RsaSha256,
            (SshSignatureAlgorithm)99
        );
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
        Assert.Equal(6, modern.HostKeys.Count);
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
        foreach (T[] list in new T[][] { [], [member, member], [member, undefined] })
        {
            Assert.Equal(property, Assert.Throws<ArgumentException>(() => set(list)).ParamName);
        }
    }
}
