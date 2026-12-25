using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Authentication;
using Darkraise.Tests.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote.Ssh;

// Whole connects with certificates of hosts and users, and with security keys, against the scripted server. Two of them are the
// samples of the README's sections about these.
public sealed class SshConnectionCertificateTests
{
    private const int Limit = 60_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SshPrivateKey Authority => PeerKeys.OtherEd25519Host;

    // The sample of the README's section "Certificates": the body between the two markers, line for line. The certificate of the
    // second row has run out, which is when somebody has to be asked.
    [Theory(Timeout = Limit)]
    [InlineData(ulong.MaxValue)]
    [InlineData(1_000UL)]
    public async Task The_sample_of_the_readme_trusts_an_authority_and_shows_a_certificate(ulong validBefore)
    {
        CancellationToken cancellationToken = Token;
        bool isValid = validBefore == ulong.MaxValue;
        var questions = new List<string>();
        using var folder = new KnownHostsFolder();
        folder.Write($"@cert-authority *.test {Authority.PublicKey}\n");
        string knownHosts = folder.FilePath;
        string keyFile = folder.PathOf("id_ed25519");
        await File.WriteAllTextAsync(keyFile, PeerKeys.Ed25519UserFile, cancellationToken);
        string line = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, Authority).Line();
        await File.WriteAllTextAsync($"{keyFile}-cert.pub", line, cancellationToken);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                HostCertificates = [CertifyHost(validBefore)],
                UserKeys = [],
                UserAuthorities = [Authority.PublicKey],
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);

        // README:certificates
        // One line of the file stands for all hosts that the authority has certified, also for those that come later:
        // @cert-authority *.example.com ssh-ed25519 AAAA...
        var verifier = new KnownHostsVerifier(new KnownHostsFile(knownHosts), AskAboutKeyAsync) { ReadOnlyFiles = [] };
        options.HostKeyVerifier = verifier;

        // The user's certificate stands beside the key file, in id_ed25519-cert.pub, and is offered in front of the key.
        options.Authentication = [new SshPublicKeyAuthentication([keyFile])];
        await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);

        // Null when the user has accepted the key of the host instead.
        SshCertificate? shown = connection.Info.HostCertificate;

        async ValueTask<HostKeyAnswer> AskAboutKeyAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
        {
            if (prompt.Status == HostKeyStatus.Changed)
            {
                return HostKeyAnswer.Reject;
            }

            string question = $"{prompt.Context.Endpoint} is new. Is this its key? {prompt.Context.Fingerprint}";
            if (prompt.CertificateProblem is { } problem)
            {
                // An authority of the file covers this host, so a certificate should have answered the question. Somebody who
                // only pretends to be the host has none either.
                question = $"It has no valid certificate ({problem}), and it should have one. {question}";
            }

            bool isRight = await AskUserAsync(question, cancellationToken);
            return isRight ? HostKeyAnswer.AcceptOnce : HostKeyAnswer.Reject;
        }
        // README:end

        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, connection.Info.HostKey);
        SshAuthenticationAttempt attempt = Assert.Single(connection.Info.AuthenticationAttempts);
        Assert.Equal("test", attempt.CertificateId);
        if (isValid)
        {
            Assert.Empty(questions);
            Assert.Equal("the host", shown?.KeyId);
        }
        else
        {
            Assert.Contains("(Expired)", Assert.Single(questions), StringComparison.Ordinal);
            Assert.Null(shown);
        }

        Task<bool> AskUserAsync(string text, CancellationToken cancellationToken)
        {
            questions.Add(text);
            return Task.FromResult(true);
        }
    }

    // The sample of the README's section "Security keys". The key is touched because of the message, so the login would wait for
    // ever if that came later.
    [Fact(Timeout = Limit)]
    public async Task The_sample_of_the_readme_asks_for_the_touch_of_a_security_key()
    {
        CancellationToken cancellationToken = Token;
        var touched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? message = null;
        var agent = new ScriptedAgent(LoginKeys.SkEd25519) { SignsAfter = touched.Task };
        await using var peer = new SshServerPeer(new SshServerPeerOptions { UserKeys = [LoginKeys.SkEd25519.PublicKey] });
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);

        // README:security-keys
        // The agent holds the key. `agent` is SshAgentConnector.Default in most applications.
        options.Authentication = [new SshAgentAuthentication(agent) { SecurityKeyWait = wait => _ = ShowAsync(wait) }];
        await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);

        // The login goes on when this waits for the first time. The wait is over in every case: the key was touched, its owner
        // has declined, or the server has lost its patience.
        async Task ShowAsync(SshSecurityKeyWait wait)
        {
            ShowMessage($"Touch your security key to log in to {wait.Endpoint.Host}.");
            await wait.Completion;
            HideMessage();
        }
        // README:end

        await hidden.Task.WaitAsync(cancellationToken);
        Assert.Equal("Touch your security key to log in to peer.test.", message);
        SshAuthenticationAttempt attempt = Assert.Single(connection.Info.AuthenticationAttempts);
        Assert.Equal(LoginKeys.SkEd25519.PublicKey.Fingerprint, attempt.KeyFingerprint);

        void ShowMessage(string text)
        {
            message = text;
            touched.SetResult();
        }

        void HideMessage() => hidden.SetResult();
    }

    // The host has shown a certificate in both rows, and what the verifier relied on decides whether the connection says so.
    [Theory(Timeout = Limit)]
    [InlineData(HostKeyDecision.Accept)]
    [InlineData(HostKeyDecision.AcceptCertificate)]
    public async Task The_connection_names_the_certificate_that_vouched_for_the_host(HostKeyDecision decision)
    {
        SshCertificate certificate = CertifyHost();
        var verifier = new CertificateVerifier(decision);
        await using var peer = new SshServerPeer(new SshServerPeerOptions { HostCertificates = [certificate] });
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.HostKeyVerifier = verifier;

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal(certificate.Blob.ToArray(), verifier.Asked?.Certificate?.Blob.ToArray());
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, connection.Info.HostKey);
        Assert.Equal(SshSignatureAlgorithm.Ed25519, connection.Info.HostKeyAlgorithm);
        Assert.Same(
            decision == HostKeyDecision.AcceptCertificate ? verifier.Asked?.Certificate : null,
            connection.Info.HostCertificate
        );
    }

    // Both lists may be empty by themselves, and only a connect sees that they are both. The route was never asked for anything.
    [Fact(Timeout = Limit)]
    public async Task A_policy_without_an_algorithm_for_the_host_is_refused_before_anything_is_opened()
    {
        SshAlgorithms[] policies =
        [
            SshAlgorithms.Modern with
            {
                HostKeys = [],
            },
            SshAlgorithms.Modern with
            {
                HostKeys = [],
                HostCertificates = [],
            },
        ];
        var route = new RecordingRoute((_, _) => throw new InvalidOperationException("The route was opened."));
        foreach (SshAlgorithms policy in policies)
        {
            SshConnectionOptions options = SshFace.OptionsFor(route);
            options.Algorithms = policy;

            ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
                SshConnection.ConnectAsync(options, Token)
            );

            Assert.StartsWith(
                "Algorithms is a policy without an algorithm for the host's key;",
                error.Message,
                StringComparison.Ordinal
            );
        }

        Assert.Null(route.Request);
    }

    // One list is enough, whichever it is: a user who trusts an authority alone wants no bare key.
    [Fact(Timeout = Limit)]
    public async Task A_policy_with_certificates_alone_connects()
    {
        SshCertificate certificate = CertifyHost();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { HostCertificates = [certificate] });
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.HostKeyVerifier = new CertificateVerifier(HostKeyDecision.AcceptCertificate);
        options.Algorithms = SshAlgorithms.Modern with { HostKeys = [], HostCertificates = [SshSignatureAlgorithm.Ed25519] };

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal("the host", connection.Info.HostCertificate?.KeyId);
    }

    // What the host has shown, a key or a certificate, is what the agent is told and what the signed request names. The scripted
    // server ends the connection when that names anything else, and an agent refuses a binding whose signature does not hold.
    [Theory(Timeout = Limit)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task The_login_names_the_host_that_was_proved(bool hasCertificate, bool announcesHostBound)
    {
        SshCertificate certificate = CertifyHost();
        SshPrivateKey user = PeerKeys.Ed25519User;
        var agent = new ScriptedAgent(user) { Certificates = [new CertificateBuilder(user.PublicKey, Authority).Certificate()] };
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                HostCertificates = [certificate],
                AnnouncesHostBound = announcesHostBound,
                UserKeys = [],
                UserAuthorities = [Authority.PublicKey],
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.HostKeyVerifier = hasCertificate
            ? new CertificateVerifier(HostKeyDecision.AcceptCertificate)
            : new StubVerifier();
        options.Authentication = [new SshAgentAuthentication(agent)];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal(hasCertificate, connection.Info.HostCertificate is not null);
        var said = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            said.Add(new LoginMessage(await peer.ReceivedAsync(SshMessage.UserAuthRequest, Token)).ToString());
        }

        const string Key = "ed25519-cert ssh-ed25519-cert-v01@openssh.com";
        string form = announcesHostBound ? "host-bound " : "";
        Assert.Equal(["none", $"query {Key}", $"{form}sign {Key}"], said);
        Assert.Equal((byte[])[27, 11, 13], agent.Requests.Select(static request => request[0]));
        ReadOnlyMemory<byte> host = hasCertificate ? certificate.Blob : PeerKeys.Ed25519Host.PublicKey.Blob;
        AssertBinding(agent.Requests[0], host.ToArray());

        static void AssertBinding(byte[] request, byte[] host)
        {
            var reader = new WireReader(request, "the binding");
            Assert.Equal(27, reader.ReadByte());
            Assert.Equal("session-bind@openssh.com", reader.ReadText());
            Assert.Equal(host, reader.ReadString().ToArray());
            byte[] sessionId = reader.ReadString().ToArray();
            byte[] signature = reader.ReadString().ToArray();
            Assert.Equal(0, reader.ReadByte());
            Assert.True(reader.End);
            bool holds = PeerKeys.Ed25519Host.PublicKey.Verify(SshSignatureAlgorithm.Ed25519, sessionId, signature);
            Assert.True(holds, "the signature does not hold");
        }
    }

    // The scripted server checks the signatures by itself, in both forms of the request.
    [Theory(Timeout = Limit)]
    [InlineData("ed25519", false)]
    [InlineData("ed25519", true)]
    [InlineData("p256", false)]
    [InlineData("p256", true)]
    [InlineData("rsa", false)]
    [InlineData("rsa", true)]
    [InlineData("sk-ed25519", false)]
    [InlineData("sk-ed25519", true)]
    [InlineData("sk-p256", false)]
    [InlineData("sk-p256", true)]
    public async Task An_agent_logs_in_with_every_kind_of_key(string name, bool isCertificate)
    {
        SshPrivateKey key = name switch
        {
            "ed25519" => LoginKeys.Ed25519,
            "p256" => LoginKeys.P256,
            "rsa" => LoginKeys.Rsa,
            "sk-ed25519" => LoginKeys.SkEd25519,
            _ => LoginKeys.SkP256,
        };
        SshCertificate certificate = new CertificateBuilder(key.PublicKey, Authority).Certificate();
        var agent = new ScriptedAgent(key) { Certificates = isCertificate ? [certificate] : [] };
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                AnnouncesHostBound = isCertificate,
                UserKeys = isCertificate ? [] : [key.PublicKey],
                UserAuthorities = [Authority.PublicKey],
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Authentication = [new SshAgentAuthentication(agent)];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        SshAuthenticationAttempt attempt = Assert.Single(connection.Info.AuthenticationAttempts);
        Assert.Equal(SshAuthenticationOutcome.Accepted, attempt.Outcome);
        Assert.Equal(key.PublicKey.Fingerprint, attempt.KeyFingerprint);
        Assert.Equal(isCertificate ? "test" : null, attempt.CertificateId);
    }

    // The server's clock decides, and the key is still good for a server that knows it.
    [Fact(Timeout = Limit)]
    public async Task A_certificate_that_the_server_refuses_leaves_the_key_its_turn()
    {
        SshCertificate certificate = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, Authority)
        {
            ValidBefore = 1_000,
        }.Certificate();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { UserAuthorities = [Authority.PublicKey] });
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Authentication = [new SshPublicKeyAuthentication(PeerKeys.Ed25519User) { Certificates = [certificate] }];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal(
            ["test Refused", " Accepted"],
            connection.Info.AuthenticationAttempts.Select(attempt => $"{attempt.CertificateId} {attempt.Outcome}")
        );
    }

    private static SshCertificate CertifyHost(ulong validBefore = ulong.MaxValue) =>
        new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, Authority)
        {
            Role = 2,
            KeyId = "the host",
            Principals = [SshFace.Host],
            ValidBefore = validBefore,
        }.Certificate();

    // Asks the host for a certificate, and answers what the test says.
    private sealed class CertificateVerifier(HostKeyDecision decision) : IHostKeyVerifier
    {
        public HostKeyContext? Asked { get; private set; }

        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken)
        {
            Asked = context;
            return ValueTask.FromResult(decision);
        }

        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(SshCertificate.KeyTypes);
    }
}
