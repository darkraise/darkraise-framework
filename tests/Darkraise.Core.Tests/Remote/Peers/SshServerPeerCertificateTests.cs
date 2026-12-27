using System.Buffers.Binary;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Transport;
using static Darkraise.Tests.Remote.Peers.PeerClient;

namespace Darkraise.Tests.Remote.Peers;

// The scripted server with certificates (OpenSSH's PROTOCOL.certkeys) and with logins that name its host key (section 3.1 of
// OpenSSH's PROTOCOL). PeerClient takes a bare key for the host's, so where the server shows a certificate the module's transport
// is the client. What only another implementation can say about both OpenSshClientTests asks.
public sealed class SshServerPeerCertificateTests
{
    private const string HostBound = "publickey-hostbound-v00@openssh.com";

    // Signs every certificate here unless a test wants another authority.
    private static readonly SshPrivateKey Authority = PeerKeys.OtherEd25519Host;

    private readonly ManualClock _clock = new();

    // What a certificate goes under in a KEXINIT and in a login.
    public static TheoryData<string> Names =>
        [
            "ssh-ed25519-cert-v01@openssh.com",
            "ecdsa-sha2-nistp256-cert-v01@openssh.com",
            "ecdsa-sha2-nistp384-cert-v01@openssh.com",
            "ecdsa-sha2-nistp521-cert-v01@openssh.com",
            "rsa-sha2-512-cert-v01@openssh.com",
            "rsa-sha2-256-cert-v01@openssh.com",
            "sk-ssh-ed25519-cert-v01@openssh.com",
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
        ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // A certificate over a key that the server does not have proves nothing.
    [Fact(Timeout = 30_000)]
    public async Task The_names_of_certificates_lead_the_host_key_algorithms()
    {
        SshPrivateKey[] keys = [PeerKeys.Ed25519Host, PeerKeys.RsaHost];
        SshCertificate certificate = HostCertificate(PeerKeys.RsaHost);
        SshCertificate stranger = HostCertificate(PeerKeys.EcdsaP256Host);
        (SshServerPeerOptions Options, string[] Names)[] rows =
        [
            (
                new() { HostKeys = keys, HostCertificates = [stranger, certificate] },
                [
                    "rsa-sha2-512-cert-v01@openssh.com",
                    "rsa-sha2-256-cert-v01@openssh.com",
                    "ssh-ed25519",
                    "rsa-sha2-512",
                    "rsa-sha2-256",
                ]
            ),
            (new() { HostKeys = keys, HostCertificates = [stranger] }, ["ssh-ed25519", "rsa-sha2-512", "rsa-sha2-256"]),
            (
                new()
                {
                    HostKeys = keys,
                    HostCertificates = [certificate],
                    HostKeyAlgorithms = ["ssh-ed25519"],
                },
                ["ssh-ed25519"]
            ),
        ];
        foreach ((SshServerPeerOptions options, string[] names) in rows)
        {
            await using var peer = new SshServerPeer(options);
            await using PeerClient client = await ConnectAsync(peer);

            KexInit offer = KexInit.Read(await client.ReceiveAsync(20), RemoteLimits.Default);

            Assert.Equal(names, offer.Lists.HostKeys);
        }
    }

    // The client finds that the proof covers the whole certificate and is made with the key in it, and that the authority vouches
    // for this host. Of two certificates the server shows the one that was agreed on.
    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Names))]
    public async Task A_certificate_proves_the_host(string name)
    {
        (SshPrivateKey key, SshSignatureAlgorithm algorithm) = KeyOf(name);
        SshPrivateKey other = algorithm == SshSignatureAlgorithm.Ed25519 ? PeerKeys.EcdsaP256Host : PeerKeys.Ed25519Host;
        SshCertificate certificate = HostCertificate(key);
        await using var run = new TransportRun(_clock, Server([other, key], [HostCertificate(other), certificate]))
        {
            Verifier = TrustingAuthority(),
            Algorithms = TransportRun.Policy with
            {
                HostKeys = [algorithm],
                AuthoritySignatures = [SshSignatureAlgorithm.Ed25519],
            },
        };

        SshTransport transport = await run.ConnectAsync();

        Assert.True(transport.Info.Agreement.IsHostCertificate);
        Assert.Equal(algorithm, transport.Info.Agreement.HostKey);
        Assert.Equal(key.PublicKey, transport.Info.HostKey);
        Assert.Equal(certificate.Blob.ToArray(), transport.Info.HostCertificate?.Blob.ToArray());
        Assert.Equal(certificate.Blob.ToArray(), transport.HostKeyBlob.ToArray());
        await run.LogInAsync();
        await run.RoundTripAsync();
        await run.EndAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task A_client_that_asks_for_the_key_first_is_shown_the_key()
    {
        SshPrivateKey key = PeerKeys.Ed25519Host;
        await using var run = new TransportRun(_clock, Server([key], [HostCertificate(key)]));

        SshTransport transport = await run.ConnectAsync();

        Assert.False(transport.Info.Agreement.IsHostCertificate);
        Assert.Null(transport.Info.HostCertificate);
        Assert.Equal(key.PublicKey.Blob.ToArray(), transport.HostKeyBlob.ToArray());
        await run.LogInAsync();
        await run.EndAsync();
    }

    // The server that offers what it does not have shows its bare key, which no client may take for a certificate.
    [Fact(Timeout = 30_000)]
    public async Task A_certificate_that_is_not_there_is_the_bare_key()
    {
        var server = new SshServerPeerOptions { Time = _clock, HostKeyAlgorithms = ["ssh-ed25519-cert-v01@openssh.com"] };
        await using var run = new TransportRun(_clock, server) { Verifier = TrustingAuthority() };

        await Assert.ThrowsAsync<RemoteProtocolException>(() => run.ConnectAsync());
    }

    // To a client another certificate over the same key is another host key.
    [Fact(Timeout = 30_000)]
    public async Task A_later_exchange_shows_the_certificate_that_is_set_by_then()
    {
        SshPrivateKey key = PeerKeys.Ed25519Host;
        SshCertificate first = HostCertificate(key);
        SshCertificate second = HostCertificate(key, "another one");
        await using var run = new TransportRun(_clock, Server([key], [first])) { Verifier = TrustingAuthority() };
        await run.LogInAsync();
        await run.Peer.RekeyAsync();
        await run.RoundTripAsync();
        run.Peer.HostCertificates = [second];

        Task rekey = run.Peer.RekeyAsync();

        await Assert.ThrowsAsync<SshHostKeyException>(() => run.Transport.Closed);
        await Assert.ThrowsAnyAsync<IOException>(() => rekey);
    }

    // RFC 8308 section 2.3: the number of extensions, and each as two strings. Without any there is no message: the next one is
    // then the answer to the client's request.
    [Fact(Timeout = 30_000)]
    public async Task What_the_server_announces_is_one_message()
    {
        string[] names = ["ssh-ed25519", "rsa-sha2-256"];
        string[] algorithms = ["server-sig-algs", "ssh-ed25519,rsa-sha2-256"];
        string[] agentForward = ["agent-forward", "0"];
        string[] hostBound = ["publickey-hostbound@openssh.com", "0"];
        (bool HasAlgorithms, bool ForwardsAgent, bool IsHostBound, string[] Extensions)[] rows =
        [
            (false, false, false, []),
            (true, false, false, algorithms),
            (false, false, true, hostBound),
            (true, false, true, [.. algorithms, .. hostBound]),
            (false, true, true, [.. agentForward, .. hostBound]),
            (true, true, true, [.. algorithms, .. agentForward, .. hostBound]),
        ];
        foreach ((bool hasAlgorithms, bool forwardsAgent, bool isHostBound, string[] extensions) in rows)
        {
            var options = new SshServerPeerOptions
            {
                SignatureAlgorithms = hasAlgorithms ? names : null,
                AnnouncesAgentForward = forwardsAgent,
                AnnouncesHostBound = isHostBound,
            };
            await using var peer = new SshServerPeer(options);
            await using PeerClient client = await ConnectAsync(peer);
            await client.ExchangeAsync();
            if (extensions.Length > 0)
            {
                byte[] announcement = Say(
                    7,
                    w =>
                    {
                        w.WriteUInt32((uint)extensions.Length / 2);
                        foreach (string text in extensions)
                        {
                            w.WriteText(text);
                        }
                    }
                );
                Assert.Equal(announcement, await client.ReceiveAsync());
            }

            await client.AskForServiceAsync();
        }
    }

    // The question first, whose answer names the algorithm and the certificate as they came. The signature names the plain
    // algorithm and covers the certificate.
    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Names))]
    public async Task A_certificate_of_a_known_authority_logs_in(string name)
    {
        (SshPrivateKey key, SshSignatureAlgorithm algorithm) = KeyOf(name);
        ReadOnlyMemory<byte> certificate = new CertificateBuilder(key.PublicKey, Authority).Blob();
        var options = new SshServerPeerOptions { UserKeys = [], UserAuthorities = [Authority.PublicKey] };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();

        await client.SendAsync(Login("publickey", Shown(name, certificate, isSigned: false)));
        Assert.Equal(WouldDo(name, certificate), await client.ReceiveAsync());
        byte[] request = Login("publickey", Shown(name, certificate, isSigned: true));
        await client.SendAsync([.. request, .. Field(key.Sign(algorithm, request))]);
        _ = await client.ReceiveAsync(51);
        await client.SendAsync(Signed(client.SessionId, request, key, algorithm));
        Assert.Equal(new byte[] { 52 }, await client.ReceiveAsync());
    }

    // The certificates of the rows are right but for what the row says. A question and a login get the same verdict.
    [Fact(Timeout = 30_000)]
    public async Task A_certificate_lets_in_only_whom_it_names_and_only_while_it_is_valid()
    {
        SshPrivateKey user = PeerKeys.Ed25519User;
        SshPublicKey key = user.PublicKey;
        ulong now = (ulong)_clock.GetUtcNow().ToUnixTimeSeconds();
        (string What, CertificateBuilder Certificate, bool IsTaken)[] rows =
        [
            ("nothing else", new(key, Authority), true),
            ("valid from now on", new(key, Authority) { ValidAfter = now }, true),
            ("valid from the next second on", new(key, Authority) { ValidAfter = now + 1 }, false),
            ("valid until the next second", new(key, Authority) { ValidBefore = now + 1 }, true),
            ("valid until now", new(key, Authority) { ValidBefore = now }, false),
            ("for two users", new(key, Authority) { Principals = ["root", "user"] }, true),
            ("for another user", new(key, Authority) { Principals = ["root"] }, false),
            ("for a user in another case", new(key, Authority) { Principals = ["User"] }, false),
            ("for nobody", new(key, Authority) { Principals = [] }, false),
            ("an extension", new(key, Authority) { Extensions = [("x@example.org", [])] }, true),
            ("a critical option", new(key, Authority) { CriticalOptions = [("verify-required", [])] }, false),
            ("a host's", new(key, Authority) { Role = 2 }, false),
            ("of another authority", new(key, PeerKeys.EcdsaP256Host), false),
            ("of the user", new(key, user), false),
            ("a signature that does not hold", new(key, Authority) { Field = LastBitOfSignatureFlipped }, false),
            ("a byte behind its end", new(key, Authority) { Behind = [0] }, false),
        ];
        var options = new SshServerPeerOptions { Time = _clock, UserAuthorities = [Authority.PublicKey] };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();
        foreach ((string what, CertificateBuilder builder, bool isTaken) in rows)
        {
            byte[] certificate = builder.Blob();
            await client.SendAsync(Login("publickey", Shown("ssh-ed25519-cert-v01@openssh.com", certificate, isSigned: false)));
            byte[] answer = await client.ReceiveAsync();
            Assert.True(answer[0] == (isTaken ? 60 : 51), what);
            if (!isTaken)
            {
                byte[] request = Login("publickey", Shown("ssh-ed25519-cert-v01@openssh.com", certificate, isSigned: true));
                await client.SendAsync(Signed(client.SessionId, request, user, SshSignatureAlgorithm.Ed25519));
                answer = await client.ReceiveAsync();
                Assert.True(answer[0] == 51, what);
            }
        }
    }

    // An RSA key has two names, and a server says which it takes. One that names neither is an old one: it takes the key under
    // both and no certificate.
    [Fact(Timeout = 30_000)]
    public async Task A_name_belongs_to_what_it_names_and_an_RSA_name_is_announced()
    {
        ReadOnlyMemory<byte> rsaKey = PeerKeys.RsaUser.PublicKey.Blob;
        ReadOnlyMemory<byte> rsa = new CertificateBuilder(PeerKeys.RsaUser.PublicKey, Authority).Blob();
        ReadOnlyMemory<byte> key = PeerKeys.Ed25519User.PublicKey.Blob;
        ReadOnlyMemory<byte> certificate = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, Authority).Blob();
        (string[]? Announced, string Name, ReadOnlyMemory<byte> Blob, bool IsTaken)[] rows =
        [
            (null, "rsa-sha2-512-cert-v01@openssh.com", rsa, true),
            (["rsa-sha2-256"], "rsa-sha2-256-cert-v01@openssh.com", rsa, true),
            (["rsa-sha2-256"], "rsa-sha2-512-cert-v01@openssh.com", rsa, false),
            (["ssh-ed25519"], "rsa-sha2-512-cert-v01@openssh.com", rsa, false),
            (["ssh-ed25519"], "rsa-sha2-512", rsaKey, true),
            (["rsa-sha2-256"], "ssh-ed25519-cert-v01@openssh.com", certificate, true),
            (null, "ssh-rsa-cert-v01@openssh.com", rsa, false),
            (null, "ssh-ed25519-cert-v01@openssh.com", rsa, false),
            (null, "ssh-ed25519-cert-v01@openssh.com", key, false),
            (null, "ssh-ed25519", certificate, false),
        ];
        foreach ((string[]? announced, string name, ReadOnlyMemory<byte> blob, bool isTaken) in rows)
        {
            var options = new SshServerPeerOptions
            {
                UserKeys = [PeerKeys.Ed25519User.PublicKey, PeerKeys.RsaUser.PublicKey],
                UserAuthorities = [Authority.PublicKey],
                SignatureAlgorithms = announced,
            };
            await using var peer = new SshServerPeer(options);
            await using PeerClient client = await ConnectAsync(peer);
            await client.ExchangeAsync();
            if (announced is not null)
            {
                _ = await client.ReceiveAsync(7);
            }

            await client.AskForServiceAsync();
            await client.SendAsync(Login("publickey", Shown(name, blob, isSigned: false)));

            byte[] expected = isTaken
                ? WouldDo(name, blob)
                : Refusal("publickey,password,keyboard-interactive", isPartial: false);
            Assert.Equal(expected, await client.ReceiveAsync());
        }
    }

    // The host key stands behind the user's and is signed with the rest. To the server it is the method "publickey".
    [Fact(Timeout = 30_000)]
    public async Task A_login_may_name_the_host_key_it_goes_to()
    {
        SshPrivateKey user = PeerKeys.Ed25519User;
        ReadOnlyMemory<byte> key = user.PublicKey.Blob;
        ReadOnlyMemory<byte> hostKey = PeerKeys.Ed25519Host.PublicKey.Blob;
        var options = new SshServerPeerOptions
        {
            AnnouncesHostBound = true,
            Methods = ["publickey", "password"],
            RequiresAllMethods = true,
        };
        await using var peer = new SshServerPeer(options);
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        _ = await client.ReceiveAsync(7);
        await client.AskForServiceAsync();

        await client.SendAsync(Login(HostBound, Shown("ssh-ed25519", key, isSigned: false, hostKey)));
        Assert.Equal(WouldDo("ssh-ed25519", key), await client.ReceiveAsync());

        // What an unbound login signs is no signature of a bound one.
        byte[] unbound = Login("publickey", Shown("ssh-ed25519", key, isSigned: true));
        byte[] request = Login(HostBound, Shown("ssh-ed25519", key, isSigned: true, hostKey));
        byte[] signature = user.Sign(SshSignatureAlgorithm.Ed25519, [.. Field(client.SessionId), .. unbound]);
        await client.SendAsync([.. request, .. Field(signature)]);
        Assert.Equal(Refusal("publickey,password", isPartial: false), await client.ReceiveAsync());

        await client.SendAsync(Signed(client.SessionId, request, user, SshSignatureAlgorithm.Ed25519));
        Assert.Equal(Refusal("password", isPartial: true), await client.ReceiveAsync());
        await client.SendAsync(Login("password", Password("password")));
        Assert.Equal(new byte[] { 52 }, await client.ReceiveAsync());
    }

    // A server that has not announced it does not know the method.
    [Fact(Timeout = 30_000)]
    public async Task A_bound_login_that_was_not_announced_is_refused()
    {
        SshPrivateKey user = PeerKeys.Ed25519User;
        ReadOnlyMemory<byte> hostKey = PeerKeys.Ed25519Host.PublicKey.Blob;
        await using var peer = new SshServerPeer();
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        await client.AskForServiceAsync();
        byte[] request = Login(HostBound, Shown("ssh-ed25519", user.PublicKey.Blob, isSigned: true, hostKey));

        await client.SendAsync(Signed(client.SessionId, request, user, SshSignatureAlgorithm.Ed25519));

        Assert.Equal(Refusal("publickey,password,keyboard-interactive", isPartial: false), await client.ReceiveAsync());
    }

    // It would be the login of a client that talks to somebody else, who hands on what it says.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_login_that_is_bound_to_another_host_ends_the_connection(bool isSigned)
    {
        SshPrivateKey user = PeerKeys.Ed25519User;
        ReadOnlyMemory<byte> hostKey = PeerKeys.OtherEd25519Host.PublicKey.Blob;
        await using var peer = new SshServerPeer(new SshServerPeerOptions { AnnouncesHostBound = true });
        await using PeerClient client = await ConnectAsync(peer);
        await client.ExchangeAsync();
        _ = await client.ReceiveAsync(7);
        await client.AskForServiceAsync();
        byte[] request = Login(HostBound, Shown("ssh-ed25519", user.PublicKey.Blob, isSigned, hostKey));

        await client.SendAsync(isSigned ? Signed(client.SessionId, request, user, SshSignatureAlgorithm.Ed25519) : request);

        byte[] goodbye = await client.ReceiveAsync(1);
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(goodbye.AsSpan(1)));
        await Assert.ThrowsAsync<RemoteProtocolException>(() => peer.Completion.WaitAsync(Token));
    }

    // The key inside the certificate is not what the host has shown.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_login_is_bound_to_the_whole_certificate(bool namesCertificate)
    {
        SshPrivateKey user = PeerKeys.Ed25519User;
        SshCertificate certificate = HostCertificate(PeerKeys.Ed25519Host);
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostCertificates = [certificate],
            AnnouncesHostBound = true,
        };
        await using var run = new TransportRun(_clock, server) { Verifier = TrustingAuthority() };
        TransportHandler handler = await run.AttachAsync();
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);
        Assert.True(run.Transport.Extensions.HostBoundPublicKey);
        ReadOnlyMemory<byte> hostKey = namesCertificate ? certificate.Blob : certificate.Key.Blob;
        byte[] request = Login(HostBound, Shown("ssh-ed25519", user.PublicKey.Blob, isSigned: true, hostKey));

        handler.Send(Signed(run.Transport.SessionId.ToArray(), request, user, SshSignatureAlgorithm.Ed25519));

        if (namesCertificate)
        {
            await handler.ReceiveAsync(SshMessage.UserAuthSuccess);
            await run.EndAsync();
        }
        else
        {
            await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Peer.Completion.WaitAsync(Token));
        }
    }

    private static (SshPrivateKey Key, SshSignatureAlgorithm Algorithm) KeyOf(string name) =>
        name switch
        {
            "ssh-ed25519-cert-v01@openssh.com" => (PeerKeys.Ed25519Host, SshSignatureAlgorithm.Ed25519),
            "ecdsa-sha2-nistp256-cert-v01@openssh.com" => (PeerKeys.EcdsaP256Host, SshSignatureAlgorithm.EcdsaNistP256),
            "ecdsa-sha2-nistp384-cert-v01@openssh.com" => (PeerKeys.EcdsaP384Host, SshSignatureAlgorithm.EcdsaNistP384),
            "ecdsa-sha2-nistp521-cert-v01@openssh.com" => (PeerKeys.EcdsaP521Host, SshSignatureAlgorithm.EcdsaNistP521),
            "rsa-sha2-512-cert-v01@openssh.com" => (PeerKeys.RsaHost, SshSignatureAlgorithm.RsaSha512),
            "rsa-sha2-256-cert-v01@openssh.com" => (PeerKeys.RsaHost, SshSignatureAlgorithm.RsaSha256),
            "sk-ssh-ed25519-cert-v01@openssh.com" => (
                SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519),
                SshSignatureAlgorithm.SecurityKeyEd25519
            ),
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com" => (
                SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256),
                SshSignatureAlgorithm.SecurityKeyEcdsaNistP256
            ),
            _ => throw new ArgumentException($"There is no key for '{name}'.", nameof(name)),
        };

    // For the host that TransportRun connects to.
    private static SshCertificate HostCertificate(SshPrivateKey key, string keyId = "a host") =>
        new CertificateBuilder(key.PublicKey, Authority)
        {
            Role = 2,
            KeyId = keyId,
            Principals = [TransportRun.Endpoint.Host],
        }.Certificate();

    private static byte[] LastBitOfSignatureFlipped(string name, byte[] content) =>
        name == "signature" ? [.. content[..^1], (byte)(content[^1] ^ 1)] : content;

    // The fields of a request with a key or a certificate, up to the signature.
    private static Action<WireBuffer> Shown(
        string algorithm,
        ReadOnlyMemory<byte> blob,
        bool isSigned,
        ReadOnlyMemory<byte>? hostKey = null
    ) =>
        w =>
        {
            w.WriteBoolean(isSigned);
            w.WriteText(algorithm);
            w.WriteString(blob.Span);
            if (hostKey is { } bound)
            {
                w.WriteString(bound.Span);
            }
        };

    // The request with its signature, which covers the session id in front of it (RFC 4252 section 7).
    private static byte[] Signed(byte[] sessionId, byte[] request, SshPrivateKey key, SshSignatureAlgorithm algorithm) =>
        [.. request, .. Field(key.Sign(algorithm, [.. Field(sessionId), .. request]))];

    private static byte[] WouldDo(string algorithm, ReadOnlyMemory<byte> blob) =>
        Say(
            60,
            w =>
            {
                w.WriteText(algorithm);
                w.WriteString(blob.Span);
            }
        );

    private static byte[] Refusal(string methods, bool isPartial) =>
        Say(
            51,
            w =>
            {
                w.WriteText(methods);
                w.WriteBoolean(isPartial);
            }
        );

    private SshServerPeerOptions Server(IReadOnlyList<SshPrivateKey> keys, IReadOnlyList<SshCertificate> certificates) =>
        new()
        {
            Time = _clock,
            HostKeys = keys,
            HostCertificates = certificates,
        };

    // Asks for a certificate and takes no host without one that counts.
    private TransportVerifier TrustingAuthority() =>
        new()
        {
            KeyTypes = static _ => ValueTask.FromResult(SshCertificate.KeyTypes),
            Judge = (context, _) =>
                ValueTask.FromResult(
                    context.CheckCertificate([Authority.PublicKey], _clock.GetUtcNow()) == HostCertificateProblem.None
                        ? HostKeyDecision.AcceptCertificate
                        : HostKeyDecision.Reject
                ),
        };
}
