using System.Collections.Concurrent;
using System.Numerics;
using System.Security.Cryptography;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh;

// Connections to servers that are as old as a test wants them, with SshAlgorithms.Legacy, and what the default policy makes of
// the same servers.
public sealed class LegacyConnectionTests
{
    private const int Limit = 60_000;

    private const string ChaCha = "chacha20-poly1305@openssh.com";
    private const string Curve = "curve25519-sha256";
    private const string OldestExchange = "diffie-hellman-group1-sha1";
    private const string Rsa = "ssh-rsa";
    private const string GroupExchangeName = "diffie-hellman-group-exchange-sha256";

    private const string ModernKeyExchanges =
        "mlkem768x25519-sha256,curve25519-sha256,curve25519-sha256@libssh.org,"
        + "ecdh-sha2-nistp256,ecdh-sha2-nistp384,ecdh-sha2-nistp521";

    private static readonly RemoteEndpoint Peer = new(SshFace.Host, 22);

    // Whatever the length of a packet is, it comes out of a block that was decrypted before the MAC could be checked.
    private static readonly SshAlgorithms EncryptAndMac = TransportRun.Policy with
    {
        Ciphers = [SshCipherAlgorithm.Aes256Ctr],
        Macs = [SshMacAlgorithm.HmacSha1],
    };

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Everything but the one algorithm is up to date. The keys are replaced once, which uses each of them again, and says nothing
    // of it again.
    [Theory(Timeout = Limit)]
    [InlineData("diffie-hellman-group16-sha512")]
    [InlineData("diffie-hellman-group18-sha512")]
    [InlineData("diffie-hellman-group14-sha256")]
    [InlineData("diffie-hellman-group-exchange-sha256")]
    [InlineData("diffie-hellman-group14-sha1")]
    [InlineData("hmac-sha1-etm@openssh.com")]
    [InlineData("hmac-sha2-512")]
    [InlineData("hmac-sha2-256")]
    [InlineData("hmac-sha1")]
    [InlineData("ssh-rsa")]
    public async Task Each_old_algorithm_carries_a_connection_that_names_it(string name)
    {
        bool isExchange = name.StartsWith("diffie-hellman-", StringComparison.Ordinal);
        bool isMac = name.StartsWith("hmac-", StringComparison.Ordinal);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Time = _clock,
                KeyExchanges = [isExchange ? name : Curve],
                HostKeys = [name == Rsa ? PeerKeys.RsaHost : PeerKeys.Ed25519Host],
                HostKeyAlgorithms = [name == Rsa ? name : "ssh-ed25519"],
                Ciphers = ["aes128-ctr"],
                Macs = [isMac ? name : "hmac-sha2-256-etm@openssh.com"],
            }
        );
        var logger = new TransportLogger(LogLevel.Warning);

        await using SshConnection connection = await SshConnection.ConnectAsync(OptionsFor(peer, logger), Token);
        await peer.RekeyAsync().WaitAsync(Token);
        SshCommandResult result = await connection.RunCommandAsync("true", cancellationToken: Token);

        Assert.Equal(0, result.Exit.ExitCode);
        Assert.Equal(name, Join(connection.Info.LegacyAlgorithms));
        Assert.True(connection.Info.UsesLegacy);
        (uint Least, uint Wanted, uint Most)? group = name.Contains("-exchange-", StringComparison.Ordinal)
            ? (2048, 3072, 8192)
            : null;
        Assert.Equal(group, peer.GroupRequest);
        Assert.Equal($"{Peer}: in use for an old server: {name}", Assert.Single(logger.LinesAt(LogLevel.Warning)));
    }

    // The lists of Dropbear 2013.60, whose keys often have 1,024 bits. It has no strict key exchange, so the sequence numbers go
    // on when the keys are replaced, and the MACs would show it if they did not. The warning stands right behind the line that
    // says what was agreed on.
    [Fact(Timeout = Limit)]
    public async Task A_server_of_2013_is_reached_and_everything_that_is_old_about_it_is_said()
    {
        await using var peer = new SshServerPeer(ServerOf2013());
        var logger = new RecordingLogger();

        await using SshConnection connection = await SshConnection.ConnectAsync(OptionsFor(peer, logger), Token);
        await peer.RekeyAsync().WaitAsync(Token);
        SshCommandResult result = await connection.RunCommandAsync("true", cancellationToken: Token);

        Assert.Equal(0, result.Exit.ExitCode);
        SshConnectionInfo info = connection.Info;
        Assert.Equal(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, info.KeyExchange);
        Assert.Equal(SshSignatureAlgorithm.RsaSha1, info.HostKeyAlgorithm);
        Assert.Equal(PeerKeys.Rsa1024Host.PublicKey, info.HostKey);
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, info.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, info.CipherToClient);
        Assert.Equal(SshMacAlgorithm.HmacSha1, info.MacToServer);
        Assert.Equal(SshMacAlgorithm.HmacSha1, info.MacToClient);
        Assert.False(info.UsesStrictKeyExchange);
        Assert.Equal("diffie-hellman-group14-sha1,ssh-rsa,hmac-sha1", Join(info.LegacyAlgorithms));

        // Those of the two higher levels, in the order in which they were written.
        string[] lines =
        [
            .. logger.Lines.Where(static line =>
                line.StartsWith("Information: ", StringComparison.Ordinal)
                || line.StartsWith("Warning: ", StringComparison.Ordinal)
            ),
        ];
        Assert.StartsWith($"Information: Connected to {Peer}, ", lines[0], StringComparison.Ordinal);
        Assert.Equal(
            $"Warning: {Peer}: in use for an old server:"
                + " diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1, an RSA host key of 1024 bits",
            lines[1]
        );
        Assert.Single(lines, static line => line.StartsWith("Warning: ", StringComparison.Ordinal));
    }

    // 31 answers one method and names the group of another. Here a server has guessed the first, so its 31 is dropped, and the
    // next one is the group. What means nothing may stand between the messages of an exchange without strict key exchange, and
    // counts all the same, which the MACs would show (RFC 4253 sections 6.4, 7.1 and 11). Then both sides ask for new keys.
    [Fact(Timeout = Limit)]
    public async Task A_group_exchange_drops_a_wrong_guess_and_passes_over_what_means_nothing()
    {
        // SSH_MSG_KEX_DH_GEX_REPLY (RFC 4419 section 5).
        const byte GroupReply = 33;
        ReadOnlyMemory<byte> nothing = TransportMessage.Data(SshMessage.Ignore, 4);
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = [],
            KeyExchanges = [OldestExchange, "diffie-hellman-group-exchange-sha256"],
            Ciphers = ["aes128-ctr"],
            Macs = ["hmac-sha1"],
            Guesses = true,
            Outgoing = payload => (payload.Span[0] is GroupReply or SshMessage.NewKeys) ? [nothing, payload] : [payload],
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = SshAlgorithms.Legacy };

        await run.LogInAsync();
        await run.RoundTripAsync();
        Task theirs = run.Peer.RekeyAsync();
        run.Transport.RequestRekey();
        await theirs.WaitAsync(Token);
        await run.RoundTripAsync();

        Assert.Equal(SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256, run.Transport.Info.Agreement.KeyExchange);
        Assert.False(run.Transport.Info.StrictKeyExchange);
        await run.EndAsync();
    }

    // At that moment nobody has vouched for the server, so nothing is tried with it by itself. What the application does then is
    // a connect of its own with other options.
    [Fact(Timeout = Limit)]
    public async Task An_old_server_is_refused_until_the_application_asks_for_the_old_algorithms()
    {
        await using var peer = new SshServerPeer(ServerOf2013());
        int opened = 0;
        var verifier = new StubVerifier();
        SshConnectionOptions options = SshFace.OptionsFor(
            new RecordingRoute(
                (request, token) =>
                {
                    opened++;
                    return peer.Route.OpenAsync(request, token);
                }
            )
        );
        options.HostKeyVerifier = verifier;
        options.Time = _clock;

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        Assert.Equal(1, opened);
        Assert.Empty(verifier.Asked);
        Assert.Same(SshAlgorithms.Modern, options.Algorithms);
        Assert.Equal(SshAlgorithmKind.KeyExchange, refused.Kind);
        Assert.Equal(ModernKeyExchanges, Join(refused.ClientAlgorithms));
        Assert.Equal(
            "diffie-hellman-group1-sha1,diffie-hellman-group14-sha1,kexguess2@matt.ucc.asn.au",
            Join(refused.ServerAlgorithms)
        );
        Assert.True(refused.LegacyWouldHelp);
        Assert.False(refused.IsTransient);
        Assert.Equal(Peer, refused.Endpoint);

        await using var again = new SshServerPeer(ServerOf2013());
        options.Route = again.Route;
        options.Algorithms = SshAlgorithms.Legacy;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal(PeerKeys.Rsa1024Host.PublicKey, Assert.Single(verifier.Asked).Key);
    }

    // The names are text here, so that an algorithm for old servers shows if it gets into this policy too.
    [Fact(Timeout = Limit)]
    public async Task What_the_default_policy_offers_is_what_it_was()
    {
        const string Signatures =
            "ssh-ed25519,ecdsa-sha2-nistp256,ecdsa-sha2-nistp384,ecdsa-sha2-nistp521,rsa-sha2-512,rsa-sha2-256,"
            + "sk-ssh-ed25519@openssh.com,sk-ecdsa-sha2-nistp256@openssh.com";
        const string Certificates =
            "ssh-ed25519-cert-v01@openssh.com,ecdsa-sha2-nistp256-cert-v01@openssh.com,"
            + "ecdsa-sha2-nistp384-cert-v01@openssh.com,ecdsa-sha2-nistp521-cert-v01@openssh.com,"
            + "rsa-sha2-512-cert-v01@openssh.com,rsa-sha2-256-cert-v01@openssh.com,"
            + "sk-ssh-ed25519-cert-v01@openssh.com,sk-ecdsa-sha2-nistp256-cert-v01@openssh.com";
        const string Macs = "hmac-sha2-512-etm@openssh.com,hmac-sha2-256-etm@openssh.com";
        await using var peer = new SshServerPeer();

        await using SshConnection connection = await SshFace.ConnectAsync(peer);

        KexLists offer = KexInit.Read(await peer.ReceivedAsync(SshMessage.KexInit, Token), RemoteLimits.Default).Lists;
        Assert.Equal(ModernKeyExchanges + ",ext-info-c,kex-strict-c,kex-strict-c-v00@openssh.com", Join(offer.KeyExchanges));
        Assert.Equal(Signatures + "," + Certificates, Join(offer.HostKeys));
        Assert.Equal(Macs, Join(offer.MacsToServer));
        Assert.Equal(Macs, Join(offer.MacsToClient));

        // Their order depends on the processor.
        Assert.Equal(
            "aes128-ctr,aes128-gcm@openssh.com,aes256-ctr,aes256-gcm@openssh.com,chacha20-poly1305@openssh.com",
            Join(offer.CiphersToServer.Order(StringComparer.Ordinal))
        );
        Assert.Equal(offer.CiphersToServer.AsEnumerable(), offer.CiphersToClient.AsEnumerable());
    }

    // The server names what is old first, and the client's order decides.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_has_both_gets_the_same_connection_with_either_policy()
    {
        foreach (SshAlgorithms policy in new[] { SshAlgorithms.Modern, SshAlgorithms.Legacy })
        {
            await using var peer = new SshServerPeer(
                new SshServerPeerOptions
                {
                    Time = _clock,
                    KeyExchanges = ["diffie-hellman-group14-sha1", "diffie-hellman-group-exchange-sha256", Curve],
                    HostKeys = [PeerKeys.RsaHost, PeerKeys.Ed25519Host],
                    HostKeyAlgorithms = [Rsa, "rsa-sha2-256", "ssh-ed25519"],
                    Ciphers = ["aes128-ctr"],
                    Macs = ["hmac-sha1", "hmac-sha2-256", "hmac-sha2-256-etm@openssh.com"],
                }
            );
            var logger = new TransportLogger(LogLevel.Warning);

            await using SshConnection connection = await SshConnection.ConnectAsync(OptionsFor(peer, logger, policy), Token);

            SshConnectionInfo info = connection.Info;
            Assert.Equal(SshKeyExchangeAlgorithm.Curve25519Sha256, info.KeyExchange);
            Assert.Equal(PeerKeys.Ed25519Host.PublicKey, info.HostKey);
            Assert.Equal(SshMacAlgorithm.HmacSha256Etm, info.MacToServer);
            Assert.Equal(SshMacAlgorithm.HmacSha256Etm, info.MacToClient);
            Assert.Empty(info.LegacyAlgorithms);
            Assert.False(info.UsesLegacy);
            Assert.Empty(logger.LinesAt(LogLevel.Warning));
        }
    }

    // Whoever is asked about a host can see that it has signed with the broken hash, and whoever catches the refusal too.
    [Theory(Timeout = Limit)]
    [InlineData(Rsa, SshSignatureAlgorithm.RsaSha1)]
    [InlineData("rsa-sha2-256", SshSignatureAlgorithm.RsaSha256)]
    [InlineData("rsa-sha2-512", SshSignatureAlgorithm.RsaSha512)]
    public async Task The_question_about_a_host_and_its_refusal_say_how_it_signed(string offered, SshSignatureAlgorithm expected)
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Time = _clock,
                HostKeys = [PeerKeys.RsaHost],
                HostKeyAlgorithms = [offered],
            }
        );
        var asked = new List<HostKeyPrompt>();
        SshConnectionOptions options = OptionsFor(peer, logger: null, SshAlgorithms.Legacy);
        options.HostKeyVerifier = new KnownHostsVerifier(
            null,
            (prompt, _) =>
            {
                asked.Add(prompt);
                return ValueTask.FromResult(HostKeyAnswer.Reject);
            }
        )
        {
            ReadOnlyFiles = [],
        };

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        Assert.Equal(expected, Assert.Single(asked).Context.HostKeyAlgorithm);
        Assert.Equal(expected, refused.Context.HostKeyAlgorithm);
    }

    // A person has accepted the RSA key of this host once. With the old algorithms allowed that key is worth more than a new one
    // that nobody knows, also when the server can sign with it by SHA-1 only.
    [Theory(Timeout = Limit)]
    [InlineData(true, "", "ssh-ed25519")]
    [InlineData(true, "ssh-rsa", "ssh-rsa")]
    [InlineData(false, "ssh-rsa", "ssh-ed25519")]
    public async Task A_host_that_is_known_by_its_RSA_key_shows_that_one(bool isLegacy, string known, string agreed)
    {
        string[] knownKeyTypes = known.Length == 0 ? [] : [known];
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Time = _clock,
                HostKeys = [PeerKeys.Ed25519Host, PeerKeys.RsaHost],
                HostKeyAlgorithms = ["ssh-ed25519", Rsa],
            }
        );
        SshConnectionOptions options = OptionsFor(peer, logger: null, isLegacy ? SshAlgorithms.Legacy : SshAlgorithms.Modern);
        options.HostKeyVerifier = new TransportVerifier
        {
            KeyTypes = _ => ValueTask.FromResult<IReadOnlyList<string>>(knownKeyTypes),
        };

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal(agreed, SshAlgorithms.NameOf(connection.Info.HostKeyAlgorithm));
        Assert.Equal(agreed, connection.Info.HostKey.KeyType);
    }

    // Every Dropbear from 2020.79 to 2022.83 has ChaCha20 and counter mode, but neither GCM nor strict key exchange. It would
    // take ChaCha20 where it stands in front of counter mode, and be refused. A server that is late is offered ChaCha20 all the
    // same, behind what an old one takes.
    [Theory(Timeout = Limit)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task A_server_of_2022_gets_counter_mode_and_not_ChaCha20(bool hasAesInstructions, bool isLate)
    {
        SshServerPeerOptions server = ServerOf2022(isLate ? TimeSpan.FromMilliseconds(600) : TimeSpan.Zero);
        await using var run = new TransportRun(_clock, server)
        {
            Algorithms = WithCiphers(SshAlgorithms.Legacy, hasAesInstructions),
        };
        Task<SshTransport> connect = run.ConnectAsync();
        if (isLate)
        {
            await PassLateServerAsync(run);
        }

        SshTransport transport = await connect;

        KexAgreement agreement = transport.Info.Agreement;
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, agreement.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, agreement.CipherToClient);
        Assert.Equal(SshMacAlgorithm.HmacSha256, agreement.MacToServer);
        Assert.Equal(SshMacAlgorithm.HmacSha256, agreement.MacToClient);
        Assert.False(transport.Info.StrictKeyExchange);
        KexLists offer = KexInit.Read(await run.Peer.ReceivedAsync(SshMessage.KexInit, Token), RemoteLimits.Default).Lists;
        string offered = Join(offer.CiphersToServer);
        Assert.Equal(isLate, offered.EndsWith(",aes128-ctr," + ChaCha, StringComparison.Ordinal));
        Assert.Equal(isLate, offered.Contains(ChaCha, StringComparison.Ordinal));
        await run.LogInAsync();
        await run.RoundTripAsync();
        await run.EndAsync();
    }

    // Dropbear has strict key exchange since 2024.84, and gets what it gets from the default policy.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_server_of_that_family_gets_ChaCha20(bool hasAesInstructions)
    {
        SshServerPeerOptions server = SshTransportConnectTests.RecordedServer("dropbear-2026.94", _clock, TimeSpan.Zero);
        await using var run = new TransportRun(_clock, server)
        {
            Algorithms = WithCiphers(SshAlgorithms.Legacy, hasAesInstructions),
        };

        SshTransport transport = await run.ConnectAsync();

        Assert.Equal(SshCipherAlgorithm.ChaCha20Poly1305, transport.Info.Agreement.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.ChaCha20Poly1305, transport.Info.Agreement.CipherToClient);
        Assert.True(transport.Info.StrictKeyExchange);
        Assert.Empty(transport.Info.Agreement.LegacyAlgorithms);
        await run.LogInAsync();
        await run.EndAsync();
    }

    // The same one on a slow line, or behind somebody who holds its lists back. The connection is sound, and what it uses for it
    // is said. The default policy gives it ChaCha20 all the same.
    [Theory(Timeout = Limit)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_new_server_of_that_family_that_is_late_gets_counter_mode_and_it_is_said(
        bool isLegacy,
        bool hasAesInstructions
    )
    {
        SshServerPeerOptions server = SshTransportConnectTests.RecordedServer(
            "dropbear-2026.94",
            _clock,
            TimeSpan.FromMilliseconds(600)
        );
        var logger = new TransportLogger(LogLevel.Warning);
        await using var run = new TransportRun(_clock, server)
        {
            Algorithms = WithCiphers(isLegacy ? SshAlgorithms.Legacy : SshAlgorithms.Modern, hasAesInstructions),
            Logger = logger,
        };

        Task<SshTransport> connect = run.ConnectAsync();
        if (!isLegacy && hasAesInstructions)
        {
            // GCM leads, so this side waits for nothing: the timers are the deadline's and the server's.
            await TransportRun.UntilAsync(() => run.Wire.Writes.Length == 2 && _clock.Armed >= 2);
            _clock.Advance(TimeSpan.FromMilliseconds(600));
        }
        else
        {
            await PassLateServerAsync(run);
        }

        SshTransport transport = await connect;
        KexAgreement agreement = transport.Info.Agreement;
        SshCipherAlgorithm cipher = isLegacy ? SshCipherAlgorithm.Aes256Ctr : SshCipherAlgorithm.ChaCha20Poly1305;
        SshMacAlgorithm? mac = isLegacy ? SshMacAlgorithm.HmacSha256 : null;
        Assert.Equal((cipher, cipher), (agreement.CipherToServer, agreement.CipherToClient));
        Assert.Equal((mac, mac), (agreement.MacToServer, agreement.MacToClient));
        Assert.True(transport.Info.StrictKeyExchange);
        string[] said = isLegacy ? [$"{Peer}: in use for an old server: hmac-sha2-256"] : [];
        Assert.Equal(said, logger.LinesAt(LogLevel.Warning));
        await run.LogInAsync();
        await run.EndAsync();
    }

    // It has a cipher in counter mode and a MAC of today for it, and is refused by the default policy only where GCM leads: the
    // offer goes out before the server's, with ChaCha20 in front of counter mode. Nothing old is needed or used.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_that_the_order_of_the_ciphers_alone_keeps_away_gets_nothing_old(bool hasAesInstructions)
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = [],
            Ciphers = [ChaCha, "aes256-ctr"],
            Macs = ["hmac-sha2-256-etm@openssh.com"],
        };
        await using (
            var modern = new TransportRun(_clock, server) { Algorithms = WithCiphers(SshAlgorithms.Modern, hasAesInstructions) }
        )
        {
            if (hasAesInstructions)
            {
                SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => modern.ConnectAsync());

                // Whether it needs the profile is asked of the default policy as this processor has it.
                Assert.Equal((SshAlgorithmKind.Cipher, KernelAcceleration.Aes), (refused.Kind, refused.LegacyWouldHelp));
                Assert.Equal(
                    KernelAcceleration.Aes,
                    refused.Message.EndsWith(
                        " SshAlgorithms.Legacy reaches it, with a cipher in counter mode and nothing old; a Ciphers line without"
                            + " chacha20-poly1305@openssh.com does the same.",
                        StringComparison.Ordinal
                    )
                );
            }
            else
            {
                Assert.Equal(SshCipherAlgorithm.Aes256Ctr, (await modern.ConnectAsync()).Info.Agreement.CipherToServer);
            }
        }

        var logger = new TransportLogger(LogLevel.Warning);
        await using var legacy = new TransportRun(_clock, server)
        {
            Algorithms = WithCiphers(SshAlgorithms.Legacy, hasAesInstructions),
            Logger = logger,
        };
        KexAgreement agreement = (await legacy.ConnectAsync()).Info.Agreement;

        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, agreement.CipherToServer);
        Assert.Equal(SshMacAlgorithm.HmacSha256Etm, agreement.MacToServer);
        Assert.Empty(agreement.LegacyAlgorithms);
        Assert.Empty(logger.LinesAt(LogLevel.Warning));
    }

    // GCM is agreed on for the one direction, so what is refused is in the lists of the other.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChaCha20_for_one_direction_alone_is_refused_with_the_lists_of_that_one(bool hasAesInstructions)
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = [],
            Ciphers = ["aes128-gcm@openssh.com"],
            CiphersToClient = [ChaCha],
        };
        await using var run = new TransportRun(_clock, server)
        {
            Algorithms = WithCiphers(SshAlgorithms.Modern, hasAesInstructions),
        };

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => run.ConnectAsync());

        Assert.Equal(SshAlgorithmKind.Cipher, refused.Kind);
        Assert.Equal(ChaCha, Join(refused.ServerAlgorithms));

        // Where it leads, this side has seen the server's lists first and left it out.
        Assert.Equal(hasAesInstructions, refused.ClientAlgorithms.Contains(ChaCha));
        Assert.Contains("aes256-ctr", refused.ClientAlgorithms);
        Assert.False(refused.LegacyWouldHelp);
        Assert.Equal(3u, run.GoodbyeInTheClear());
    }

    // The owner of such a router has to read of its ciphers. Its key exchange, with which the default policy fails first, is one
    // that the other profile has.
    [Theory(Timeout = Limit)]
    [InlineData("aes128-cbc", "diffie-hellman-group14-sha1", "cipher to the server")]
    [InlineData("aes128-ctr", "diffie-hellman-group1-sha1", "key exchange method")]
    public async Task A_refusal_that_no_profile_mends_names_the_kind_that_is_missing(string cipher, string exchange, string what)
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = [],
            KeyExchanges = [exchange],
            HostKeys = [PeerKeys.RsaHost],
            HostKeyAlgorithms = [Rsa],
            Ciphers = [cipher],
            Macs = ["hmac-sha1"],
        };
        await using var peer = new SshServerPeer(server);

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(OptionsFor(peer, logger: null, SshAlgorithms.Modern), Token)
        );

        Assert.Equal(SshAlgorithmKind.KeyExchange, refused.Kind);
        Assert.False(refused.LegacyWouldHelp);
        Assert.EndsWith(
            $" No profile of this module reaches it: it has no {what} in common with SshAlgorithms.Legacy.",
            refused.Message,
            StringComparison.Ordinal
        );
    }

    // Cisco IOS allows 768 bits. The key cannot even be read, and a person who has read that a packet was damaged would look in
    // the wrong place.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_host_key_that_no_profile_takes_is_refused_with_its_size_and_what_it_needs(bool isLegacy)
    {
        BigInteger modulus = (BigInteger.One << 767) + 1;
        byte[] key = [.. Strings("ssh-rsa"u8.ToArray()), .. FiniteFieldServer.Mpint(65537), .. FiniteFieldServer.Mpint(modulus)];
        var verifier = new StubVerifier();
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [PeerKeys.RsaHost],
            Outgoing = payload => [payload.Span[0] == SshMessage.KexReply ? WithHostKey(payload.Span, key) : payload],
        };
        await using var peer = new SshServerPeer(server);
        SshConnectionOptions options = OptionsFor(peer, logger: null, isLegacy ? SshAlgorithms.Legacy : SshAlgorithms.Modern);
        options.HostKeyVerifier = verifier;

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
        Assert.False(refused.LegacyWouldHelp);
        Assert.Equal(Peer, refused.Endpoint);
        Assert.Equal(
            "The server's RSA host key has 768 bits. No profile of this module takes one with fewer than 1024: the device needs a"
                + " new key.",
            refused.Message
        );
        Assert.Empty(verifier.Asked);
        Assert.Equal(3u, TransportMessage.DisconnectCode(await peer.ReceivedAsync(SshMessage.Disconnect, Token)));
    }

    // Where the default policy fails with such a server depends on which cipher leads: with GCM in front the offer goes out
    // before the server's, and ChaCha20 is agreed on; with ChaCha20 in front it is left out, and what is missing is a MAC.
    [Theory(Timeout = Limit)]
    [InlineData(true, SshAlgorithmKind.Cipher, "chacha20-poly1305@openssh.com,aes128-ctr,aes256-ctr")]
    [InlineData(false, SshAlgorithmKind.Mac, "hmac-sha1,hmac-sha2-256")]
    public async Task The_default_policy_refuses_a_server_of_2022_and_says_that_the_other_one_would_help(
        bool hasAesInstructions,
        SshAlgorithmKind kind,
        string serverAlgorithms
    )
    {
        var verifier = new TransportVerifier();
        await using var run = new TransportRun(_clock, ServerOf2022())
        {
            Verifier = verifier,
            Algorithms = WithCiphers(SshAlgorithms.Modern, hasAesInstructions),
        };

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => run.ConnectAsync());

        Assert.Equal(kind, refused.Kind);
        Assert.Equal(serverAlgorithms, Join(refused.ServerAlgorithms));
        Assert.True(refused.LegacyWouldHelp);
        Assert.Equal(TransportRun.Endpoint, refused.Endpoint);
        Assert.Equal(3u, run.GoodbyeInTheClear());
        Assert.Empty(verifier.Asked);
    }

    // Neither policy has anything for these servers, so nobody need be asked about the other one.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_the_old_algorithms_do_not_reach_either_is_not_said_to_need_them()
    {
        var chaChaAlone = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = [],
            Ciphers = [ChaCha],
        };
        var oldestExchange = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = [],
            KeyExchanges = [OldestExchange],
        };
        (SshServerPeerOptions Server, SshAlgorithmKind Kind)[] rows =
        [
            (chaChaAlone, SshAlgorithmKind.Cipher),
            (oldestExchange, SshAlgorithmKind.KeyExchange),
        ];
        foreach ((SshServerPeerOptions server, SshAlgorithmKind kind) in rows)
        {
            foreach (SshAlgorithms policy in new[] { SshAlgorithms.Modern, SshAlgorithms.Legacy })
            {
                foreach (bool hasAesInstructions in new[] { true, false })
                {
                    await using var run = new TransportRun(_clock, server)
                    {
                        Algorithms = WithCiphers(policy, hasAesInstructions),
                    };

                    SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => run.ConnectAsync());

                    Assert.Equal(kind, refused.Kind);
                    Assert.False(refused.LegacyWouldHelp);
                }
            }
        }
    }

    // Whatever the key signs with. The least size is the policy's own, so whoever wants the old algorithms and no short keys says
    // so.
    [Theory(Timeout = Limit)]
    [InlineData(false, "rsa-sha2-512")]
    [InlineData(false, "rsa-sha2-256")]
    [InlineData(true, "rsa-sha2-512")]
    [InlineData(true, "ssh-rsa")]
    public async Task A_short_RSA_key_is_refused_before_anybody_is_asked_about_it(bool isLegacy, string algorithm)
    {
        SshAlgorithms policy = isLegacy ? SshAlgorithms.Legacy with { MinimumRsaKeySize = 2048 } : SshAlgorithms.Modern;
        var verifier = new StubVerifier();
        await using var peer = new SshServerPeer(ServerWithShortKey(algorithm));
        SshConnectionOptions options = OptionsFor(peer, logger: null, policy);
        options.HostKeyVerifier = verifier;

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
        Assert.Contains("has 1024 bits; at least 2048", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            " Only SshAlgorithms.Legacy allows so short a key; in an ssh_config that is RequiredRSASize 1024.",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(algorithm, refused.ClientAlgorithms);
        Assert.Equal(algorithm, Join(refused.ServerAlgorithms));
        Assert.True(refused.LegacyWouldHelp);
        Assert.Equal(Peer, refused.Endpoint);
        Assert.Empty(verifier.Asked);
    }

    // The default policy would take the key, so the application's own is what stands in the way.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_is_too_short_for_a_stricter_policy_alone_does_not_ask_for_the_old_algorithms()
    {
        var server = new SshServerPeerOptions { Time = _clock, HostKeys = [PeerKeys.RsaHost] };
        await using var peer = new SshServerPeer(server);
        SshAlgorithms policy = SshAlgorithms.Modern with { MinimumRsaKeySize = 3072 };

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(OptionsFor(peer, logger: null, policy), Token)
        );

        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
        Assert.EndsWith("has 2048 bits; at least 3072 are asked for.", refused.Message, StringComparison.Ordinal);
        Assert.False(refused.LegacyWouldHelp);
    }

    // Its size alone is old about it, and that is no algorithm.
    [Fact(Timeout = Limit)]
    public async Task A_short_RSA_key_that_signs_with_SHA_512_is_a_warning_and_no_old_algorithm()
    {
        await using var peer = new SshServerPeer(ServerWithShortKey("rsa-sha2-512"));
        var logger = new TransportLogger(LogLevel.Warning);

        await using SshConnection connection = await SshConnection.ConnectAsync(OptionsFor(peer, logger), Token);

        Assert.Empty(connection.Info.LegacyAlgorithms);
        Assert.True(connection.Info.UsesLegacy);
        Assert.Equal(1024, connection.Info.HostKey.KeySize);
        Assert.Equal(
            $"{Peer}: in use for an old server: an RSA host key of 1024 bits",
            Assert.Single(logger.LinesAt(LogLevel.Warning))
        );
    }

    // Modern takes no certificate of such an authority. What the host was not accepted by is not in use.
    [Theory(Timeout = Limit)]
    [InlineData(HostKeyDecision.AcceptCertificate, true)]
    [InlineData(HostKeyDecision.Accept, false)]
    public async Task A_short_key_of_the_authority_that_vouched_for_the_host_is_said_too(HostKeyDecision decision, bool isInUse)
    {
        SshCertificate certificate = new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, PeerKeys.Rsa1024Host)
        {
            Role = 2,
            Principals = [SshFace.Host],
        }.Certificate();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Time = _clock, HostCertificates = [certificate] });
        var logger = new TransportLogger(LogLevel.Warning);
        SshConnectionOptions options = OptionsFor(peer, logger);
        options.HostKeyVerifier = new CertificateVerifier(decision);

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Empty(connection.Info.LegacyAlgorithms);
        Assert.Equal(isInUse, connection.Info.UsesLegacy);
        string[] expected = isInUse ? [$"{Peer}: in use for an old server: a certificate authority's RSA key of 1024 bits"] : [];
        Assert.Equal(expected, logger.LinesAt(LogLevel.Warning));
    }

    // A policy with the old names already, as an ssh_config gives it, on a processor that puts GCM first. ChaCha20 is agreed on,
    // and what is in the way is the order of the ciphers.
    [Fact(Timeout = Limit)]
    public async Task ChaCha20_that_is_refused_under_a_policy_with_the_old_names_does_not_ask_for_them_again()
    {
        const string Exchange = "diffie-hellman-group14-sha256";
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            KeyExchanges = [Exchange],
            Ciphers = [ChaCha, "aes256-ctr"],
            Macs = ["hmac-sha2-256-etm@openssh.com"],
            Markers = [],
        };
        SshAlgorithms modern = SshAlgorithms.Modern with
        {
            Ciphers = [SshCipherAlgorithm.Aes256Gcm, SshCipherAlgorithm.ChaCha20Poly1305, SshCipherAlgorithm.Aes256Ctr],
        };

        SshAlgorithmException refused = await RefusedAsync(modern);
        Assert.EndsWith(
            $" It needs what only SshAlgorithms.Legacy allows: {Exchange}.",
            refused.Message,
            StringComparison.Ordinal
        );

        refused = await RefusedAsync(
            modern with
            {
                KeyExchanges = [.. modern.KeyExchanges, SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256],
            }
        );
        Assert.Equal(SshAlgorithmKind.Cipher, refused.Kind);
        Assert.True(refused.LegacyWouldHelp);
        Assert.EndsWith(
            $" SshAlgorithms.Legacy reaches it, with a cipher in counter mode; a Ciphers line without {ChaCha} does the same.",
            refused.Message,
            StringComparison.Ordinal
        );

        async Task<SshAlgorithmException> RefusedAsync(SshAlgorithms policy)
        {
            await using var peer = new SshServerPeer(server);
            return await Assert.ThrowsAsync<SshAlgorithmException>(() =>
                SshConnection.ConnectAsync(OptionsFor(peer, logger: null, policy), Token)
            );
        }
    }

    // Without ChaCha20 such a policy has nothing in common with the server, so nobody is told that leaving it out would do.
    [Theory(Timeout = Limit)]
    [InlineData("diffie-hellman-group14-sha256", "")]
    [InlineData("curve25519-sha256", " and nothing old")]
    public async Task ChaCha20_that_is_refused_under_a_policy_without_counter_mode_is_not_advised_to_be_left_out(
        string exchange,
        string old
    )
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Time = _clock,
                KeyExchanges = [exchange],
                Ciphers = [ChaCha, "aes256-ctr"],
                Macs = ["hmac-sha2-256-etm@openssh.com"],
                Markers = [],
            }
        );
        SshAlgorithms policy = SshAlgorithms.Legacy with
        {
            Ciphers = [SshCipherAlgorithm.Aes256Gcm, SshCipherAlgorithm.ChaCha20Poly1305],
        };

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(OptionsFor(peer, logger: null, policy), Token)
        );

        // Where ChaCha20 leads for want of AES instructions, the default policy reaches the second server, and nothing is added.
        bool needsLegacy = old.Length == 0 || KernelAcceleration.Aes;
        Assert.Equal((SshAlgorithmKind.Cipher, needsLegacy), (refused.Kind, refused.LegacyWouldHelp));
        Assert.EndsWith(
            needsLegacy ? $" SshAlgorithms.Legacy reaches it, with a cipher in counter mode{old}." : " unnoticed.",
            refused.Message,
            StringComparison.Ordinal
        );
    }

    // No correct server changes its lists in the middle of a connection, but nothing keeps one from it.
    [Fact(Timeout = Limit)]
    public async Task A_later_exchange_with_nothing_in_common_ends_the_connection()
    {
        bool hasLoggedIn = false;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            KeyExchanges = ["diffie-hellman-group14-sha256"],
            Outgoing = payload =>
                payload.Span[0] == SshMessage.KexInit && Volatile.Read(ref hasLoggedIn)
                    ? [WithKeyExchange(payload, OldestExchange)]
                    : [payload],
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = SshAlgorithms.Legacy };
        TransportHandler handler = await run.LogInAsync();
        Volatile.Write(ref hasLoggedIn, true);

        Task rekey = run.Peer.RekeyAsync();

        SshAlgorithmException ended = await Assert.ThrowsAsync<SshAlgorithmException>(() => run.Transport.Closed);
        Assert.Same(ended, await handler.Closed);
        Assert.Equal(SshAlgorithmKind.KeyExchange, ended.Kind);
        Assert.Equal(OldestExchange, Join(ended.ServerAlgorithms));
        Assert.False(ended.LegacyWouldHelp);
        Assert.False(ended.IsTransient);
        Assert.Equal(3u, TransportMessage.DisconnectCode(await run.Peer.ReceivedAsync(SshMessage.Disconnect, Token)));
        await Assert.ThrowsAnyAsync<IOException>(() => rekey);
    }

    // No correct server does it, but one that turned to something weaker behind the back of its user is not to be passed over.
    // What was said once is not said again.
    [Fact(Timeout = Limit)]
    public async Task A_later_exchange_says_what_is_old_about_it_and_was_not_said_before()
    {
        // The server reads the lists anew for each KEXINIT.
        List<string> exchanges = [Curve];
        List<string> macs = ["hmac-sha1"];
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            KeyExchanges = exchanges,
            Ciphers = ["aes128-ctr"],
            Macs = macs,
        };
        var logger = new TransportLogger(LogLevel.Warning);
        await using var run = new TransportRun(_clock, server) { Algorithms = SshAlgorithms.Legacy, Logger = logger };
        await run.LogInAsync();
        await RekeyAsync(Curve, "hmac-sha1");
        Assert.Equal([Line("hmac-sha1")], logger.LinesAt(LogLevel.Warning));

        await RekeyAsync("diffie-hellman-group14-sha256", "hmac-sha1");
        await RekeyAsync(Curve, "hmac-sha2-256");
        await RekeyAsync("diffie-hellman-group14-sha256", "hmac-sha1");

        Assert.Equal(
            [Line("hmac-sha1"), Line("diffie-hellman-group14-sha256"), Line("hmac-sha2-256")],
            logger.LinesAt(LogLevel.Warning)
        );
        Assert.Equal("hmac-sha1", Join(run.Transport.Info.Agreement.LegacyAlgorithms));
        await run.EndAsync();

        static string Line(string name) => $"{Peer}: in use for an old server: {name}";

        async Task RekeyAsync(string exchange, string mac)
        {
            exchanges[0] = exchange;
            macs[0] = mac;
            await run.Peer.RekeyAsync().WaitAsync(Token);
            await run.RoundTripAsync();
        }
    }

    // The login looks at them to tell an old server. A later KEXINIT does not change them, and neither does what the server
    // announces.
    [Fact(Timeout = Limit)]
    public async Task The_host_key_names_of_the_first_KEXINIT_stay_with_the_connection()
    {
        // The server reads the list anew for each KEXINIT.
        List<string> names = [Rsa, "ssh-ed25519"];
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeyAlgorithms = names,
            SignatureAlgorithms = ["rsa-sha2-256"],
        };
        await using var run = new TransportRun(_clock, server);

        await run.LogInAsync();
        Assert.Equal("ssh-rsa,ssh-ed25519", NamesOn(run.Transport));
        Assert.Equal(["rsa-sha2-256"], run.Transport.Extensions.SignatureAlgorithms!.AsEnumerable());

        names.Remove(Rsa);
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await run.RoundTripAsync();

        Assert.Equal("ssh-rsa,ssh-ed25519", NamesOn(run.Transport));
        await run.EndAsync();

        // Through the seam, as the login sees them.
        static string NamesOn(ISshPacketLink link) => Join(link.HostKeyAlgorithms);
    }

    // With encrypt-and-MAC the length of a packet comes out of a block that was decrypted before its MAC could be checked.
    // Whoever sits on the path can change it bit by bit, and must not learn from the end of the connection what became of it.
    // What the application is told may say more.
    [Fact(Timeout = Limit)]
    public async Task A_packet_that_was_changed_on_its_way_ends_the_connection_the_same_way_wherever_it_was_changed()
    {
        (string? Limit, Action<Memory<byte>> Change)[] rows =
        [
            // The length over the cap and off the block, then a byte behind it, and the last one of the MAC.
            (nameof(RemoteLimits.MaxPacketLength), static packet => packet.Span[0] ^= 0x40),
            (null, static packet => packet.Span[3] ^= 0x01),
            (null, static packet => packet.Span[20] ^= 0x01),
            (null, static packet => packet.Span[^1] ^= 0x01),
        ];
        List<byte[]> goodbyes = [];
        HashSet<string> messages = [];
        foreach ((string? limit, Action<Memory<byte>> change) in rows)
        {
            bool isOnPath = false;
            var server = new SshServerPeerOptions
            {
                Time = _clock,
                Ciphers = ["aes256-ctr"],
                Macs = ["hmac-sha1"],
                Sealed = packet =>
                {
                    if (Volatile.Read(ref isOnPath))
                    {
                        change(packet);
                    }
                },
            };
            await using var run = new TransportRun(_clock, server) { Algorithms = EncryptAndMac };
            await run.LogInAsync();
            await run.RoundTripAsync();
            Volatile.Write(ref isOnPath, true);

            await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Ignore, 100));

            RemoteProtocolException ended = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
            Assert.Equal(5, ended.CodeToSend);
            Assert.Equal(limit, ended.Limit);
            messages.Add(ended.Message);
            goodbyes.Add(await run.Peer.ReceivedAsync(SshMessage.Disconnect, Token));
        }

        Assert.Equal(3, messages.Count);
        Assert.Equal(5u, TransportMessage.DisconnectCode(goodbyes[0]));
        Assert.All(goodbyes, goodbye => Assert.Equal(goodbyes[0], goodbye));
    }

    // The length is changed to another one that can be, so nothing is wrong with the packet until all that it promises has come.
    // Then the end is that of a wrong MAC, to the server and to the application.
    [Fact(Timeout = Limit)]
    public async Task A_length_that_was_changed_to_one_that_can_be_ends_like_a_wrong_MAC_once_so_many_bytes_have_come()
    {
        // The packet is shorter than that, so flipping this bit of its length adds it.
        const int Added = 256;
        const int Changes = 1;
        const int Counts = 2;
        int stage = 0;
        int size = 0;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Ciphers = ["aes256-ctr"],
            Macs = ["hmac-sha1"],
            Sealed = packet =>
            {
                if (Interlocked.CompareExchange(ref stage, Counts, Changes) == Changes)
                {
                    Volatile.Write(ref size, packet.Length);
                    packet.Span[2] ^= 0x01;
                }
            },
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = EncryptAndMac };
        TransportHandler handler = await run.LogInAsync();
        await run.RoundTripAsync();
        await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        long before = run.Wire.BytesRead;
        byte[] nothing = TransportMessage.Data(SshMessage.Ignore, 100);
        Volatile.Write(ref stage, Changes);

        int sent = 0;
        do
        {
            await run.Peer.SendAsync(nothing);
            sent += Volatile.Read(ref size);
            await TransportRun.UntilAsync(() => run.Wire.BytesRead == before + sent);

            // The connection still takes what this side has to say.
            handler.Send(TransportMessage.GlobalRequest("still-there@peer.test", wantsReply: false));
            await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
            Assert.False(run.Transport.Closed.IsCompleted);
        } while (sent < Added);

        Assert.InRange(size, 100, Added - 1);
        await run.Peer.SendAsync(nothing);

        RemoteProtocolException ended = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Equal(5, ended.CodeToSend);
        Assert.Null(ended.Limit);
        Assert.StartsWith("The tag of packet ", ended.Message, StringComparison.Ordinal);
        byte[] goodbye = await run.Peer.ReceivedAsync(SshMessage.Disconnect, Token);
        Assert.Equal(5u, TransportMessage.DisconnectCode(goodbye));
    }

    // The first block of a packet is decrypted before the rest is there, and only once, however often a read brings a byte. A
    // packet that is longer than the buffer moves into a larger one while its first block is open.
    [Fact(Timeout = Limit)]
    public async Task Reads_of_a_single_byte_make_the_same_connection_with_an_open_first_block()
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = [],
            Ciphers = ["aes256-ctr"],
            Macs = ["hmac-sha1"],
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = EncryptAndMac };
        run.Wire.ReadsSingleBytes = true;

        await run.LogInAsync();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await run.RoundTripAsync();
        Assert.Equal(1, run.Wire.ReadBuffers);
        await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Ignore, 140_000));
        await run.RoundTripAsync();

        Assert.Equal(2, run.Wire.ReadBuffers);
        Assert.Equal(SshMacAlgorithm.HmacSha1, run.Transport.Info.Agreement.MacToClient);
        await run.EndAsync();
    }

    // Such a group would let the server, or whoever broke its small modulus, know the secret. The connect ends before anything
    // is computed in it, and before anybody is asked about the host key.
    [Theory(Timeout = Limit)]
    [InlineData("1,024 bits")]
    [InlineData("an even modulus")]
    [InlineData("the generator 1")]
    public async Task A_group_that_is_not_taken_ends_the_connect_before_anything_is_sent_for_it(string fault)
    {
        // SSH_MSG_KEX_DH_GEX_INIT (RFC 4419 section 5).
        const byte GroupInit = 32;
        BigInteger modulus = fault switch
        {
            "1,024 bits" => (BigInteger.One << 1023) + 1,
            "an even modulus" => BigInteger.One << 2047,
            _ => (BigInteger.One << 2047) + 1,
        };
        BigInteger generator = fault == "the generator 1" ? 1 : 2;
        byte[] group = [SshMessage.KexReply, .. FiniteFieldServer.Mpint(modulus), .. FiniteFieldServer.Mpint(generator)];
        var verifier = new TransportVerifier();
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            KeyExchanges = [GroupExchangeName],
            Outgoing = payload => payload.Span[0] == SshMessage.KexReply ? [group] : [payload],
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = SshAlgorithms.Legacy, Verifier = verifier };

        RemoteProtocolException refused = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.ConnectAsync());

        Assert.Equal(TransportRun.Endpoint, refused.Endpoint);
        Assert.Contains("2048 to 8192 bits", refused.Message, StringComparison.Ordinal);
        Assert.Equal(3u, run.GoodbyeInTheClear());
        Assert.DoesNotContain(TransportMessage.InTheClear(run.Wire.Written), static payload => payload[0] == GroupInit);
        Assert.Empty(verifier.Asked);
    }

    // The server names its group when half of the time is over and never answers the value that this side then sends. The limit
    // is that of the whole exchange, not of each step.
    [Theory(Timeout = Limit)]
    [InlineData(RemotePhase.KeyExchange)]
    [InlineData(RemotePhase.Rekeying)]
    public async Task The_time_limit_runs_over_both_steps_of_a_group_exchange(RemotePhase phase)
    {
        // SSH_MSG_KEX_DH_GEX_INIT and _REPLY (RFC 4419 section 5).
        const byte GroupInit = 32;
        const byte GroupReply = 33;
        var limit = TimeSpan.FromSeconds(30);
        var tick = TimeSpan.FromTicks(1);
        bool isSlow = phase == RemotePhase.KeyExchange;
        byte[]? group = null;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            KeyExchanges = [GroupExchangeName],
            Outgoing = payload =>
            {
                if (
                    !Volatile.Read(ref isSlow) || payload.Span[0] is not (SshMessage.KexReply or GroupReply or SshMessage.NewKeys)
                )
                {
                    return [payload];
                }

                if (payload.Span[0] == SshMessage.KexReply)
                {
                    Volatile.Write(ref group, payload.ToArray());
                }

                return [];
            },
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = SshAlgorithms.Legacy, RekeyTimeout = limit };
        Assert.Equal(limit, TransportRun.ConnectTimeout);
        Task ending;
        if (phase == RemotePhase.KeyExchange)
        {
            ending = run.ConnectAsync();
        }
        else
        {
            await run.LogInAsync();
            await run.Peer.ReceivedAsync(GroupInit, Token);
            Volatile.Write(ref isSlow, true);
            run.Transport.RequestRekey();
            ending = run.Transport.Closed;
        }

        await TransportRun.UntilAsync(() => Volatile.Read(ref group) is not null);
        _clock.Advance(limit / 2);
        await run.Peer.SendAsync(Volatile.Read(ref group)!);
        await run.Peer.ReceivedAsync(GroupInit, Token);
        _clock.Advance((limit / 2) - tick);
        Assert.False(ending.IsCompleted);
        _clock.Advance(tick);

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => ending);
        Assert.Equal(phase, late.Phase);
        Assert.Equal(TransportRun.Endpoint, late.Endpoint);
    }

    // Each direction is agreed on by itself (RFC 4253 section 7.1), so the two may have MACs of different kinds and lengths, and
    // one of them none.
    [Theory(Timeout = Limit)]
    [InlineData(
        "aes256-ctr",
        "hmac-sha2-256",
        "aes128-ctr",
        "hmac-sha1-etm@openssh.com",
        "hmac-sha2-256,hmac-sha1-etm@openssh.com"
    )]
    [InlineData("aes128-ctr", "hmac-sha1", "aes256-gcm@openssh.com", "hmac-sha2-512", "hmac-sha1")]
    [InlineData("aes256-gcm@openssh.com", "hmac-sha1", "aes256-ctr", "hmac-sha2-512", "hmac-sha2-512")]
    public async Task The_two_directions_may_differ_in_everything(
        string cipherToServer,
        string macToServer,
        string cipherToClient,
        string macToClient,
        string old
    )
    {
        var lists = new KexLists
        {
            KeyExchanges = [Curve],
            HostKeys = ["ssh-ed25519"],
            CiphersToServer = [cipherToServer],
            CiphersToClient = [cipherToClient],
            MacsToServer = [macToServer],
            MacsToClient = [macToClient],
        };
        var wire = new MemoryDuplex();
        await using var run = new TransportRun(_clock) { Algorithms = SshAlgorithms.Legacy };
        Task serving = ServeAsync(wire.Second, lists);

        SshTransport transport = await run.ConnectAsync(wire.First);
        TransportHandler handler = await run.AttachAsync();
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);
        await serving;

        Assert.Equal(cipherToServer, SshAlgorithms.NameOf(transport.Info.Agreement.CipherToServer));
        Assert.Equal(cipherToClient, SshAlgorithms.NameOf(transport.Info.Agreement.CipherToClient));
        Assert.Equal(old, Join(transport.Info.Agreement.LegacyAlgorithms));
    }

    // That the user's key signed with SHA-1 is a warning of its own, with the key it is about: another key or a certificate would
    // mend it, whatever the host does. A server that shows no sign of its age is asked with SHA-2 first.
    [Theory(Timeout = Limit)]
    [InlineData(true, "")]
    [InlineData(false, "rsa-sha2-512,rsa-sha2-256")]
    public async Task A_login_that_is_signed_with_SHA_1_is_a_warning_of_its_own(bool looksOld, string refused)
    {
        await using var peer = new SshServerPeer(ServerWithOldLogin(looksOld));
        var logger = new TransportLogger(LogLevel.Warning);
        SshConnectionOptions options = OptionsFor(peer, logger);
        options.Authentication = [new SshPublicKeyAuthentication(PeerKeys.RsaUser)];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal("publickey", connection.Info.AuthenticationMethod);
        Assert.Equal(refused, Join(peer.RefusedAlgorithms));

        // Once, also where the host has signed with it too.
        Assert.Equal("ssh-rsa", Join(connection.Info.LegacyAlgorithms));
        Assert.True(connection.Info.UsesLegacy);
        string fingerprint = PeerKeys.RsaUser.PublicKey.Fingerprint;
        string[] warnings = logger.LinesAt(LogLevel.Warning);
        Assert.Equal(
            $"Login to {Peer}: the key {fingerprint} signs with ssh-rsa, which is RSA with the broken hash SHA-1.",
            warnings[^1]
        );
        Assert.Equal(looksOld ? 2 : 1, warnings.Length);
    }

    // What was offered and refused is not in use. A short key has no name in the list, and its warning has its size.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-rsa, and the server does not know the key", "password", false)]
    [InlineData("a short key with SHA-2", "publickey", true)]
    public async Task What_a_login_leaves_in_use_stands_on_the_connection(string has, string method, bool usesLegacy)
    {
        SshPrivateKey key = usesLegacy ? PeerKeys.Rsa1024Host : PeerKeys.RsaUser;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Time = _clock,
                UserKeys = usesLegacy ? [key.PublicKey] : [],
                LoginAlgorithms = usesLegacy ? null : [Rsa],
            }
        );
        var logger = new TransportLogger(LogLevel.Warning);
        SshConnectionOptions options = OptionsFor(peer, logger);
        options.Authentication = [new SshPublicKeyAuthentication(key), new SshPasswordAuthentication(SshFace.Password)];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal(method, connection.Info.AuthenticationMethod);
        Assert.Equal(usesLegacy ? 0 : 3, peer.RefusedAlgorithms.Count);
        Assert.Empty(connection.Info.LegacyAlgorithms);
        Assert.True(connection.Info.UsesLegacy == usesLegacy, has);
        string[] expected = usesLegacy
            ?
            [
                $"Login to {Peer}: the key {key.PublicKey.Fingerprint} signs, and has 1024 bits, where an RSA key should have 2048.",
            ]
            : [];
        Assert.Equal(expected, logger.LinesAt(LogLevel.Warning));
    }

    [Fact(Timeout = Limit)]
    public async Task The_default_policy_signs_no_login_with_SHA_1_and_says_that_the_other_one_might()
    {
        await using var peer = new SshServerPeer(ServerWithOldLogin(looksOld: false));
        var logger = new TransportLogger(LogLevel.Warning);
        SshConnectionOptions options = OptionsFor(peer, logger, SshAlgorithms.Modern);
        options.Authentication = [new SshPublicKeyAuthentication(PeerKeys.RsaUser)];

        SshAuthenticationException refused = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        Assert.True(refused.LegacyMightHelp);
        Assert.Equal("rsa-sha2-512,rsa-sha2-256", Join(peer.RefusedAlgorithms));
        Assert.Empty(logger.LinesAt(LogLevel.Warning));
    }

    // What a packet to the client has beside whole blocks of 16 bytes tells which MAC it has: the length field where that is not
    // encrypted, and the tag. The two ends derive their keys with one function, so the sizes are what shows that each direction
    // has the MAC that was agreed on for it.
    [Theory(Timeout = Limit)]
    [InlineData(true, "aes256-ctr", "hmac-sha2-256", "aes128-ctr", "hmac-sha1-etm@openssh.com", 4 + 20)]
    [InlineData(false, "aes256-ctr", "hmac-sha2-256", "aes128-ctr", "hmac-sha1-etm@openssh.com", 4 + 20)]
    [InlineData(true, "aes128-ctr", "hmac-sha2-512", "aes256-ctr", "hmac-sha1", 20)]
    [InlineData(false, "aes128-ctr", "hmac-sha2-512", "aes256-ctr", "hmac-sha1", 20)]
    [InlineData(true, "aes256-gcm@openssh.com", "hmac-sha1", "aes256-ctr", "hmac-sha2-512", 64)]
    [InlineData(false, "aes256-gcm@openssh.com", "hmac-sha1", "aes256-ctr", "hmac-sha2-512", 64)]
    public async Task New_keys_keep_two_directions_that_differ(
        bool isStrict,
        string cipherToServer,
        string macToServer,
        string cipherToClient,
        string macToClient,
        int besideBlocks
    )
    {
        var sizes = new ConcurrentQueue<int>();
        bool hasLoggedIn = false;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = isStrict ? [KexLists.OpenSshStrictServer] : [],
            Ciphers = [cipherToServer],
            Macs = [macToServer],
            CiphersToClient = [cipherToClient],
            MacsToClient = [macToClient],
            Sealed = packet =>
            {
                if (Volatile.Read(ref hasLoggedIn))
                {
                    sizes.Enqueue(packet.Length);
                }
            },
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = SshAlgorithms.Legacy };
        await run.LogInAsync();
        Volatile.Write(ref hasLoggedIn, true);

        await SendBothWaysAsync();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await SendBothWaysAsync();
        run.Transport.RequestRekey();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await SendBothWaysAsync();

        KexAgreement agreement = run.Transport.Info.Agreement;
        Assert.Equal(cipherToServer, SshAlgorithms.NameOf(agreement.CipherToServer));
        Assert.Equal(cipherToClient, SshAlgorithms.NameOf(agreement.CipherToClient));
        Assert.Equal(isStrict, run.Transport.Info.StrictKeyExchange);
        Assert.All(sizes, size => Assert.Equal(besideBlocks % 16, size % 16));
        await run.EndAsync();

        async Task SendBothWaysAsync()
        {
            foreach (int length in new[] { 1, 300, 5_000 })
            {
                byte[] nothing = TransportMessage.Data(SshMessage.Ignore, length);
                run.Handler.Send(nothing);
                await run.Peer.SendAsync(nothing);
                await run.RoundTripAsync();
            }
        }
    }

    private static string Join(IEnumerable<string> names) => string.Join(',', names);

    private static SshAlgorithms WithCiphers(SshAlgorithms policy, bool hasAesInstructions) =>
        policy with
        {
            Ciphers = SshAlgorithms.CiphersFor(hasAesInstructions),
        };

    // Lets the time pass for a client that waits 500 ms for the lists of a server that sends them after 600: on the deadline's
    // timer, the server's own, and the one of that wait.
    private async Task PassLateServerAsync(TransportRun run)
    {
        await TransportRun.UntilAsync(() => _clock.Armed >= 3);
        _clock.Advance(TimeSpan.FromMilliseconds(499));
        Assert.Single(run.Wire.Writes);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await TransportRun.UntilAsync(() => run.Wire.Writes.Length == 2);
        _clock.Advance(TimeSpan.FromMilliseconds(100));
    }

    // The same answer of the server with another host key in front.
    private static ReadOnlyMemory<byte> WithHostKey(ReadOnlySpan<byte> reply, byte[] key)
    {
        var reader = new WireReader(reply[1..], "The server's answer");
        reader.ReadString();
        return (byte[])[reply[0], .. Strings(key), .. reader.ReadBytes(reader.Remaining)];
    }

    // The same KEXINIT with one key exchange alone.
    private static ReadOnlyMemory<byte> WithKeyExchange(ReadOnlyMemory<byte> offer, string name)
    {
        KexLists lists = KexInit.Read(offer.Span, RemoteLimits.Default).Lists;
        return KexInit.Create(lists with { KeyExchanges = [name] }).Payload;
    }

    // Plays a server up to its answer to the first request of the login. The scripted one has the same lists for both directions,
    // which this one need not have; its host key and its half of the method are those of the scripted one.
    private static async Task ServeAsync(MemoryDuplexStream wire, KexLists lists)
    {
        // A server that has failed hangs up, or the client would wait for it.
        await using MemoryDuplexStream stream = wire;
        using var sealer = new PacketSealer();
        using var opener = new PacketOpener(RemoteLimits.Default);
        byte[] received = new byte[64 * 1024];
        int start = 0;
        int end = 0;
        byte[] serverLine = "SSH-2.0-TwoWays_1.0"u8.ToArray();
        KexInit own = KexInit.Create(lists);
        byte[] greeting = [.. serverLine, (byte)'\n'];
        await stream.WriteAsync(greeting, Token);
        await SendAsync(own.Payload.ToArray());

        while (!received.AsSpan(0, end).Contains((byte)'\n'))
        {
            await ReadMoreAsync();
        }

        start = received.AsSpan(0, end).IndexOf((byte)'\n') + 1;
        byte[] clientLine = received[..(start - 2)];
        KexInit client = KexInit.Read(await ReceiveAsync(), RemoteLimits.Default);
        KexAgreement agreement = KexNegotiation.Negotiate(client.Lists, own.Lists);
        byte[] clientValue = ReadValue(await ReceiveAsync());

        (HashAlgorithmName hash, byte[] serverValue, byte[] secret) = PeerKeyAgreement.Answer(
            agreement.KeyExchange,
            group: null,
            clientValue
        );
        byte[] hostKey = PeerKeys.Ed25519Host.PublicKey.Blob.ToArray();
        byte[] exchangeHash = ExchangeHash.Compute(
            hash,
            clientLine,
            serverLine,
            client.Payload.Span,
            own.Payload.Span,
            hostKey,
            Strings(clientValue, serverValue),
            secret
        );
        byte[] signature = PeerKeys.Ed25519Host.Sign(SshSignatureAlgorithm.Ed25519, exchangeHash);
        await SendAsync([SshMessage.KexReply, .. Strings(hostKey, serverValue, signature)]);
        await SendAsync([SshMessage.NewKeys]);
        sealer.ChangeKeys(CipherOf(toServer: false), restartSequence: false);

        Assert.Equal(new byte[] { SshMessage.NewKeys }, await ReceiveAsync());
        opener.ChangeKeys(CipherOf(toServer: true), restartSequence: false);
        Assert.Equal(TransportMessage.ServiceRequest, await ReceiveAsync());
        await SendAsync(TransportMessage.Text(SshMessage.ServiceAccept, "ssh-userauth"));

        PacketCipher CipherOf(bool toServer) =>
            KeyDerivation.CreateCipher(agreement, toServer, hash, secret, exchangeHash, exchangeHash);

        async Task SendAsync(byte[] payload)
        {
            byte[] packet = new byte[payload.Length + PacketSealer.MaxOverhead];
            payload.CopyTo(packet, PacketSealer.PayloadOffset);
            await stream.WriteAsync(packet.AsMemory(0, sealer.Seal(packet, payload.Length)), Token);
        }

        async Task<byte[]> ReceiveAsync()
        {
            byte[]? payload;
            while ((payload = TryTake()) is null)
            {
                await ReadMoreAsync();
            }

            return payload;
        }

        byte[]? TryTake()
        {
            if (!opener.TryOpen(received.AsSpan(start, end - start), out ReadOnlySpan<byte> payload, out int size))
            {
                return null;
            }

            start += size;
            return payload.ToArray();
        }

        async Task ReadMoreAsync()
        {
            int read = await stream.ReadAsync(received.AsMemory(end), Token);
            Assert.True(read > 0, "The client has gone.");
            end += read;
        }
    }

    // The one string behind the number of a message.
    private static byte[] ReadValue(byte[] payload)
    {
        var reader = new WireReader(payload, "The client's value");
        Assert.Equal(SshMessage.KexFirst, reader.ReadByte());
        return reader.ReadString().ToArray();
    }

    private static byte[] Strings(params ReadOnlySpan<byte[]> values)
    {
        using var buffer = new WireBuffer();
        foreach (byte[] value in values)
        {
            buffer.WriteString(value);
        }

        return buffer.Span.ToArray();
    }

    private SshConnectionOptions OptionsFor(SshServerPeer peer, ISimpleLogger? logger, SshAlgorithms? policy = null)
    {
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Algorithms = policy ?? SshAlgorithms.Legacy;
        options.Logger = logger;
        options.Time = _clock;
        return options;
    }

    // From common-algo.c and options.h of Dropbear 2013.60, without its Twofish. The scripted server has no code for most of
    // these names, and is never asked for it.
    private SshServerPeerOptions ServerOf2013() =>
        new()
        {
            Time = _clock,
            Identification = "SSH-2.0-dropbear_2013.60",
            KeyExchanges = [OldestExchange, "diffie-hellman-group14-sha1", "kexguess2@matt.ucc.asn.au"],
            Markers = [],
            HostKeys = [PeerKeys.Rsa1024Host],
            HostKeyAlgorithms = [Rsa],
            Ciphers = ["aes128-ctr", "3des-ctr", "aes256-ctr", "aes128-cbc", "3des-cbc", "aes256-cbc"],
            Macs = ["hmac-sha1-96", "hmac-sha1", "hmac-md5"],
        };

    private SshServerPeerOptions ServerOf2022(TimeSpan kexInitDelay = default) =>
        new()
        {
            Time = _clock,
            KexInitDelay = kexInitDelay,
            KeyExchanges = [Curve],
            Markers = [],
            HostKeyAlgorithms = ["ssh-ed25519"],
            Ciphers = [ChaCha, "aes128-ctr", "aes256-ctr"],
            Macs = ["hmac-sha1", "hmac-sha2-256"],
        };

    private SshServerPeerOptions ServerWithShortKey(string algorithm) =>
        new()
        {
            Time = _clock,
            HostKeys = [PeerKeys.Rsa1024Host],
            HostKeyAlgorithms = [algorithm],
        };

    // One that takes the user's RSA key by ssh-rsa alone. Whether that shows before the login depends on its host key.
    private SshServerPeerOptions ServerWithOldLogin(bool looksOld) =>
        new()
        {
            Time = _clock,
            HostKeys = [looksOld ? PeerKeys.RsaHost : PeerKeys.Ed25519Host],
            HostKeyAlgorithms = [looksOld ? Rsa : "ssh-ed25519"],
            UserKeys = [PeerKeys.RsaUser.PublicKey],
            LoginAlgorithms = [Rsa],
        };

    // Asks the host for a certificate, and answers what the test says.
    private sealed class CertificateVerifier(HostKeyDecision decision) : IHostKeyVerifier
    {
        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(decision);

        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(SshCertificate.KeyTypes);
    }
}
