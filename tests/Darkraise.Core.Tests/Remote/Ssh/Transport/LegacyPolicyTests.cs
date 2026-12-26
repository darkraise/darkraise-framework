using System.Text.Json;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// What SshAlgorithms.Legacy adds and where it changes nothing: its lists, the place of ChaCha20 in its offer, and what it agrees
// on with servers of several ages.
public sealed class LegacyPolicyTests
{
    private const string ModernKeyExchanges =
        "mlkem768x25519-sha256,curve25519-sha256,curve25519-sha256@libssh.org,"
        + "ecdh-sha2-nistp256,ecdh-sha2-nistp384,ecdh-sha2-nistp521";

    private const string OldKeyExchanges =
        "diffie-hellman-group16-sha512,diffie-hellman-group18-sha512,diffie-hellman-group14-sha256,"
        + "diffie-hellman-group-exchange-sha256,diffie-hellman-group14-sha1";

    private const string Markers = "ext-info-c,kex-strict-c,kex-strict-c-v00@openssh.com";

    private const string RsaWithSha2 = "rsa-sha2-512,rsa-sha2-256";
    private const string OtherKeys = "ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521";
    private const string SecurityKeys = "sk-ssh-ed25519@openssh.com,sk-ecdsa-sha2-nistp256@openssh.com";
    private const string ModernSignatures = OtherKeys + "," + RsaWithSha2 + "," + SecurityKeys;

    private const string Certificates =
        "ssh-ed25519-cert-v01@openssh.com,ecdsa-sha2-nistp256-cert-v01@openssh.com,"
        + "ecdsa-sha2-nistp384-cert-v01@openssh.com,ecdsa-sha2-nistp521-cert-v01@openssh.com,"
        + "rsa-sha2-512-cert-v01@openssh.com,rsa-sha2-256-cert-v01@openssh.com,"
        + "sk-ssh-ed25519-cert-v01@openssh.com,sk-ecdsa-sha2-nistp256-cert-v01@openssh.com";

    private const string ModernMacs = "hmac-sha2-512-etm@openssh.com,hmac-sha2-256-etm@openssh.com";
    private const string OldMacs = "hmac-sha1-etm@openssh.com,hmac-sha2-512,hmac-sha2-256,hmac-sha1";

    // Every Dropbear from 2020.79 to 2022.83 has ChaCha20 and counter mode, and neither GCM nor strict key exchange.
    private static readonly KexLists Dropbear2022 = Server(
        "curve25519-sha256",
        "ssh-ed25519",
        "chacha20-poly1305@openssh.com,aes128-ctr,aes256-ctr",
        "hmac-sha1,hmac-sha2-256"
    );

    // From common-algo.c and options.h of that release, the last one without elliptic curves.
    private static readonly KexLists Dropbear2013 = Server(
        "diffie-hellman-group1-sha1,diffie-hellman-group14-sha1,kexguess2@matt.ucc.asn.au",
        "ssh-rsa",
        "aes128-ctr,3des-ctr,aes256-ctr,aes128-cbc,3des-cbc,aes256-cbc,twofish256-cbc,twofish-cbc,twofish128-cbc",
        "hmac-sha1-96,hmac-sha1,hmac-md5"
    );

    // Up to date, except that it has no cipher with a tag of its own, so that the MACs count.
    private static readonly KexLists CounterMode = Server(
        "curve25519-sha256",
        "ssh-ed25519",
        "aes256-ctr",
        "hmac-sha2-512-etm@openssh.com"
    );

    [Fact]
    public void Legacy_holds_these_names_in_this_order()
    {
        SshAlgorithms legacy = SshAlgorithms.Legacy;

        Assert.Equal(ModernKeyExchanges + "," + OldKeyExchanges, Join(legacy.KeyExchanges.Select(SshAlgorithms.NameOf)));
        Assert.Equal(ModernMacs + "," + OldMacs, Join(legacy.Macs.Select(SshAlgorithms.NameOf)));
        Assert.Equal(ModernSignatures + ",ssh-rsa", Names(legacy.HostKeys));
        Assert.Equal(ModernSignatures + ",ssh-rsa", Names(legacy.UserKeys));
        Assert.Equal(SshAlgorithms.Modern.Ciphers, legacy.Ciphers);
        Assert.Null(legacy.HostCertificates);
        Assert.Null(legacy.AuthoritySignatures);
        Assert.Null(legacy.UserCertificates);
        Assert.Equal(1024, legacy.MinimumRsaKeySize);
    }

