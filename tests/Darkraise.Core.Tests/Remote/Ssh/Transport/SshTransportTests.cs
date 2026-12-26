using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// A connection that goes well, and what the other tests of the transport have in common.
public sealed class SshTransportTests
{
    private readonly ManualClock _clock = new();

    [Fact(Timeout = 30_000)]
    public async Task The_first_exchange_settles_who_the_server_is_and_what_is_used()
    {
        var verifier = new TransportVerifier();
        await using var run = new TransportRun(_clock) { Verifier = verifier };

        SshTransport transport = await run.ConnectAsync();

        Assert.Equal("SSH-2.0-Peer_1.0", transport.Info.ServerIdentification);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, transport.Info.HostKey);
        Assert.True(transport.Info.StrictKeyExchange);
        Assert.Equal(SshKeyExchangeAlgorithm.Curve25519Sha256, transport.Info.Agreement.KeyExchange);
        Assert.Equal(SshSignatureAlgorithm.Ed25519, transport.Info.Agreement.HostKey);
        Assert.Equal(SshCipherAlgorithm.Aes256Gcm, transport.Info.Agreement.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.Aes256Gcm, transport.Info.Agreement.CipherToClient);
        Assert.Null(transport.Info.Agreement.MacToServer);
        Assert.Equal(32, transport.SessionId.Length);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey.Blob.ToArray(), transport.HostKeyBlob.ToArray());
        Assert.True(
            PeerKeys.Ed25519Host.PublicKey.Verify(
                SshSignatureAlgorithm.Ed25519,
                transport.SessionId.Span,
                transport.HostKeySignature.Span
            )
        );
        Assert.Equal(TransportRun.Endpoint, transport.Endpoint);
        Assert.Equal(32_777, transport.MaxPayloadLength);
        Assert.Same(SshServerExtensions.None, transport.Extensions);
        Assert.False(transport.Closed.IsCompleted);

        // Both questions are asked once, about the host by the name it was given.
        Assert.Equal([TransportRun.Endpoint], verifier.KeyTypesAskedFor);
        HostKeyContext asked = Assert.Single(verifier.Asked);
        Assert.Equal(TransportRun.Endpoint, asked.Endpoint);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, asked.Key);
        Assert.Equal([RemotePhase.Identification, RemotePhase.KeyExchange, RemotePhase.HostKeyVerification], run.Progress.Phases);
        await run.EndAsync();
    }

    // Each key exchange, host key type, cipher and MAC that SshAlgorithms.Modern has, once: a login goes through both ways under
    // the first keys, and a request under the second ones. The key exchanges with SHA-384 and SHA-512 have a longer session id.
    // What SshAlgorithms.Legacy has beyond that is in LegacyConnectionTests.
    [Fact(Timeout = 60_000)]
    public async Task Both_sides_have_the_same_keys_with_every_algorithm()
    {
        (SshPrivateKey Key, SshAlgorithms Algorithms)[] rows =
        [
            (
                PeerKeys.Ed25519Host,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.MLKem768X25519Sha256],
                    HostKeys = [SshSignatureAlgorithm.Ed25519],
                    Ciphers = [SshCipherAlgorithm.Aes256Gcm],
                }
            ),
            (
                PeerKeys.EcdsaP256Host,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.Curve25519Sha256],
                    HostKeys = [SshSignatureAlgorithm.EcdsaNistP256],
                    Ciphers = [SshCipherAlgorithm.Aes128Gcm],
                }
            ),
            (
                PeerKeys.EcdsaP384Host,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh],
                    HostKeys = [SshSignatureAlgorithm.EcdsaNistP384],
                    Ciphers = [SshCipherAlgorithm.ChaCha20Poly1305],
                }
            ),
            (
                PeerKeys.EcdsaP521Host,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.EcdhNistP256],
                    HostKeys = [SshSignatureAlgorithm.EcdsaNistP521],
                    Ciphers = [SshCipherAlgorithm.Aes256Ctr],
                    Macs = [SshMacAlgorithm.HmacSha512Etm],
                }
            ),
            (
                PeerKeys.RsaHost,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.EcdhNistP384],
                    HostKeys = [SshSignatureAlgorithm.RsaSha512],
                    Ciphers = [SshCipherAlgorithm.Aes128Ctr],
                    Macs = [SshMacAlgorithm.HmacSha256Etm],
                }
            ),
            (
                PeerKeys.RsaHost,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.EcdhNistP521],
                    HostKeys = [SshSignatureAlgorithm.RsaSha256],
                    Ciphers = [SshCipherAlgorithm.Aes256Gcm],
                }
            ),
        ];

        // An agent is shown the first exchange (session-bind@openssh.com), which has to hold with each of them and after the
        // second one too.
        List<string> failures = [];
        foreach ((SshPrivateKey key, SshAlgorithms algorithms) in rows)
        {
            await using var run = new TransportRun(_clock, new SshServerPeerOptions { Time = _clock, HostKeys = [key] })
            {
                Algorithms = algorithms,
            };
            Exception? error = await Record.ExceptionAsync(async () =>
            {
                await run.LogInAsync();
                await run.RoundTripAsync();
                await run.Peer.RekeyAsync().WaitAsync(TestContext.Current.CancellationToken);
                await run.RoundTripAsync();
                await run.EndAsync();
                Assert.Equal(algorithms.KeyExchanges[0], run.Transport.Info.Agreement.KeyExchange);
                Assert.Equal(algorithms.HostKeys[0], run.Transport.Info.Agreement.HostKey);
                SshPublicKey shown = SshPublicKey.FromBlob(run.Transport.HostKeyBlob.Span);
                Assert.Equal(key.PublicKey, shown);
                Assert.True(
                    shown.Verify(algorithms.HostKeys[0], run.Transport.SessionId.Span, run.Transport.HostKeySignature.Span),
                    "The signature does not hold over the session id."
                );
            });
            if (error is not null)
            {
                failures.Add($"{algorithms.KeyExchanges[0]}: {error}");
            }
        }

        Assert.Empty(failures);
    }

    // A read may end anywhere: within a line, within the length of a packet, in front of its tag.
    [Theory(Timeout = 30_000)]
    [InlineData(SshCipherAlgorithm.Aes256Gcm)]
    [InlineData(SshCipherAlgorithm.ChaCha20Poly1305)]
    [InlineData(SshCipherAlgorithm.Aes256Ctr)]
    public async Task Reads_of_a_single_byte_make_the_same_connection(SshCipherAlgorithm cipher)
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            LinesBefore = ["Authorized use only.", ""],
            SignatureAlgorithms = ["ssh-ed25519"],
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = TransportRun.Policy with { Ciphers = [cipher] } };
        run.Wire.ReadsSingleBytes = true;

        await run.LogInAsync();
        await run.Peer.RekeyAsync().WaitAsync(TestContext.Current.CancellationToken);
        await run.RoundTripAsync();

        Assert.Equal("SSH-2.0-Peer_1.0", run.Transport.Info.ServerIdentification);
        Assert.Equal(["ssh-ed25519"], run.Transport.Extensions.SignatureAlgorithms!.AsEnumerable());
        await run.EndAsync();
    }

    // What the deadline and the caller could still do to a connect must not reach the connection it has made.
    [Fact(Timeout = 30_000)]
    public async Task Once_connected_neither_the_deadline_nor_the_caller_ends_the_connection()
    {
        using var caller = new CancellationTokenSource();
        await using var run = new TransportRun(_clock);
        using var deadline = new RemoteDeadline(
            TransportRun.ConnectTimeout,
            RemotePhase.Connecting,
            TransportRun.Endpoint,
            _clock,
            caller.Token
        );
        await run.ConnectAsync(deadline);

        _clock.Advance(TransportRun.ConnectTimeout);
        Assert.True(deadline.IsExpired);
        await caller.CancelAsync();

        await run.LogInAsync();
        await run.RoundTripAsync();
        await run.EndAsync();
    }
}
