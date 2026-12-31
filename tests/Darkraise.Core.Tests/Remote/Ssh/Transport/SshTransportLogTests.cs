using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// The lines that a transport writes, each at its level, and what never stands in one.
public sealed class SshTransportLogTests
{
    private const string Host = "peer.test:22";

    private readonly ManualClock _clock = new();

    // What a server agrees on that has other algorithms for what it sends than for what it receives.
    internal static SshTransportInfo TwoWays =>
        new()
        {
            ServerIdentification = "SSH-2.0-Peer_1.0",
            HostKey = PeerKeys.Ed25519Host.PublicKey,
            Agreement = new KexAgreement
            {
                KeyExchange = SshKeyExchangeAlgorithm.Curve25519Sha256,
                HostKey = SshSignatureAlgorithm.Ed25519,
                CipherToServer = SshCipherAlgorithm.Aes128Ctr,
                CipherToClient = SshCipherAlgorithm.Aes256Ctr,
                MacToServer = SshMacAlgorithm.HmacSha256Etm,
                MacToClient = SshMacAlgorithm.HmacSha512Etm,
            },
            StrictKeyExchange = true,
        };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = 30_000)]
    public async Task A_connection_says_what_was_agreed_on_and_how_it_ended()
    {
        var logger = new TransportLogger(LogLevel.Debug);
        await using var run = new TransportRun(_clock) { Logger = logger };
        await run.LogInAsync();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await run.RoundTripAsync();
        await run.EndAsync();

        string[] information = logger.LinesAt(LogLevel.Information);
        Assert.Equal(2, information.Length);
        AssertHolds(
            information[0],
            $"Connected to {Host}",
            "\"SSH-2.0-Peer_1.0\"",
            "curve25519-sha256 (strict)",
            "ssh-ed25519",
            "aes256-gcm@openssh.com to the server",
            "aes256-gcm@openssh.com to the client"
        );
        Assert.Equal($"The connection to {Host} was closed by this side.", information[1]);

        string[] debug = logger.LinesAt(LogLevel.Debug);
        Assert.Equal($"Exchanging identifications with {Host}.", debug[0]);
        Assert.Equal($"{Host} identifies itself as \"SSH-2.0-Peer_1.0\".", debug[1]);
        AssertHolds(debug[2], $"Exchanging keys with {Host}", "curve25519-sha256,ecdh-sha2-nistp256", "mlkem768x25519-sha256");
        AssertHolds(debug[3], "verifier", Host, "ssh-ed25519", PeerKeys.Ed25519Host.PublicKey.Fingerprint);
        AssertHolds(debug[4], Host, "accepted");
        AssertHolds(debug[5], Host, "new keys");

        // The keys once more: the start, both lists, the end.
        AssertHolds(debug[6], Host, "replaced");
        AssertHolds(debug[7], $"Exchanging keys with {Host}");
        AssertHolds(debug[8], Host, "new keys");
        Assert.Equal(9, debug.Length);
        Assert.Empty(logger.LinesAt(LogLevel.Warning));
        Assert.Empty(logger.LinesAt(LogLevel.Trace));
    }

    // The two directions are agreed on each by itself.
    [Fact]
    public void Each_direction_is_named_with_its_own_algorithms()
    {
        var logger = new TransportLogger(LogLevel.Information);

        TransportLog.Connected(logger, TransportRun.Endpoint, TwoWays);

        Assert.Equal(
            $"Connected to {Host}, which is \"SSH-2.0-Peer_1.0\": curve25519-sha256 (strict), ssh-ed25519,"
                + " aes128-ctr with hmac-sha2-256-etm@openssh.com to the server,"
                + " aes256-ctr with hmac-sha2-512-etm@openssh.com to the client.",
            Assert.Single(logger.LinesAt(LogLevel.Information))
        );
    }

    // One line for everything that is in use for the sake of an old server, with each name once. The algorithms and the size of
    // the host's key are looked at each by itself: a key of 1,024 bits may sign with SHA-512.
    [Fact]
    public void What_is_in_use_for_an_old_server_is_one_warning()
    {
        KexAgreement modern = TwoWays.Agreement;
        KexAgreement old = modern with
        {
            KeyExchange = SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1,
            HostKey = SshSignatureAlgorithm.RsaSha1,
            MacToServer = SshMacAlgorithm.HmacSha1,
            MacToClient = SshMacAlgorithm.HmacSha1,
        };
        KexAgreement twoMacs = modern with
        {
            MacToServer = SshMacAlgorithm.HmacSha256,
            MacToClient = SshMacAlgorithm.HmacSha1Etm,
        };
        KexAgreement gcm = modern with
        {
            KeyExchange = SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256,
            CipherToServer = SshCipherAlgorithm.Aes256Gcm,
            CipherToClient = SshCipherAlgorithm.Aes256Gcm,
            MacToServer = null,
            MacToClient = null,
        };
        KexAgreement rsa = modern with { HostKey = SshSignatureAlgorithm.RsaSha512 };
        SshPublicKey ed25519 = PeerKeys.Ed25519Host.PublicKey;
        SshPublicKey rsa1024 = PeerKeys.Rsa1024Host.PublicKey;
        SshPublicKey rsa2048 = PeerKeys.RsaHost.PublicKey;
        (KexAgreement Agreement, SshPublicKey Key, string? InUse)[] rows =
        [
            (modern, ed25519, null),
            (rsa, rsa2048, null),
            (old, rsa1024, "diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1, an RSA host key of 1024 bits"),
            (old, rsa2048, "diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1"),
            (twoMacs, ed25519, "hmac-sha2-256, hmac-sha1-etm@openssh.com"),
            (gcm, ed25519, "diffie-hellman-group-exchange-sha256"),
            (rsa, rsa1024, "an RSA host key of 1024 bits"),
        ];

        foreach ((KexAgreement agreement, SshPublicKey key, string? inUse) in rows)
        {
            var logger = new TransportLogger(LogLevel.Trace);

            TransportLog.UsesOldAlgorithms(logger, TransportRun.Endpoint, TwoWays with { Agreement = agreement, HostKey = key });

            string? line = logger.LinesAt(LogLevel.Warning).SingleOrDefault();
            Assert.Equal(inUse is null ? null : $"{Host}: in use for an old server: {inUse}", line);
            Assert.Empty(logger.LinesAt(LogLevel.Information));
        }
    }

    // The size of a packet is on the wire for all to see, while that of its payload would say how long the password is. This
    // login has 52 bytes of payload, and one with a password of any length up to 15 bytes fills the same packet.
    [Fact(Timeout = 30_000)]
    public async Task Each_packet_leaves_its_number_and_its_size_on_the_wire()
    {
        var logger = new TransportLogger(LogLevel.Trace);
        await using var run = new TransportRun(_clock) { Logger = logger };
        await run.LogInAsync();
        await run.EndAsync();

        string[] trace = logger.LinesAt(LogLevel.Trace);
        Assert.Contains($"Sent to {Host}: message 21 in a packet of 16 bytes.", trace);
        Assert.Contains($"Received from {Host}: message 52 in a packet of 36 bytes.", trace);
        LogLevel[] levels = [LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning];
        string[] lines = [.. levels.SelectMany(level => logger.LinesAt(level))];
        Assert.DoesNotContain(lines, static line => line.Contains("password", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(
            $"Sent to {Host}: message 50 in a packet of 84 bytes.",
            Assert.Single(lines, static line => line.Contains("message 50 ", StringComparison.Ordinal))
        );
    }

    // Text of a server could write a line of its own into a log, or drive the terminal of whoever reads it.
    [Fact(Timeout = 30_000)]
    public async Task What_the_server_says_is_escaped_in_the_log_and_nowhere_else()
    {
        const string Identification = "SSH-2.0-Peer \u001b[2J\u202e";
        var logger = new TransportLogger(LogLevel.Trace);
        var server = new SshServerPeerOptions { Time = _clock, Identification = Identification };
        await using var run = new TransportRun(_clock, server) { Logger = logger };
        await run.LogInAsync();
        await run.Peer.DisconnectAsync(11, "bye\n2026-01-01 forged line");
        await Assert.ThrowsAsync<RemoteConnectionException>(() => run.Transport.Closed);

        Assert.Equal(Identification, run.Transport.Info.ServerIdentification);
        string[] information = logger.LinesAt(LogLevel.Information);
        Assert.Contains("\"SSH-2.0-Peer \\u001B[2J\\u202E\"", information[0], StringComparison.Ordinal);
        Assert.Contains("bye\\n2026-01-01 forged line", information[1], StringComparison.Ordinal);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_limit_that_was_passed_is_a_warning()
    {
        var logger = new TransportLogger(LogLevel.Information);
        var wire = new MemoryDuplex();
        await wire.Second.WriteAsync(new byte[] { (byte)'\n' }, Token);
        await wire.Second.WriteAsync(new byte[] { (byte)'\n' }, Token);
        await using var run = new TransportRun(_clock)
        {
            Logger = logger,
            Limits = RemoteLimits.Default with { MaxLinesBeforeIdentification = 1 },
        };

        await Assert.ThrowsAsync<RemoteProtocolException>(() => run.ConnectAsync(wire.First));

        AssertHolds(Assert.Single(logger.LinesAt(LogLevel.Warning)), "MaxLinesBeforeIdentification is 1", Host);
        AssertHolds(Assert.Single(logger.LinesAt(LogLevel.Information)), $"The connection to {Host} was closed because");
    }

    // The first silent interval only asks.
    [Fact(Timeout = 30_000)]
    public async Task Every_keep_alive_without_an_answer_is_a_warning()
    {
        var logger = new TransportLogger(LogLevel.Information);
        TimeSpan interval = TimeSpan.FromSeconds(30);
        await using var run = new TransportRun(_clock) { Logger = logger, KeepAliveInterval = interval };
        await run.LogInAsync();
        await TransportRun.UntilAsync(() => _clock.Armed == 1);
        await run.StopWritingAsync();

        for (int warnings = 0; warnings < 3; warnings++)
        {
            _clock.Advance(interval);
            Assert.Equal(warnings, logger.LinesAt(LogLevel.Warning).Length);
        }

        AssertHolds(logger.LinesAt(LogLevel.Warning)[1], Host, " 2 ");
    }

    // A sink with a full disk ends no connection, whichever loop it is called from.
    [Fact(Timeout = 30_000)]
    public async Task A_logger_that_throws_ends_nothing()
    {
        var logger = new TransportLogger(LogLevel.Trace) { Logging = static () => throw new IOException("The disk is full.") };
        await using var run = new TransportRun(_clock) { Logger = logger };
        await run.LogInAsync();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await run.RoundTripAsync();
        await run.EndAsync();
    }

    private static void AssertHolds(string line, params string[] parts)
    {
        foreach (string part in parts)
        {
            Assert.Contains(part, line, StringComparison.Ordinal);
        }
    }
}
