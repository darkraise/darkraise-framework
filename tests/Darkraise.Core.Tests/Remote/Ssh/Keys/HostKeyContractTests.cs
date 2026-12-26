using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Keys;

public sealed class HostKeyContractTests
{
    private static readonly RemoteEndpoint Endpoint = new("example.org", 22);
    private static readonly SshPublicKey Key = SshPublicKey.Parse(OpenSshKey.Ed25519.Line);

    // A verifier of an application that knows one key and names no type.
    private sealed class PinnedKeyVerifier(SshPublicKey pinned) : IHostKeyVerifier
    {
        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(context.Key.Equals(pinned) ? HostKeyDecision.Accept : HostKeyDecision.Reject);

        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IReadOnlyList<string>>([]);
    }

    // Accepts every key, and says which types it knows.
    private sealed class NamingVerifier(IReadOnlyList<string> known) : IHostKeyVerifier
    {
        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(HostKeyDecision.Accept);

        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(known);
    }

    [Fact]
    public async Task A_verifier_may_judge_a_key_and_name_no_type()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var verifier = new PinnedKeyVerifier(Key);
        SshPublicKey other = SshPublicKey.Parse(OpenSshKey.Rsa.Line);

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(new HostKeyContext(Endpoint, Key), token));
        Assert.Equal(HostKeyDecision.Reject, await verifier.VerifyAsync(new HostKeyContext(Endpoint, other), token));
        Assert.Empty(await verifier.GetKnownKeyTypesAsync(Endpoint, token));
    }

    // A host with two keys shows the one whose type the verifier names, and the first of the client's own order without a name.
    [Fact(Timeout = 60_000)]
    public async Task A_host_shows_the_key_of_the_type_that_the_verifier_knows()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        SshPublicKey first = PeerKeys.Ed25519Host.PublicKey;
        SshPublicKey second = PeerKeys.EcdsaP256Host.PublicKey;
        foreach ((string[] known, SshPublicKey shown) in ((string[], SshPublicKey)[])[([], first), ([second.KeyType], second)])
        {
            await using var peer = new SshServerPeer(
                new SshServerPeerOptions { HostKeys = [PeerKeys.Ed25519Host, PeerKeys.EcdsaP256Host] }
            );
            SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
            options.HostKeyVerifier = new NamingVerifier(known);
            await using SshConnection connection = await SshConnection.ConnectAsync(options, token);
            Assert.Equal(shown, connection.Info.HostKey);
        }
    }

    // A value nobody set must not let a connection through.
    [Fact]
    public void The_first_value_of_each_answer_is_the_harmless_one()
    {
        Assert.Equal(HostKeyDecision.Reject, default(HostKeyDecision));
        Assert.Equal(HostKeyStatus.Unknown, default(HostKeyStatus));

        // The answers as they were compiled into an application keep their meaning.
        HostKeyDecision[] decisions = [HostKeyDecision.Reject, HostKeyDecision.Accept, HostKeyDecision.AcceptCertificate];
        Assert.Equal(decisions, Enum.GetValues<HostKeyDecision>());
        Assert.Equal([0, 1, 2], decisions.Select(decision => (int)decision));
    }

    [Fact]
    public void A_context_holds_an_endpoint_and_a_key()
    {
        var context = new HostKeyContext(Endpoint, Key);

        Assert.Same(Endpoint, context.Endpoint);
        Assert.Same(Key, context.Key);
        Assert.Null(context.Certificate);
        // Who makes a context need not know it.
        Assert.Null(context.HostKeyAlgorithm);
        Assert.Equal(OpenSshKey.Ed25519.Fingerprint, context.Fingerprint);
        Assert.Equal(context, new HostKeyContext(new RemoteEndpoint("example.org", 22), SshPublicKey.FromBlob(Key.Blob.Span)));

        Assert.Equal("Endpoint", Assert.Throws<ArgumentNullException>(() => new HostKeyContext(null!, Key)).ParamName);
        Assert.Equal("Key", Assert.Throws<ArgumentNullException>(() => new HostKeyContext(Endpoint, null!)).ParamName);
    }

    [Fact]
    public void A_context_for_an_alias_keeps_the_key()
    {
        var context = new HostKeyContext(Endpoint, Key);
        var alias = new RemoteEndpoint("alias.example.org", 2222);

        HostKeyContext aliased = context with { Endpoint = alias };
        Assert.Same(alias, aliased.Endpoint);
        Assert.Same(Key, aliased.Key);
        Assert.Same(Endpoint, context.Endpoint);

        Assert.Equal("Endpoint", Assert.Throws<ArgumentNullException>(() => context with { Endpoint = null! }).ParamName);
        Assert.Equal("Key", Assert.Throws<ArgumentNullException>(() => context with { Key = null! }).ParamName);
    }

    // What the connection asks of a certificate goes with it, or a verifier that asks another one would let more through.
    [Fact]
    public void A_context_for_an_alias_keeps_the_certificate_and_what_the_connection_asks_of_it()
    {
        SshCertificate certificate = new CertificateBuilder(Key, PeerKeys.RsaHost)
        {
            Role = 2,
            Principals = ["alias.example.org"],
        }.Certificate();
        SshPublicKey[] authorities = [PeerKeys.RsaHost.PublicKey];
        var context = new HostKeyContext(Endpoint, Key)
        {
            Certificate = certificate,
            HostKeyAlgorithm = SshSignatureAlgorithm.RsaSha1,
            AuthoritySignatures = [SshSignatureAlgorithm.Ed25519],
            MinimumRsaKeySize = 3_072,
            AllowsBareKey = false,
        };

        HostKeyContext aliased = context with { Endpoint = new RemoteEndpoint("alias.example.org", 22) };
        Assert.Same(certificate, aliased.Certificate);
        Assert.Equal(SshSignatureAlgorithm.RsaSha1, aliased.HostKeyAlgorithm);
        Assert.Same(context.AuthoritySignatures, aliased.AuthoritySignatures);
        Assert.Equal((3_072, false), (aliased.MinimumRsaKeySize, aliased.AllowsBareKey));
        Assert.Equal(HostCertificateProblem.AlgorithmNotAllowed, aliased.CheckCertificate(authorities, DateTimeOffset.UnixEpoch));

        // Without all that the alias is what the certificate names, and the host is not.
        var free = new HostKeyContext(aliased.Endpoint, Key) { Certificate = certificate };
        Assert.Equal(HostCertificateProblem.None, free.CheckCertificate(authorities, DateTimeOffset.UnixEpoch));
        Assert.Equal(
            HostCertificateProblem.WrongHost,
            (free with { Endpoint = Endpoint }).CheckCertificate(authorities, DateTimeOffset.UnixEpoch)
        );
    }

    [Fact]
    public void A_context_that_an_application_makes_asks_what_a_connection_does_by_itself()
    {
        var context = new HostKeyContext(Endpoint, Key);
        Assert.Equal(SshSignatureAlgorithms.ForCertificates, context.AuthoritySignatures);
        Assert.Equal((2_048, true), (context.MinimumRsaKeySize, context.AllowsBareKey));
    }

    [Fact]
    public void A_refused_host_key_says_which_key_of_which_host_and_what_was_known()
    {
        var context = new HostKeyContext(Endpoint, Key);
        var cause = new InvalidOperationException("the file");

        var bare = new SshHostKeyException("m", context);
        Assert.Equal("m", bare.Message);
        Assert.Same(context, bare.Context);
        Assert.Null(bare.Status);
        Assert.Empty(bare.KnownKeys);
        Assert.False(bare.IsDuringConnection);
        Assert.Null(bare.InnerException);

        var full = new SshHostKeyException("m", context, HostKeyStatus.Revoked, cause);
        Assert.Equal(HostKeyStatus.Revoked, full.Status);
        Assert.Same(cause, full.InnerException);

        // Who catches the root's exception gets the endpoint and learns that another try is pointless.
        RemoteHostKeyException caught = Assert.IsAssignableFrom<RemoteHostKeyException>(full);
        Assert.Same(Endpoint, caught.Endpoint);
        Assert.False(caught.IsTransient);
    }

    [Fact]
    public void A_key_that_could_not_be_read_says_why()
    {
        var cause = new FormatException("inner");
        var error = new SshKeyException("m", SshKeyError.TooLarge, cause);

        Assert.Equal("m", error.Message);
        Assert.Equal(SshKeyError.TooLarge, error.Reason);
        Assert.Same(cause, error.InnerException);
        RemoteException caught = Assert.IsAssignableFrom<RemoteException>(error);
        Assert.False(caught.IsTransient);
        Assert.Null(caught.Endpoint);

        // What the reader of the bytes said is kept, and it is about the key.
        SshKeyException malformed = Assert.Throws<SshKeyException>(() => SshPublicKey.FromBlob([0, 0, 0, 1]));
        Assert.Equal(SshKeyError.Malformed, malformed.Reason);
        Assert.StartsWith("The public key", malformed.Message, StringComparison.Ordinal);
        Assert.IsType<RemoteProtocolException>(malformed.InnerException);
    }
}
