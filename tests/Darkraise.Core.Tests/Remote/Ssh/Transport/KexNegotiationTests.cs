using System.Text.Json;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class KexNegotiationTests
{
    private const string Etm512 = "hmac-sha2-512-etm@openssh.com";
    private const string Etm256 = "hmac-sha2-256-etm@openssh.com";

    // RFC 4253 section 7.1: the first name of the client's list that the server's has too, whatever the server prefers.
    [Fact]
    public void Of_each_kind_the_clients_order_decides()
    {
        KexLists client = Lists("ecdh-sha2-nistp521,curve25519-sha256,mlkem768x25519-sha256", "rsa-sha2-512,ssh-ed25519") with
        {
            CiphersToServer = ["aes256-gcm@openssh.com", "aes128-ctr", "aes256-ctr"],
            CiphersToClient = ["aes256-ctr", "aes128-ctr"],
            MacsToServer = [Etm256, Etm512],
            MacsToClient = [Etm512, Etm256],
        };
        KexLists server = Lists("mlkem768x25519-sha256,curve25519-sha256", "ssh-ed25519,rsa-sha2-512") with
        {
            CiphersToServer = ["aes256-ctr", "aes128-ctr"],
            CiphersToClient = ["aes128-ctr", "aes256-ctr"],
            MacsToServer = [Etm512, Etm256],
            MacsToClient = [Etm256],
        };

        KexAgreement agreement = KexNegotiation.Negotiate(client, server);

        Assert.Equal(
            new KexAgreement
            {
                KeyExchange = SshKeyExchangeAlgorithm.Curve25519Sha256,
                HostKey = SshSignatureAlgorithm.RsaSha512,
                CipherToServer = SshCipherAlgorithm.Aes128Ctr,
                CipherToClient = SshCipherAlgorithm.Aes256Ctr,
                MacToServer = SshMacAlgorithm.HmacSha256Etm,
                MacToClient = SshMacAlgorithm.HmacSha256Etm,
                GuessIsWrong = true,
            },
            agreement
        );
    }

    // PROTOCOL.certkeys of OpenSSH: the name says that the host shows a certificate, and the signature has the plain one.
    [Theory]
    [InlineData("ssh-ed25519", "ssh-ed25519-cert-v01@openssh.com", SshSignatureAlgorithm.Ed25519)]
    [InlineData("ecdsa-sha2-nistp256", "ecdsa-sha2-nistp256-cert-v01@openssh.com", SshSignatureAlgorithm.EcdsaNistP256)]
    [InlineData("ecdsa-sha2-nistp384", "ecdsa-sha2-nistp384-cert-v01@openssh.com", SshSignatureAlgorithm.EcdsaNistP384)]
    [InlineData("ecdsa-sha2-nistp521", "ecdsa-sha2-nistp521-cert-v01@openssh.com", SshSignatureAlgorithm.EcdsaNistP521)]
    [InlineData("rsa-sha2-512", "rsa-sha2-512-cert-v01@openssh.com", SshSignatureAlgorithm.RsaSha512)]
    [InlineData("rsa-sha2-256", "rsa-sha2-256-cert-v01@openssh.com", SshSignatureAlgorithm.RsaSha256)]
    [InlineData("sk-ssh-ed25519@openssh.com", "sk-ssh-ed25519-cert-v01@openssh.com", SshSignatureAlgorithm.SecurityKeyEd25519)]
    [InlineData(
        "sk-ecdsa-sha2-nistp256@openssh.com",
        "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
        SshSignatureAlgorithm.SecurityKeyEcdsaNistP256
    )]
    public void A_host_key_and_its_certificate_have_one_algorithm_and_two_names(
        string plain,
        string certificate,
        SshSignatureAlgorithm algorithm
    )
    {
        KexLists server = Lists(hostKeys: $"{certificate},{plain}");

        KexAgreement key = KexNegotiation.Negotiate(Lists(hostKeys: $"{plain},{certificate}"), server);
        KexAgreement certified = KexNegotiation.Negotiate(server, Lists(hostKeys: $"{plain},{certificate}"));
        KexAgreement alone = KexNegotiation.Negotiate(Lists(hostKeys: $"{plain},{certificate}"), Lists(hostKeys: certificate));

        Assert.Equal(algorithm, key.HostKey);
        Assert.False(key.IsHostCertificate);
        foreach (KexAgreement agreement in new[] { certified, alone })
        {
            Assert.Equal(algorithm, agreement.HostKey);
            Assert.True(agreement.IsHostCertificate);
        }
    }

    // The first was the algorithm of an RSA certificate that signs with SHA-1, and is still the type of every RSA certificate.
    // The third is a name that a draft proposes and no server takes.
    [Theory]
    [InlineData("ssh-rsa-cert-v01@openssh.com")]
    [InlineData("ssh-dss-cert-v01@openssh.com")]
    [InlineData("ssh-ed25519-cert")]
    [InlineData("ssh-ed25519-cert-v00@openssh.com")]
    [InlineData("SSH-ED25519-CERT-V01@OPENSSH.COM")]
    public void A_name_that_is_no_certificate_of_the_module_is_not_agreed_on(string name)
    {
        KexLists both = Lists(hostKeys: $"{name},ssh-ed25519");

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(both, both));

        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
        Assert.Contains("host key algorithm", refused.Message, StringComparison.Ordinal);
    }

    // draft-miller-sshm-aes-gcm section 2: under a cipher with a tag of its own the MAC lists are not looked at. They need not
    // agree then, and what they agree on by chance is not used. Each direction stands by itself.
    [Theory]
    [InlineData("aes256-gcm@openssh.com")]
    [InlineData("aes128-gcm@openssh.com")]
    [InlineData("chacha20-poly1305@openssh.com")]
    public void A_cipher_with_a_tag_of_its_own_takes_no_mac(string cipher)
    {
        KexLists client = Lists() with
        {
            CiphersToServer = [cipher],
            CiphersToClient = [cipher],
            MacsToServer = [Etm512],
            MacsToClient = [Etm512],
        };
        KexLists withoutMacs = client with { MacsToServer = ["hmac-md5"], MacsToClient = [] };
        foreach (KexLists server in new[] { client, withoutMacs })
        {
            KexAgreement agreement = KexNegotiation.Negotiate(client, server);
            Assert.Null(agreement.MacToServer);
            Assert.Null(agreement.MacToClient);
        }

        string[] counterMode = ["aes256-ctr"];
        KexAgreement mixed = KexNegotiation.Negotiate(
            client with
            {
                CiphersToClient = counterMode,
            },
            withoutMacs with
            {
                CiphersToClient = counterMode,
                MacsToClient = [Etm512],
            }
        );
        Assert.Null(mixed.MacToServer);
        Assert.Equal(SshMacAlgorithm.HmacSha512Etm, mixed.MacToClient);
    }

    // The lists tools/remote/offers.json records of the three test servers.
    [Theory]
    [InlineData("openssh-10.6", SshKeyExchangeAlgorithm.MLKem768X25519Sha256, SshCipherAlgorithm.Aes256Gcm, true)]
    [InlineData("openssh-8.9", SshKeyExchangeAlgorithm.Curve25519Sha256, SshCipherAlgorithm.Aes256Gcm, false)]
    [InlineData("dropbear-2026.94", SshKeyExchangeAlgorithm.MLKem768X25519Sha256, SshCipherAlgorithm.ChaCha20Poly1305, true)]
    public void Modern_agrees_with_each_recorded_server(
        string id,
        SshKeyExchangeAlgorithm keyExchange,
        SshCipherAlgorithm cipher,
        bool isStrict
    )
    {
        var policy = new SshAlgorithms { Ciphers = SshAlgorithms.CiphersFor(true) };
        KexLists client = KexLists.Offer(policy, [], ChaChaPlace.AsListed);
        KexLists server = Recorded(id);

        KexAgreement agreement = KexNegotiation.Negotiate(client, server);

        Assert.Equal(keyExchange, agreement.KeyExchange);
        Assert.Equal(SshSignatureAlgorithm.Ed25519, agreement.HostKey);
        Assert.Equal(cipher, agreement.CipherToServer);
        Assert.Equal(cipher, agreement.CipherToClient);
        Assert.Null(agreement.MacToServer);
        Assert.Null(agreement.MacToClient);
        Assert.Equal(isStrict, KexNegotiation.IsStrict(client, server));
    }

    // Dropbear has no MAC of the policy, which matters only once counter mode is all that is left.
    [Fact]
    public void A_server_without_a_common_mac_is_refused_under_counter_mode_alone()
    {
        KexLists server = Recorded("dropbear-2026.94");
        KexLists modern = KexLists.Offer(SshAlgorithms.Modern, [], ChaChaPlace.AsListed);
        Assert.Empty(modern.MacsToServer.Intersect(server.MacsToServer));
        KexLists client = modern with { CiphersToServer = ["aes256-ctr"], CiphersToClient = ["aes256-ctr"] };

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(client, server));

        Assert.Equal(SshAlgorithmKind.Mac, refused.Kind);
        Assert.Contains("MAC to the server", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"{Etm512}, {Etm256}", refused.Message, StringComparison.Ordinal);
        Assert.Contains("hmac-sha2-256.", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_in_common_is_refused_with_the_kind_the_direction_and_both_lists()
    {
        KexLists good = Lists(ciphers: "aes256-ctr");
        string[] others = ["other-a", "other-b"];
        (SshAlgorithmKind Kind, string What, IReadOnlyList<string> Offered, KexLists Server)[] cases =
        [
            (SshAlgorithmKind.KeyExchange, "key exchange method", good.KeyExchanges, good with { KeyExchanges = others }),
            (SshAlgorithmKind.HostKey, "host key algorithm", good.HostKeys, good with { HostKeys = others }),
            (SshAlgorithmKind.Cipher, "cipher to the server", good.CiphersToServer, good with { CiphersToServer = others }),
            (SshAlgorithmKind.Cipher, "cipher to the client", good.CiphersToClient, good with { CiphersToClient = others }),
            (SshAlgorithmKind.Mac, "MAC to the server", good.MacsToServer, good with { MacsToServer = others }),
            (SshAlgorithmKind.Mac, "MAC to the client", good.MacsToClient, good with { MacsToClient = others }),
            (
                SshAlgorithmKind.Compression,
                "compression to the server",
                good.CompressionToServer,
                good with
                {
                    CompressionToServer = others,
                }
            ),
            (
                SshAlgorithmKind.Compression,
                "compression to the client",
                good.CompressionToClient,
                good with
                {
                    CompressionToClient = others,
                }
            ),
        ];
        var endpoint = new RemoteEndpoint("host.test", 22);
        Assert.NotNull(KexNegotiation.Negotiate(good, good));
        foreach ((SshAlgorithmKind kind, string what, IReadOnlyList<string> offered, KexLists server) in cases)
        {
            SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() =>
                KexNegotiation.Negotiate(good, server, endpoint)
            );

            Assert.Equal(
                $"No {what} could be agreed on. The client offers {string.Join(", ", offered)};"
                    + " the server offers other-a, other-b. No profile of this module reaches it:"
                    + $" it has no {what} in common with SshAlgorithms.Legacy.",
                refused.Message
            );
            Assert.Equal((what, kind), (what, refused.Kind));
            Assert.Equal(offered, refused.ClientAlgorithms);
            Assert.Equal(others, refused.ServerAlgorithms);
            Assert.Equal(endpoint, refused.Endpoint);
            Assert.False(refused.IsTransient);
            Assert.False(refused.LegacyWouldHelp);

            // SSH_DISCONNECT_KEY_EXCHANGE_FAILED, RFC 4253 section 11.1.
            Assert.Equal(3, refused.CodeToSend);
            Assert.Null(refused.Limit);
        }
    }

    // The kinds are compared in the order of the enum, and of the two directions the one to the server comes first.
    [Fact]
    public void Of_several_kinds_that_fail_the_first_is_named()
    {
        KexLists good = Lists(ciphers: "aes256-ctr");
        string[] up = ["other-up"];
        string[] down = ["other-down"];
        KexLists server = new()
        {
            KeyExchanges = up,
            HostKeys = up,
            CiphersToServer = up,
            CiphersToClient = down,
            MacsToServer = up,
            MacsToClient = down,
            CompressionToServer = up,
            CompressionToClient = down,
        };

        Assert.Equal((SshAlgorithmKind.KeyExchange, "other-up"), Refusal(server));
        server = server with { KeyExchanges = good.KeyExchanges };
        Assert.Equal((SshAlgorithmKind.HostKey, "other-up"), Refusal(server));
        server = server with { HostKeys = good.HostKeys };
        Assert.Equal((SshAlgorithmKind.Cipher, "other-up"), Refusal(server));
        server = server with { CiphersToServer = good.CiphersToServer };
        Assert.Equal((SshAlgorithmKind.Cipher, "other-down"), Refusal(server));
        server = server with { CiphersToClient = good.CiphersToClient };
        Assert.Equal((SshAlgorithmKind.Mac, "other-up"), Refusal(server));
        server = server with { MacsToServer = good.MacsToServer };
        Assert.Equal((SshAlgorithmKind.Mac, "other-down"), Refusal(server));
        server = server with { MacsToClient = good.MacsToClient };
        Assert.Equal((SshAlgorithmKind.Compression, "other-up"), Refusal(server));
        server = server with { CompressionToServer = good.CompressionToServer };
        Assert.Equal((SshAlgorithmKind.Compression, "other-down"), Refusal(server));
        server = server with { CompressionToClient = good.CompressionToClient };
        Assert.NotNull(KexNegotiation.Negotiate(good, server));

        (SshAlgorithmKind Kind, string Server) Refusal(KexLists lists)
        {
            SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(good, lists));
            return (refused.Kind, string.Join(',', refused.ServerAlgorithms));
        }
    }

    // The lists are for a program that shows them, which has no use for the markers. The message quotes what went over the wire.
    [Fact]
    public void The_lists_of_a_refusal_are_copies_without_the_markers()
    {
        List<string> offered = ["ecdh-sha2-nistp256", "ext-info-c", "kex-strict-c", "kex-strict-c-v00@openssh.com"];
        List<string> sent = ["ext-info-s", "other-a", "kex-strict-s", "other-b", "kex-strict-s-v00@openssh.com"];

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() =>
            KexNegotiation.Negotiate(Lists() with { KeyExchanges = offered }, Lists() with { KeyExchanges = sent })
        );
        offered.Clear();
        sent.Clear();

        Assert.Equal("ecdh-sha2-nistp256", string.Join(',', refused.ClientAlgorithms));
        Assert.Equal("other-a,other-b", string.Join(',', refused.ServerAlgorithms));
        Assert.Contains("ext-info-s, other-a, kex-strict-s, other-b", refused.Message, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)refused.ClientAlgorithms).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<string>)refused.ServerAlgorithms).Clear());
    }

    // A peer goes by the first name in common, so one that this module cannot use must end the exchange, although a later one
    // would do. RFC 8308 section 2.2 asks it for the markers.
    [Fact]
    public void A_name_in_common_that_is_no_algorithm_here_is_not_passed_over()
    {
        KexLists good = Lists();
        (SshAlgorithmKind Kind, KexLists Both)[] rows =
        [
            (SshAlgorithmKind.KeyExchange, good with { KeyExchanges = ["ext-info-c", "curve25519-sha256"] }),
            (SshAlgorithmKind.HostKey, good with { HostKeys = ["ssh-dss", "ssh-ed25519"] }),
            (SshAlgorithmKind.Cipher, good with { CiphersToServer = ["aes256-cbc", "aes256-gcm@openssh.com"] }),
            (SshAlgorithmKind.Compression, good with { CompressionToServer = ["zlib", "none"] }),
            (SshAlgorithmKind.Compression, good with { CompressionToClient = ["zlib@openssh.com", "none"] }),
        ];
        foreach ((SshAlgorithmKind kind, KexLists both) in rows)
        {
            Assert.Equal(kind, Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(both, both)).Kind);
        }
    }

    [Fact]
    public void A_message_quotes_the_start_of_an_endless_list()
    {
        KexLists good = Lists();
        KexLists server = good with { HostKeys = [.. Enumerable.Range(1000, 5000).Select(i => $"other-{i}")] };

        SshAlgorithmException refused = Assert.Throws<SshAlgorithmException>(() => KexNegotiation.Negotiate(good, server));

        Assert.Contains("other-1000, other-1001", refused.Message, StringComparison.Ordinal);
        Assert.InRange(refused.Message.Length, 1000, 1500);
        Assert.Equal(server.HostKeys, refused.ServerAlgorithms);
        SshAlgorithmException empty = Assert.Throws<SshAlgorithmException>(() =>
            KexNegotiation.Negotiate(good, good with { HostKeys = [] })
        );
        Assert.Contains("the server offers nothing", empty.Message, StringComparison.Ordinal);
        Assert.Empty(empty.ServerAlgorithms);
    }

    // RFC 4253 section 7: a guess is wrong when the favourites differ, even if the guessed method is the one agreed on. The
    // other lists have no part in it.
    [Theory]
    [InlineData("curve25519-sha256,ecdh-sha2-nistp256", "ssh-ed25519,rsa-sha2-256", false)]
    [InlineData("curve25519-sha256", "ssh-ed25519", false)]
    [InlineData("ecdh-sha2-nistp256,curve25519-sha256", "ssh-ed25519,rsa-sha2-256", true)]
    [InlineData("curve25519-sha256,ecdh-sha2-nistp256", "rsa-sha2-256,ssh-ed25519", true)]
    [InlineData("kexguess2@matt.ucc.asn.au,curve25519-sha256", "ssh-ed25519", true)]
    public void A_guess_is_right_when_both_favourites_are_the_same(string keyExchanges, string hostKeys, bool isWrong)
    {
        KexLists client = Lists("curve25519-sha256,ecdh-sha2-nistp256", "ssh-ed25519,rsa-sha2-256");
        KexLists server = Lists(keyExchanges, hostKeys) with { CiphersToServer = ["aes128-ctr", "aes256-gcm@openssh.com"] };

        KexAgreement agreement = KexNegotiation.Negotiate(client, server);

        Assert.Equal(SshKeyExchangeAlgorithm.Curve25519Sha256, agreement.KeyExchange);
        Assert.Equal(isWrong, agreement.GuessIsWrong);
    }

    // draft-ietf-sshm-strict-kex section 3.1: both sides under the standard name, or both under OpenSSH's, and never one of
    // each.
    [Theory]
    [InlineData("kex-strict-c", "kex-strict-s", true)]
    [InlineData("kex-strict-c-v00@openssh.com", "kex-strict-s-v00@openssh.com", true)]
    [InlineData("kex-strict-c,kex-strict-c-v00@openssh.com", "kex-strict-s", true)]
    [InlineData("kex-strict-c,kex-strict-c-v00@openssh.com", "kex-strict-s-v00@openssh.com", true)]
    [InlineData("kex-strict-c", "kex-strict-s-v00@openssh.com", false)]
    [InlineData("kex-strict-c-v00@openssh.com", "kex-strict-s", false)]
    [InlineData("kex-strict-c,kex-strict-c-v00@openssh.com", "", false)]
    [InlineData("", "kex-strict-s,kex-strict-s-v00@openssh.com", false)]
    [InlineData("kex-strict-c,kex-strict-c-v00@openssh.com", "kex-strict-c,kex-strict-c-v00@openssh.com", false)]
    [InlineData("ext-info-c", "ext-info-s", false)]
    public void Strict_key_exchange_takes_the_same_marker_on_both_sides(string client, string server, bool isStrict)
    {
        Assert.Equal(
            isStrict,
            KexNegotiation.IsStrict(Lists("curve25519-sha256," + client), Lists("curve25519-sha256," + server))
        );
    }

    private static KexLists Lists(
        string keyExchanges = "curve25519-sha256",
        string hostKeys = "ssh-ed25519",
        string ciphers = "aes256-gcm@openssh.com",
        string macs = Etm512
    ) =>
        new()
        {
            KeyExchanges = keyExchanges.Split(',', StringSplitOptions.RemoveEmptyEntries),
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
        string[] ciphers = Names(server, "ciphers");
        string[] macs = Names(server, "macs");
        return new KexLists
        {
            KeyExchanges = Names(server, "kex"),
            HostKeys = Names(server, "hostKeys"),
            CiphersToServer = ciphers,
            CiphersToClient = ciphers,
            MacsToServer = macs,
            MacsToClient = macs,
        };
    }

    private static string[] Names(JsonElement server, string property) =>
        [.. server.GetProperty(property).EnumerateArray().Select(name => name.GetString()!)];
}
