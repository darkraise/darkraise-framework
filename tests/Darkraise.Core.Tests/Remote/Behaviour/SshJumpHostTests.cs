using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// A host behind another one. Every announced server is also the way to itself, because it reaches its own port.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshJumpHostTests
{
    private const int ClosedPort = 1;

    // The server as it sees itself.
    private static readonly RemoteEndpoint Itself = new("127.0.0.1", 22);
    private static readonly RemoteEndpoint ItselfByName = new("localhost", 22);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The key of each host is checked, in the order in which they are reached. The last one takes the one before it for its
    // client.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_host_is_reached_over_two_others(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        var verifier = new AskedVerifier(announced.ConnectOptions().HostKeyVerifier);
        SshConnectionOptions first = announced.ConnectOptions();
        first.HostKeyVerifier = verifier;
        SshConnectionOptions second = Behind(first, announced, ItselfByName);
        SshConnectionOptions last = Behind(second, announced, Itself);

        await using SshConnection connection = await SshConnection.ConnectAsync(last, Token);

        RemoteEndpoint[] hosts = [announced.Endpoint, ItselfByName, Itself];
        Assert.Equal<RemoteEndpoint>(hosts, verifier.Asked);
        Assert.Equal(Itself, connection.Endpoint);
        Assert.Contains(connection.Info.HostKey.ToString(), announced.HostKeys);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
        Assert.StartsWith("127.0.0.1 ", await connection.AskAsync("echo \"$SSH_CONNECTION\""), StringComparison.Ordinal);
    }

    // One connection to the jump host carries what goes through it, and is there afterwards.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_connection_that_is_there_leads_to_a_host_and_says_what_it_does_not_reach(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection jumpHost = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        SshConnectionOptions options = (announced with { Endpoint = Itself }).ConnectOptions();
        options.Route = new SshJumpRoute(jumpHost);
        await using (SshConnection connection = await SshConnection.ConnectAsync(options, Token))
        {
            Assert.Equal(announced.User, await connection.AskAsync("whoami"));
        }

        options.Port = ClosedPort;
        RemoteConnectionException failed = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        Assert.Equal(new RemoteEndpoint(Itself.Host, ClosedPort), failed.Endpoint);
        SshChannelException refused = Assert.IsType<SshChannelException>(failed.InnerException);
        Assert.Equal(SshChannelOpenFailure.ConnectFailed, refused.Reason);
        Assert.Equal(announced.User, await jumpHost.AskAsync("whoami"));
    }

    // The options for the server under another address, through a jump host whose verifier it shares.
    private static SshConnectionOptions Behind(SshConnectionOptions jumpHost, RemoteServer announced, RemoteEndpoint address)
    {
        SshConnectionOptions options = (announced with { Endpoint = address }).ConnectOptions();
        options.HostKeyVerifier = jumpHost.HostKeyVerifier;
        options.Route = new SshJumpRoute(jumpHost);
        return options;
    }

    // Keeps whose key it was asked about, and leaves the answer to another one.
    private sealed class AskedVerifier(IHostKeyVerifier verifier) : IHostKeyVerifier
    {
        private readonly ConcurrentQueue<RemoteEndpoint> _asked = new();

        public IReadOnlyList<RemoteEndpoint> Asked => [.. _asked];

        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken)
        {
            _asked.Enqueue(context.Endpoint);
            return verifier.VerifyAsync(context, cancellationToken);
        }

        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => verifier.GetKnownKeyTypesAsync(endpoint, cancellationToken);
    }
}
