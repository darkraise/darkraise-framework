using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Servers;

// The options that every test against an announced server starts from.
public sealed class ConnectOptionsTests
{
    private static readonly RemoteServer Server = new(
        "openssh-10.6",
        "openssh",
        "10.6p2",
        new RemoteEndpoint("127.0.0.1", 49180),
        "darkraise",
        "throwaway",
        "/k/client_ed25519",
        [PeerKeys.Ed25519Host.PublicKey.ToString(), PeerKeys.EcdsaP256Host.PublicKey.ToString()]
    );

    // A test changes what it gets, which the next one must not see.
    [Fact]
    public void Each_call_gives_the_caller_options_of_its_own()
    {
        SshConnectionOptions options = Server.ConnectOptions();

        Assert.Equal("127.0.0.1", options.Host);
        Assert.Equal(49180, options.Port);
        Assert.Equal("darkraise", options.UserName);
        Assert.Equal("publickey", Assert.Single(options.Authentication).Name);
        Assert.NotSame(options, Server.ConnectOptions());
    }

    // A verifier that took any key would let every behaviour test pass against a wrong host.
    [Fact]
    public async Task Only_an_announced_host_key_is_accepted()
    {
        IHostKeyVerifier verifier = Server.ConnectOptions().HostKeyVerifier!;

        Assert.Equal(HostKeyDecision.Accept, await DecideAsync(PeerKeys.Ed25519Host));
        Assert.Equal(HostKeyDecision.Accept, await DecideAsync(PeerKeys.EcdsaP256Host));
        Assert.Equal(HostKeyDecision.Reject, await DecideAsync(PeerKeys.OtherEd25519Host));

        async Task<HostKeyDecision> DecideAsync(SshPrivateKey key) =>
            await verifier.VerifyAsync(new HostKeyContext(Server.Endpoint, key.PublicKey), TestContext.Current.CancellationToken);
    }
}
