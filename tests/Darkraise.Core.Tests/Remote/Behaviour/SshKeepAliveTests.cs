using Darkraise.Logging;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// A connection on which nothing happens.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshKeepAliveTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The question of the module means nothing to a server, which has to say so, and that is the sign of life. Two intervals in a
    // row without one would end this connection.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_answers_the_keep_alive(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        var answers = new MatchingLines(
            LogLevel.Trace,
            $"Received from {announced.Endpoint}: message {SshMessage.RequestFailure} "
        );
        var clock = new ManualClock();
        SshConnectionOptions options = announced.ConnectOptions();
        options.Time = clock;
        options.KeepAliveInterval = Interval;
        options.KeepAliveMaxUnanswered = 1;
        options.Logger = answers;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        // The receive loop starts the first interval behind the login. When it has brought an answer to this, it has done so.
        Assert.Equal("there", await connection.AskAsync("printf there"));
        for (int i = 0; i < 5; i++)
        {
            clock.Advance(Interval);
            await answers.NextAsync();
        }

        Assert.Equal("still there", await connection.AskAsync("printf 'still there'"));
    }
}