    [Fact]
    public void Ten_algorithms_are_in_legacy_alone()
    {
        Assert.Equal(
            OldKeyExchanges,
            Join(Enum.GetValues<SshKeyExchangeAlgorithm>().Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf))
        );
        Assert.Equal(OldMacs, Join(Enum.GetValues<SshMacAlgorithm>().Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf)));
        Assert.Equal(
            SshSignatureAlgorithm.RsaSha1,
            Assert.Single(Enum.GetValues<SshSignatureAlgorithm>(), SshAlgorithms.IsLegacy)
        );

        // Whether a signature algorithm is one of them is read from the host keys, so the login keys have to say the same.
        Assert.Equal(
            Enum.GetValues<SshSignatureAlgorithm>().Where(SshAlgorithms.IsLegacy),
            SshAlgorithms.Legacy.UserKeys.Except(SshAlgorithms.Modern.UserKeys)
        );
    }

    // By the names, because what counts as old is itself read from what Modern holds.
    [Fact]
    public void No_policy_holds_one_of_them_that_did_not_ask_for_it()
    {
        string[] old = [.. OldKeyExchanges.Split(','), .. OldMacs.Split(','), "ssh-rsa"];
        SshAlgorithms[] policies =
        [
            SshAlgorithms.Modern,
            new SshAlgorithms(),
            new SshAlgorithms { MinimumRsaKeySize = 1024 },
            SshAlgorithms.Modern with
            {
                HostKeys = [SshSignatureAlgorithm.Ed25519],
            },
        ];

        foreach (SshAlgorithms policy in policies)
        {
            Assert.Empty(old.Intersect(policy.KeyExchanges.Select(SshAlgorithms.NameOf)));
            Assert.Empty(old.Intersect(policy.Macs.Select(SshAlgorithms.NameOf)));
            Assert.Empty(old.Intersect(policy.HostKeys.Select(SshAlgorithms.NameOf)));
            Assert.Empty(old.Intersect(policy.UserKeys.Select(SshAlgorithms.NameOf)));
        }
    }

    // One object of each profile serves every connection of the process. A list that a cast makes writable would bring an old
    // algorithm into connections that never asked for one. An array would refuse to be cleared too, but not to be written to.
    [Fact]
    public void No_list_that_the_connections_share_can_be_written_to()
    {
        foreach (SshAlgorithms policy in new[] { SshAlgorithms.Modern, SshAlgorithms.Legacy })
        {
            RequireReadOnly(policy.KeyExchanges);
            RequireReadOnly(policy.Ciphers);
            RequireReadOnly(policy.Macs);
            RequireReadOnly(policy.HostKeys);
            RequireReadOnly(policy.UserKeys);
        }

        RequireReadOnly(SshSignatureAlgorithms.ForCertificates);

        static void RequireReadOnly<T>(IReadOnlyList<T> list) =>
            Assert.Throws<NotSupportedException>(() =>
            {
                ((IList<T>)list)[0] = list[0];
            });
    }

    // By default OpenSSH has taken no certificate that was signed this way since release 8.2.
    [Fact]
    public void Rsa_with_sha1_goes_with_no_certificate_whichever_list_names_it()
    {
        SshSignatureAlgorithm[] both = [SshSignatureAlgorithm.RsaSha1, SshSignatureAlgorithm.RsaSha256];
        SshSignatureAlgorithm[] alone = [SshSignatureAlgorithm.RsaSha1];

        AssertCertificates(SshAlgorithms.Legacy, ModernSignatures, ModernSignatures, ModernSignatures);
        AssertCertificates(
            new SshAlgorithms
            {
                HostCertificates = both,
                AuthoritySignatures = both,
                UserCertificates = both,
            },
            "rsa-sha2-256",
            "rsa-sha2-256",
            "rsa-sha2-256"
        );
        AssertCertificates(
            new SshAlgorithms
            {
                HostCertificates = alone,
                AuthoritySignatures = alone,
                UserCertificates = alone,
            },
            "",
            "",
            ""
        );

        // The authorities follow the keys as far as certificates have them, and without one there is nothing to follow.
        AssertCertificates(new SshAlgorithms { HostKeys = alone, UserKeys = alone }, "", ModernSignatures, "");
    }

    [Fact]
    public void The_offer_of_legacy_has_the_old_names_behind_the_others()
    {
        KexLists offer = KexLists.Offer(Legacy(hasAesInstructions: true), [], ChaChaPlace.AsListed);

        Assert.Equal(ModernKeyExchanges + "," + OldKeyExchanges + "," + Markers, Join(offer.KeyExchanges));
        Assert.Equal(ModernSignatures + ",ssh-rsa," + Certificates, Join(offer.HostKeys));
        Assert.Equal(ModernMacs + "," + OldMacs, Join(offer.MacsToServer));
        Assert.Equal(offer.MacsToServer, offer.MacsToClient);
    }

    // An RSA key that is known stands in front with all three of its algorithms, SHA-1 last. A verifier that names the type of an
    // RSA certificate has said nothing of the key.
    [Theory]
    [InlineData("ssh-rsa", RsaWithSha2 + ",ssh-rsa," + OtherKeys + "," + SecurityKeys + "," + Certificates)]
    [InlineData("ssh-ed25519,ssh-rsa", ModernSignatures + ",ssh-rsa," + Certificates)]
    [InlineData(
        "ssh-rsa-cert-v01@openssh.com",
        "rsa-sha2-512-cert-v01@openssh.com,rsa-sha2-256-cert-v01@openssh.com,"
            + ModernSignatures
            + ",ssh-rsa,ssh-ed25519-cert-v01@openssh.com,ecdsa-sha2-nistp256-cert-v01@openssh.com,"
            + "ecdsa-sha2-nistp384-cert-v01@openssh.com,ecdsa-sha2-nistp521-cert-v01@openssh.com,"
            + "sk-ssh-ed25519-cert-v01@openssh.com,sk-ecdsa-sha2-nistp256-cert-v01@openssh.com"
    )]
    public void A_known_rsa_key_brings_its_oldest_algorithm_to_the_front_too(string knownKeyTypes, string expected)
    {
        KexLists offer = KexLists.Offer(SshAlgorithms.Legacy, knownKeyTypes.Split(','), ChaChaPlace.AsListed);

        Assert.Equal(expected, Join(offer.HostKeys));
    }

    // Dropbear 2019.78 and older look at the first 20 names, and find no match at all in a list of more than 1,300 bytes. What is
    // known of the host, its keys and the certificates that a verifier asks for, moves names and adds none.
    [Theory]
    [InlineData("")]
    [InlineData("ssh-rsa")]
    [InlineData("ssh-rsa,ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521")]
    [InlineData("ssh-rsa-cert-v01@openssh.com")]
    [InlineData("ssh-rsa,ssh-rsa-cert-v01@openssh.com,ssh-ed25519-cert-v01@openssh.com,ecdsa-sha2-nistp256-cert-v01@openssh.com")]
    public void No_list_of_the_offer_is_too_long_for_an_old_server(string knownKeyTypes)
    {
        KexLists unknown = KexLists.Offer(SshAlgorithms.Legacy, [], ChaChaPlace.AsListed);
        KexLists offer = KexLists.Offer(SshAlgorithms.Legacy, knownKeyTypes.Split(','), ChaChaPlace.AsListed);
        Assert.Equal(unknown.HostKeys.Order(StringComparer.Ordinal), offer.HostKeys.Order(StringComparer.Ordinal));
        IReadOnlyList<string>[] lists =
        [
            offer.KeyExchanges,
            offer.HostKeys,
            offer.CiphersToServer,
            offer.CiphersToClient,
            offer.MacsToServer,
            offer.MacsToClient,
            offer.CompressionToServer,
            offer.CompressionToClient,
        ];

        foreach (IReadOnlyList<string> list in lists)
        {
            Assert.InRange(list.Count, 1, 20);
            Assert.InRange(Join(list).Length, 1, 1300);
        }
    }

    // Under a policy with a MAC of an old server ChaCha20 steps back also from behind GCM. Everything else about it is as under
    // Modern, and a policy that leaves the server no other choice waits for nothing.
    [Fact]
    public void The_policy_and_the_server_decide_where_chacha20_stands()
    {
        const SshCipherAlgorithm Gcm = SshCipherAlgorithm.Aes256Gcm;
        const SshCipherAlgorithm ChaCha = SshCipherAlgorithm.ChaCha20Poly1305;
        const SshCipherAlgorithm Ctr = SshCipherAlgorithm.Aes128Ctr;
        IReadOnlyList<SshMacAlgorithm> modern = SshAlgorithms.Modern.Macs;
        SshMacAlgorithm[] old = [SshMacAlgorithm.HmacSha512Etm, SshMacAlgorithm.HmacSha1];
        KexLists strict = Dropbear2022 with { KeyExchanges = ["curve25519-sha256", "kex-strict-s-v00@openssh.com"] };
        (
            IReadOnlyList<SshCipherAlgorithm> Ciphers,
            IReadOnlyList<SshMacAlgorithm> Macs,
            bool Waits,
            ChaChaPlace Silent,
            ChaChaPlace NotStrict
        )[] rows =
        [
            (SshAlgorithms.CiphersFor(true), modern, false, ChaChaPlace.AsListed, ChaChaPlace.AsListed),
            (SshAlgorithms.CiphersFor(false), modern, true, ChaChaPlace.BehindGcm, ChaChaPlace.Absent),
            ([ChaCha, Ctr], modern, true, ChaChaPlace.BehindGcm, ChaChaPlace.Absent),
            ([ChaCha], modern, false, ChaChaPlace.AsListed, ChaChaPlace.AsListed),
            ([Ctr, ChaCha], modern, false, ChaChaPlace.AsListed, ChaChaPlace.AsListed),
            (SshAlgorithms.CiphersFor(true), SshAlgorithms.Legacy.Macs, true, ChaChaPlace.BehindCtr, ChaChaPlace.Absent),
            (SshAlgorithms.CiphersFor(false), SshAlgorithms.Legacy.Macs, true, ChaChaPlace.BehindCtr, ChaChaPlace.Absent),
            (SshAlgorithms.CiphersFor(true), old, true, ChaChaPlace.BehindCtr, ChaChaPlace.Absent),
            ([Ctr, ChaCha, SshCipherAlgorithm.Aes256Ctr], old, true, ChaChaPlace.BehindCtr, ChaChaPlace.Absent),
            ([ChaCha], old, false, ChaChaPlace.AsListed, ChaChaPlace.AsListed),
            ([Ctr, ChaCha], old, false, ChaChaPlace.AsListed, ChaChaPlace.AsListed),
            ([Gcm, ChaCha], old, false, ChaChaPlace.AsListed, ChaChaPlace.AsListed),
            ([Gcm, Ctr], old, false, ChaChaPlace.AsListed, ChaChaPlace.AsListed),
            ([ChaCha, Gcm], old, true, ChaChaPlace.BehindGcm, ChaChaPlace.Absent),
        ];

        foreach (
            (
                IReadOnlyList<SshCipherAlgorithm> ciphers,
                IReadOnlyList<SshMacAlgorithm> macs,
                bool waits,
                ChaChaPlace silent,
                ChaChaPlace notStrict
            ) in rows
        )
        {
            var policy = new SshAlgorithms { Ciphers = ciphers, Macs = macs };
            string name = Join(ciphers.Select(SshAlgorithms.NameOf)) + " with " + Join(macs.Select(SshAlgorithms.NameOf));

            Assert.Equal((name, waits), (name, KexLists.WaitsForServer(policy)));
            Assert.Equal((name, silent), (name, KexLists.PlaceFor(policy, null)));
            Assert.Equal((name, notStrict), (name, KexLists.PlaceFor(policy, Dropbear2022)));
            Assert.Equal((name, ChaChaPlace.AsListed), (name, KexLists.PlaceFor(policy, strict)));
        }
    }

    // RFC 4253 section 7.1, written out: what Modern sends is held as bytes, so that nothing this profile adds can reach it. The
    // 16 random bytes in front are the only part that differs from one message to the next.
    [Fact]
    public void What_modern_sends_is_not_changed_by_a_byte()
    {
        const string Gcm = "aes256-gcm@openssh.com,aes128-gcm@openssh.com";
        const string ChaCha = "chacha20-poly1305@openssh.com";
        const string Ctr = "aes256-ctr,aes128-ctr";
        const string RsaFirst = RsaWithSha2 + "," + OtherKeys + "," + SecurityKeys;
        KexLists strict = Dropbear2022 with { KeyExchanges = ["curve25519-sha256", "kex-strict-s"] };
        (bool HasAesInstructions, KexLists? Server, string[] KnownKeyTypes, string HostKeys, string Ciphers)[] rows =
        [
            (true, null, [], ModernSignatures, $"{Gcm},{ChaCha},{Ctr}"),
            (true, Dropbear2022, [], ModernSignatures, $"{Gcm},{ChaCha},{Ctr}"),
            (true, strict, ["ssh-rsa"], RsaFirst, $"{Gcm},{ChaCha},{Ctr}"),
            (false, null, [], ModernSignatures, $"{Gcm},{ChaCha},{Ctr}"),
            (false, Dropbear2022, ["ssh-rsa"], RsaFirst, $"{Gcm},{Ctr}"),
            (false, strict, [], ModernSignatures, $"{ChaCha},{Gcm},{Ctr}"),
        ];

        foreach ((bool hasAes, KexLists? server, string[] knownKeyTypes, string hostKeys, string ciphers) in rows)
        {
            SshAlgorithms policy = Modern(hasAes);

            KexInit sent = KexInit.Create(KexLists.Offer(policy, knownKeyTypes, KexLists.PlaceFor(policy, server)));

            string[] lists =
            [
                ModernKeyExchanges + "," + Markers,
                hostKeys + "," + Certificates,
                ciphers,
                ciphers,
                ModernMacs,
                ModernMacs,
                "none",
                "none",
                "",
                "",
            ];
            byte[] expected = [.. lists.SelectMany(static list => KeyWire.Text(list)), 0, 0, 0, 0, 0];
            Assert.Equal(20, (int)sent.Payload.Span[0]);
            Assert.Equal(expected, sent.Payload.Span[17..].ToArray());
        }
    }

    // What the profile is for: a server of 2022 that Modern does not reach, because one cipher that they have in common is not
    // safe with it and there is no MAC for the others. The offer is held back until the server's has come; `late` is the one that
    // goes out when nothing came.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_server_with_chacha20_and_without_strict_key_exchange_gets_counter_mode(bool hasAesInstructions)
    {
        SshAlgorithms policy = Legacy(hasAesInstructions);
        KexLists inTime = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, Dropbear2022));
        KexLists late = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, null));

        foreach (KexLists offer in new[] { inTime, late })
        {
            KexAgreement agreement = KexNegotiation.Negotiate(offer, Dropbear2022);

            Assert.Equal(SshCipherAlgorithm.Aes256Ctr, agreement.CipherToServer);
            Assert.Equal(SshCipherAlgorithm.Aes256Ctr, agreement.CipherToClient);
            Assert.Equal(SshMacAlgorithm.HmacSha256, agreement.MacToServer);
            Assert.Equal(SshMacAlgorithm.HmacSha256, agreement.MacToClient);
            Assert.Equal("hmac-sha2-256", Join(agreement.LegacyAlgorithms));
        }

        const string Others = "aes256-gcm@openssh.com,aes128-gcm@openssh.com,aes256-ctr,aes128-ctr";
        Assert.Equal(Others, Join(inTime.CiphersToServer));
        Assert.Equal(Others + ",chacha20-poly1305@openssh.com", Join(late.CiphersToServer));
    }

    // The order of the ciphers decides what Modern fails with there. Where GCM leads, the offer went out before the server's and
    // ChaCha20 is agreed on, which the transport refuses by itself.
    [Fact]
    public void Modern_does_not_reach_that_server_and_the_refusal_says_that_legacy_would()
    {
        SshAlgorithms policy = Modern(hasAesInstructions: false);
        KexLists offer = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, Dropbear2022));

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(offer, Dropbear2022));

        Assert.Equal(SshAlgorithmKind.Mac, refused.Kind);
        Assert.Equal(ModernMacs, Join(refused.ClientAlgorithms));
        Assert.Equal("hmac-sha1,hmac-sha2-256", Join(refused.ServerAlgorithms));
        Assert.True(refused.LegacyWouldHelp);

        policy = Modern(hasAesInstructions: true);
        offer = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, Dropbear2022));
        Assert.Equal(SshCipherAlgorithm.ChaCha20Poly1305, KexNegotiation.Negotiate(offer, Dropbear2022).CipherToServer);
        Assert.False(KexNegotiation.IsStrict(offer, Dropbear2022));
        Assert.True(KexNegotiation.NeedsLegacy(Dropbear2022));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_server_of_2013_is_reached_by_legacy_alone(bool hasAesInstructions)
    {
        SshAlgorithms modern = Modern(hasAesInstructions);
        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() =>
            KexNegotiation.Negotiate(KexLists.Offer(modern, [], KexLists.PlaceFor(modern, Dropbear2013)), Dropbear2013)
        );
        Assert.Equal(SshAlgorithmKind.KeyExchange, refused.Kind);
        Assert.True(refused.LegacyWouldHelp);

        SshAlgorithms legacy = Legacy(hasAesInstructions);
        foreach (KexLists? seen in new[] { Dropbear2013, null })
        {
            KexAgreement agreement = KexNegotiation.Negotiate(
                KexLists.Offer(legacy, [], KexLists.PlaceFor(legacy, seen)),
                Dropbear2013
            );

            Assert.Equal(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, agreement.KeyExchange);
            Assert.Equal(SshSignatureAlgorithm.RsaSha1, agreement.HostKey);
            Assert.False(agreement.IsHostCertificate);
            Assert.Equal(SshCipherAlgorithm.Aes256Ctr, agreement.CipherToServer);
            Assert.Equal(SshCipherAlgorithm.Aes256Ctr, agreement.CipherToClient);
            Assert.Equal(SshMacAlgorithm.HmacSha1, agreement.MacToServer);
            Assert.Equal(SshMacAlgorithm.HmacSha1, agreement.MacToClient);
            Assert.Equal("diffie-hellman-group14-sha1,ssh-rsa,hmac-sha1", Join(agreement.LegacyAlgorithms));
        }
    }

    // The lists that tools/remote/offers.json records of the servers of the SSH tests.
    [Theory]
    [InlineData("openssh-10.6")]
    [InlineData("openssh-8.9")]
    [InlineData("dropbear-2026.94")]
    public void A_server_that_modern_reaches_gets_the_same_from_legacy(string id)
    {
        KexLists server = Recorded(id);
        foreach (bool hasAesInstructions in new[] { true, false })
        {
            KexAgreement modern = Agree(Modern(hasAesInstructions), server);
            KexAgreement legacy = Agree(Legacy(hasAesInstructions), server);

            Assert.Equal(modern, legacy);
            Assert.Empty(legacy.LegacyAlgorithms);
        }

        static KexAgreement Agree(SshAlgorithms policy, KexLists server) =>
            KexNegotiation.Negotiate(KexLists.Offer(policy, [], KexLists.PlaceFor(policy, server)), server);
    }

    // Each kind by itself, against a server that is up to date in all the others.
    [Fact]
    public void A_refusal_says_whether_legacy_has_what_is_missing()
    {
        (SshAlgorithmKind Kind, KexLists Server, string? Missing)[] rows =
        [
            (
                SshAlgorithmKind.KeyExchange,
                CounterMode with
                {
                    KeyExchanges = ["diffie-hellman-group-exchange-sha256"],
                },
                "diffie-hellman-group-exchange-sha256"
            ),
            (SshAlgorithmKind.KeyExchange, CounterMode with { KeyExchanges = ["diffie-hellman-group1-sha1"] }, null),
            (SshAlgorithmKind.HostKey, CounterMode with { HostKeys = ["ssh-dss", "ssh-rsa"] }, "ssh-rsa"),
            (SshAlgorithmKind.HostKey, CounterMode with { HostKeys = ["ssh-dss"] }, null),
            (SshAlgorithmKind.HostKey, CounterMode with { HostKeys = ["ssh-rsa-cert-v01@openssh.com"] }, null),
            (SshAlgorithmKind.Cipher, CounterMode with { CiphersToServer = ["aes256-cbc", "3des-cbc"] }, null),
            (SshAlgorithmKind.Cipher, CounterMode with { CiphersToClient = ["arcfour"] }, null),
            (SshAlgorithmKind.Mac, CounterMode with { MacsToServer = ["hmac-sha2-512"] }, "hmac-sha2-512"),
            (
                SshAlgorithmKind.Mac,
                CounterMode with
                {
                    MacsToClient = ["hmac-sha1-etm@openssh.com"],
                },
                "hmac-sha1-etm@openssh.com"
            ),
            (SshAlgorithmKind.Mac, CounterMode with { MacsToClient = ["hmac-md5", "hmac-sha1-96"] }, null),
            (SshAlgorithmKind.Compression, CounterMode with { CompressionToServer = ["zlib"] }, null),
        ];
        KexLists modern = KexLists.Offer(SshAlgorithms.Modern, [], ChaChaPlace.AsListed);
        KexLists legacy = KexLists.Offer(SshAlgorithms.Legacy, [], ChaChaPlace.AsListed);

        foreach ((SshAlgorithmKind kind, KexLists server, string? missing) in rows)
        {
            SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(modern, server));
            Assert.Equal((kind, missing is not null), (refused.Kind, refused.LegacyWouldHelp));

            if (missing is not null)
            {
                Assert.Equal(missing, Assert.Single(KexNegotiation.Negotiate(legacy, server).LegacyAlgorithms));
                continue;
            }

            // Whoever had the profile already is not sent to it again.
            refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(legacy, server));
            Assert.Equal((kind, false), (refused.Kind, refused.LegacyWouldHelp));
        }
    }

    // They are what a person adds to an ssh_config, so nothing stands there that this side offers anyway.
    [Fact]
    public void A_refusal_that_legacy_mends_names_what_is_needed_and_nothing_else()
    {
        (KexLists Server, string Needed)[] rows =
        [
            (Dropbear2013, "diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1"),
            (CounterMode with { MacsToServer = ["hmac-sha2-512"] }, "hmac-sha2-512"),
            (CounterMode with { HostKeys = ["ssh-dss", "ssh-rsa"] }, "ssh-rsa"),
        ];
        KexLists offer = KexLists.Offer(SshAlgorithms.Modern, [], ChaChaPlace.AsListed);
        foreach ((KexLists server, string needed) in rows)
        {
            SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() =>
                KexNegotiation.Negotiate(offer, server, systemSigns: static () => true)
            );

            Assert.True(refused.LegacyWouldHelp);
            Assert.EndsWith(
                $". It needs what only SshAlgorithms.Legacy allows: {needed}.",
                refused.Message,
                StringComparison.Ordinal
            );
        }
    }

    // What an ssh_config has added already is not asked for again. The last row lacks nothing old, so the two lists have to do.
    [Fact]
    public void A_refusal_does_not_name_what_the_policy_has()
    {
        SshAlgorithms legacy = SshAlgorithms.Legacy;
        (SshAlgorithms Policy, SshAlgorithmKind Kind, string Ending)[] rows =
        [
            (
                legacy with
                {
                    HostKeys = SshAlgorithms.Modern.HostKeys,
                },
                SshAlgorithmKind.HostKey,
                ". It needs what only SshAlgorithms.Legacy allows: ssh-rsa."
            ),
            (
                legacy with
                {
                    Macs = SshAlgorithms.Modern.Macs,
                },
                SshAlgorithmKind.Mac,
                ". It needs what only SshAlgorithms.Legacy allows: hmac-sha1."
            ),
            (
                legacy with
                {
                    Ciphers = [SshCipherAlgorithm.Aes256Gcm],
                },
                SshAlgorithmKind.Cipher,
                "twofish256-cbc, twofish-cbc, twofish128-cbc."
            ),
        ];
        foreach ((SshAlgorithms policy, SshAlgorithmKind kind, string ending) in rows)
        {
            KexLists offer = KexLists.Offer(policy, [], ChaChaPlace.AsListed);

            SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() =>
                KexNegotiation.Negotiate(offer, Dropbear2013, systemSigns: static () => true)
            );

            Assert.Equal((kind, true), (refused.Kind, refused.LegacyWouldHelp));
            Assert.EndsWith(ending, refused.Message, StringComparison.Ordinal);
        }
    }

    // The application's own policy is what stands in the way, and the two lists show it.
    [Fact]
    public void Where_modern_would_do_a_refusal_adds_nothing()
    {
        KexLists server = CounterMode with { CiphersToServer = ["aes256-ctr"] };
        KexLists offer = KexLists.Offer(
            SshAlgorithms.Modern with
            {
                Ciphers = [SshCipherAlgorithm.Aes128Ctr],
            },
            [],
            ChaChaPlace.AsListed
        );

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(offer, server));

        Assert.False(refused.LegacyWouldHelp);
        Assert.Equal(
            "No cipher to the server could be agreed on. The client offers aes128-ctr; the server offers aes256-ctr.",
            refused.Message
        );
    }

    // RHEL 9 lets nobody check what such a host signs, so the profile would only fail later. The question costs a process a key of
    // its own, and is asked when nothing else says no.
    [Fact]
    public void A_system_without_SHA1_is_not_sent_to_legacy_for_a_host_that_has_nothing_else()
    {
        KexLists withSha2 = Dropbear2013 with { HostKeys = ["ssh-rsa", "rsa-sha2-256"] };
        KexLists chaining = Dropbear2013 with { CiphersToServer = ["aes256-cbc"] };
        (KexLists Server, bool WouldHelp, int Asked)[] rows =
        [
            (Dropbear2013, false, 1),
            (withSha2, true, 0),
            (Dropbear2013 with { HostKeys = ["ssh-rsa", "ssh-ed25519"] }, true, 0),
            (chaining, false, 0),
        ];
        KexLists offer = KexLists.Offer(SshAlgorithms.Modern, [], ChaChaPlace.AsListed);
        int asked = 0;
        foreach ((KexLists server, bool wouldHelp, int expected) in rows)
        {
            asked = 0;

            SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() =>
                KexNegotiation.Negotiate(offer, server, systemSigns: Refuse)
            );

            Assert.Equal((wouldHelp, expected), (refused.LegacyWouldHelp, asked));
            Assert.Equal(expected == 1, IsAboutTheSystem(refused));
            Assert.Equal(wouldHelp, KexNegotiation.NeedsLegacy(server, Refuse));
        }

        // The same for a key whose size alone is refused by then.
        asked = 0;
        SshAlgorithmException tooShort = KexNegotiation.RefuseKey(1024, 2048, offer, Dropbear2013, systemSigns: Refuse);
        Assert.Equal((false, 1), (tooShort.LegacyWouldHelp, asked));
        Assert.True(IsAboutTheSystem(tooShort));
        tooShort = KexNegotiation.RefuseKey(1024, 2048, offer, withSha2, systemSigns: Refuse);
        Assert.Equal((true, 1), (tooShort.LegacyWouldHelp, asked));

        asked = 0;
        Assert.False(KexNegotiation.NeedsLegacy(CounterMode, Refuse));
        Assert.Equal(0, asked);

        bool Refuse()
        {
            asked++;
            return false;
        }

        static bool IsAboutTheSystem(SshAlgorithmException refused) =>
            refused.Message.EndsWith(
                " The server can sign with ssh-rsa alone, and the cryptographic policy of this system allows no signature with"
                    + " SHA-1.",
                StringComparison.Ordinal
            );
    }

    // Each by itself. An application shows its mark by this one answer.
    [Fact]
    public void A_connection_uses_legacy_when_one_thing_in_use_is_there_by_it_alone()
    {
        SshTransportInfo today = SshTransportLogTests.TwoWays;
        KexAgreement agreement = today.Agreement;
        SshAlgorithms modern = SshAlgorithms.Modern;
        KexAgreement[] sound =
        [
            .. modern.KeyExchanges.Select(algorithm => agreement with { KeyExchange = algorithm }),
            .. modern.HostKeys.Select(algorithm => agreement with { HostKey = algorithm }),
            .. modern.Ciphers.Select(algorithm => agreement with { CipherToServer = algorithm, CipherToClient = algorithm }),
            .. modern.Macs.Select(algorithm => agreement with { MacToServer = algorithm, MacToClient = algorithm }),
            agreement with
            {
                MacToServer = null,
                MacToClient = null,
            },
        ];
        KexAgreement[] old =
        [
            .. OldKeyExchanges
                .Split(',')
                .Select(name =>
                    agreement with
                    {
                        KeyExchange = Enum.GetValues<SshKeyExchangeAlgorithm>().Single(it => SshAlgorithms.NameOf(it) == name),
                    }
                ),
            agreement with
            {
                HostKey = SshSignatureAlgorithm.RsaSha1,
            },
            .. OldMacs
                .Split(',')
                .Select(static name => Enum.GetValues<SshMacAlgorithm>().Single(it => SshAlgorithms.NameOf(it) == name))
                .SelectMany(mac => new[] { agreement with { MacToServer = mac }, agreement with { MacToClient = mac } }),
        ];

        Assert.All(sound, each => Assert.False(Uses(today with { Agreement = each }), each.ToString()));
        Assert.All(old, each => Assert.True(Uses(today with { Agreement = each }), each.ToString()));
        Assert.False(Uses(today with { HostKey = PeerKeys.RsaHost.PublicKey }));
        Assert.True(Uses(today with { HostKey = PeerKeys.Rsa1024Host.PublicKey }));

        static bool Uses(SshTransportInfo info) =>
            new SshConnectionInfo(info, new SshAuthenticationResult("password", [])).UsesLegacy;
    }

    [Fact]
    public void Legacy_agrees_with_a_server_that_has_one_usable_algorithm_of_every_kind()
    {
        KexLists chaChaAlone = Server("curve25519-sha256", "ssh-ed25519", "chacha20-poly1305@openssh.com", "hmac-sha2-256");
        string[] nothing = [];
        (string Name, KexLists Server, bool Agrees)[] rows =
        [
            ("dropbear 2022.83", Dropbear2022, true),
            ("dropbear 2013.60", Dropbear2013, true),
            (
                "gcm without a mac",
                CounterMode with
                {
                    CiphersToServer = ["aes128-gcm@openssh.com"],
                    MacsToServer = nothing,
                },
                true
            ),
            ("chacha20 alone, not strict", chaChaAlone, false),
            (
                "chacha20 alone, strict",
                chaChaAlone with
                {
                    KeyExchanges = ["curve25519-sha256", "kex-strict-s-v00@openssh.com"],
                },
                true
            ),
            (
                "chacha20 alone, strict under the name of a client",
                chaChaAlone with
                {
                    KeyExchanges = ["curve25519-sha256", "kex-strict-c-v00@openssh.com"],
                },
                false
            ),
            ("a marker sent back", CounterMode with { KeyExchanges = ["ext-info-c", "kex-strict-c"] }, false),
            ("no key exchange", CounterMode with { KeyExchanges = nothing }, false),
            ("no host key", CounterMode with { HostKeys = nothing }, false),
            ("no cipher to the client", CounterMode with { CiphersToClient = nothing }, false),
            ("no mac to the client", CounterMode with { MacsToClient = nothing }, false),
            ("no compression named", CounterMode with { CompressionToClient = nothing }, false),
        ];

        Assert.All(
            rows,
            row => Assert.Equal((row.Name, row.Agrees), (row.Name, KexNegotiation.Reaches(SshAlgorithms.Legacy, row.Server)))
        );
    }

    // What a policy of the application's own leaves out is no reason for the profile that is weaker than the default one.
    [Fact]
    public void A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy()
    {
        KexLists server = CounterMode with
        {
            KeyExchanges = ["curve25519-sha256", "kex-strict-s"],
            CiphersToServer = ["aes256-gcm@openssh.com"],
            CiphersToClient = ["aes256-gcm@openssh.com"],
        };
        SshAlgorithms policy = SshAlgorithms.Modern with { Ciphers = [SshCipherAlgorithm.Aes128Gcm] };
        KexLists offer = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, server));

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(offer, server));

        Assert.Equal((SshAlgorithmKind.Cipher, false), (refused.Kind, refused.LegacyWouldHelp));
        Assert.Equal("aes128-gcm@openssh.com", Join(refused.ClientAlgorithms));
        Assert.True(KexNegotiation.Reaches(SshAlgorithms.Modern, server));
        Assert.True(KexNegotiation.Reaches(SshAlgorithms.Legacy, server));

        // An old server needs Legacy, whatever the policy that did not reach it.
        refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(offer, Dropbear2013));
        Assert.True(refused.LegacyWouldHelp);
    }

    // The server has an old key exchange, so that Modern does not reach it, and strict key exchange, which it said too late: the
    // offer that went out had ChaCha20 behind counter mode, for which there is no MAC. With the server's offer in hand the same
    // profile connects.
    [Fact]
    public void Legacy_may_help_a_connection_that_had_it_when_the_server_was_slow()
    {
        KexLists server = Server(
            "diffie-hellman-group14-sha1,kex-strict-s-v00@openssh.com",
            "ssh-ed25519",
            "chacha20-poly1305@openssh.com,aes256-ctr",
            "hmac-md5"
        );
        SshAlgorithms policy = SshAlgorithms.Legacy;
        KexLists late = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, null));

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(late, server));

        Assert.Equal((SshAlgorithmKind.Mac, true), (refused.Kind, refused.LegacyWouldHelp));
        KexLists inTime = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, server));
        Assert.Equal(SshCipherAlgorithm.ChaCha20Poly1305, KexNegotiation.Negotiate(inTime, server).CipherToServer);
    }

    [Theory]
    [InlineData("hmac-sha1", "hmac-sha1", "hmac-sha1")]
    [InlineData("hmac-sha1", "hmac-sha2-256", "hmac-sha1,hmac-sha2-256")]
    [InlineData("hmac-sha2-512-etm@openssh.com", "hmac-sha1", "hmac-sha1")]
    [InlineData("hmac-sha1", "hmac-sha2-512-etm@openssh.com", "hmac-sha1")]
    [InlineData("hmac-sha2-512-etm@openssh.com", "hmac-sha2-256-etm@openssh.com", "")]
    public void An_old_mac_of_either_direction_is_named_once(string toServer, string toClient, string expected)
    {
        KexLists offer = KexLists.Offer(SshAlgorithms.Legacy, [], ChaChaPlace.Absent);
        KexLists server = CounterMode with { MacsToServer = [toServer], MacsToClient = [toClient] };

        Assert.Equal(expected, Join(KexNegotiation.Negotiate(offer, server).LegacyAlgorithms));

        // The other direction has a cipher that takes no MAC.
        KexAgreement mixed = KexNegotiation.Negotiate(offer, server with { CiphersToServer = ["aes256-gcm@openssh.com"] });
        Assert.Null(mixed.MacToServer);
        Assert.Equal(
            toClient.EndsWith("-etm@openssh.com", StringComparison.Ordinal) ? "" : toClient,
            Join(mixed.LegacyAlgorithms)
        );
    }

    private static SshAlgorithms Modern(bool hasAesInstructions) =>
        SshAlgorithms.Modern with
        {
            Ciphers = SshAlgorithms.CiphersFor(hasAesInstructions),
        };

    private static SshAlgorithms Legacy(bool hasAesInstructions) =>
        SshAlgorithms.Legacy with
        {
            Ciphers = SshAlgorithms.CiphersFor(hasAesInstructions),
        };

    private static void AssertCertificates(SshAlgorithms policy, string hosts, string authorities, string users)
    {
        Assert.Equal(hosts, Names(policy.HostCertificatesInEffect));
        Assert.Equal(authorities, Names(policy.AuthoritySignaturesInEffect));
        Assert.Equal(users, Names(policy.UserCertificatesInEffect));
    }

    private static KexLists Server(string keyExchanges, string hostKeys, string ciphers, string macs) =>
        new()
        {
            KeyExchanges = keyExchanges.Split(','),
            HostKeys = hostKeys.Split(','),
            CiphersToServer = ciphers.Split(','),
            CiphersToClient = ciphers.Split(','),
            MacsToServer = macs.Split(','),
            MacsToClient = macs.Split(','),
        };

    private static KexLists Recorded(string id)
    {
        using JsonDocument offers = JsonDocument.Parse(File.ReadAllBytes(RepositoryFiles.Path("tools/remote/offers.json")));
        JsonElement server = offers.RootElement.GetProperty(id);
        return Server(NamesOf(server, "kex"), NamesOf(server, "hostKeys"), NamesOf(server, "ciphers"), NamesOf(server, "macs"));
    }

    private static string NamesOf(JsonElement server, string property) =>
        Join(server.GetProperty(property).EnumerateArray().Select(static name => name.GetString()!));

    private static string Names(IReadOnlyList<SshSignatureAlgorithm> algorithms) => Join(algorithms.Select(SshAlgorithms.NameOf));

    private static string Join(IEnumerable<string> names) => string.Join(',', names);
}
