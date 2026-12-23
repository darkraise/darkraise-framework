using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh.Keys;

public sealed class HostKeyContractTests
{
    private static readonly RemoteEndpoint Endpoint = new("example.org", 22);
    private static readonly SshPublicKey Key = SshPublicKey.Parse(OpenSshKey.Ed25519.Line);

    // A verifier of an application that knows one key and says nothing about the types it holds.
    private sealed class PinnedKeyVerifier(SshPublicKey pinned) : IHostKeyVerifier
    {
        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(context.Key.Equals(pinned) ? HostKeyDecision.Accept : HostKeyDecision.Reject);
    }

    [Fact]
    public async Task A_verifier_needs_to_judge_a_key_and_nothing_else()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var verifier = new PinnedKeyVerifier(Key);
        SshPublicKey other = SshPublicKey.Parse(OpenSshKey.Rsa.Line);

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(new HostKeyContext(Endpoint, Key), token));
        Assert.Equal(HostKeyDecision.Reject, await verifier.VerifyAsync(new HostKeyContext(Endpoint, other), token));
        Assert.Empty(await ((IHostKeyVerifier)verifier).GetKnownKeyTypesAsync(Endpoint, token));
    }

    // A value nobody set must not let a connection through.
    [Fact]
    public void The_first_value_of_each_answer_is_the_harmless_one()
    {
        Assert.Equal(HostKeyDecision.Reject, default(HostKeyDecision));
        Assert.Equal(HostKeyStatus.Unknown, default(HostKeyStatus));
    }

    [Fact]
    public void A_context_holds_an_endpoint_and_a_key()
    {
        var context = new HostKeyContext(Endpoint, Key);

        Assert.Same(Endpoint, context.Endpoint);
        Assert.Same(Key, context.Key);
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

    [Fact]
    public void A_refused_host_key_says_which_key_of_which_host_and_what_was_known()
    {
        var context = new HostKeyContext(Endpoint, Key);
        var cause = new InvalidOperationException("the file");

        var bare = new SshHostKeyException("m", context);
        Assert.Equal("m", bare.Message);
        Assert.Same(context, bare.Context);
        Assert.Null(bare.Status);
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
