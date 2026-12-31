using System.Text;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// LocalForward, RemoteForward and DynamicForward: who may use a forward, and where it leads.
public sealed class SshHostResolverForwardsTests : IDisposable
{
    private readonly ConfigurationFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_forward_listens_where_its_line_and_GatewayPorts_say()
    {
        (string Line, string Closed, string Open)[] rows =
        [
            // Without an address the option decides, but for the listeners of the server.
            ("LocalForward 8080 db:80", "Local localhost:8080 to db:80", "Local *:8080 to db:80"),
            ("DynamicForward 1080", "Dynamic localhost:1080", "Dynamic *:1080"),
            ("RemoteForward 8080 db:80", "Remote localhost:8080 to db:80", "Remote localhost:8080 to db:80"),
            ("RemoteForward 0 db:80", "Remote localhost:0 to db:80", "Remote localhost:0 to db:80"),
            // With one it does not.
            ("LocalForward localhost:8080 db:80", "Local localhost:8080 to db:80", "Local localhost:8080 to db:80"),
            ("LocalForward 10.1.2.3:8080 db:80", "Local 10.1.2.3:8080 to db:80", "Local 10.1.2.3:8080 to db:80"),
            (
                "LocalForward [::1]:8080 [2001:db8::1]:80",
                "Local [::1]:8080 to [2001:db8::1]:80",
                "Local [::1]:8080 to [2001:db8::1]:80"
            ),
            // An address that is given and empty, and `*`, are every address.
            ("LocalForward :8080 db:80", "Local *:8080 to db:80", "Local *:8080 to db:80"),
            ("LocalForward *:8080 db:80", "Local *:8080 to db:80", "Local *:8080 to db:80"),
            ("DynamicForward *:1080", "Dynamic *:1080", "Dynamic *:1080"),
            ("DynamicForward :1080", "Dynamic *:1080", "Dynamic *:1080"),
            ("RemoteForward :8080 db:80", "Remote *:8080 to db:80", "Remote *:8080 to db:80"),
            ("RemoteForward *:8080 db:80", "Remote *:8080 to db:80", "Remote *:8080 to db:80"),
            // A `/` makes a path of it.
            ("LocalForward /run/here /run/there", "Local /run/here to /run/there", "Local /run/here to /run/there"),
            ("LocalForward 8080 /run/there", "Local localhost:8080 to /run/there", "Local *:8080 to /run/there"),
            ("RemoteForward /run/there db:80", "Remote /run/there to db:80", "Remote /run/there to db:80"),
        ];
        List<string> wrong = [];
        foreach ((string line, string closed, string open) in rows)
        {
            string byDefault = Describe(await new FakeMachine(line).ResolveAsync());
            string whenClosed = Describe(await new FakeMachine($"{line}\nGatewayPorts no").ResolveAsync());
            string whenOpen = Describe(await new FakeMachine($"{line}\nGatewayPorts yes").ResolveAsync());
            if (byDefault != closed || whenClosed != closed || whenOpen != open)
            {
                wrong.Add($"{line}: {byDefault}, {whenClosed}, {whenOpen}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task All_forwards_are_there_in_the_order_of_their_lines()
    {
        var machine = new FakeMachine(
            """
            DynamicForward 1080
            Host web
              RemoteForward 9000 localhost:9000
              LocalForward 8080 localhost:80
              LocalForward 8080 localhost:80
            Host *
              LocalForward 5432 db:5432
            """
        );

        Assert.Equal(
            "Dynamic localhost:1080, Remote localhost:9000 to localhost:9000, Local localhost:8080 to localhost:80, "
                + "Local localhost:5432 to db:5432",
            Describe(await machine.ResolveAsync())
        );
    }

    [Fact]
    public async Task ClearAllForwardings_leaves_none_and_reports_none()
    {
        var machine = new FakeMachine("LocalForward 8080 db:80\nRemoteForward 1080\nClearAllForwardings yes\n");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Empty(host.Forwards);
        Assert.Empty(host.NotApplied);
    }

    // The programs on the server would reach every host that this machine reaches.
    [Fact]
    public async Task A_RemoteForward_without_a_target_is_reported_and_stops_nothing()
    {
        SshResolvedHost host = await new FakeMachine("RemoteForward 1080\nLocalForward 8080 db:80\n").ResolveAsync();

        Assert.Equal("Local localhost:8080 to db:80", Describe(host));
        Assert.Equal(["web RemoteForward 1080"], ShowLines(host.NotApplied));
    }

    [Fact]
    public async Task Only_the_file_of_a_socket_on_this_side_is_replaced()
    {
        const string Lines =
            "LocalForward /run/here db:80\nRemoteForward /run/there db:80\n"
            + "LocalForward 8080 /run/there\nDynamicForward /run/socks\n";

        SshResolvedHost kept = await new FakeMachine(Lines).ResolveAsync();
        SshResolvedHost replaced = await new FakeMachine($"{Lines}StreamLocalBindUnlink yes\n").ResolveAsync();

        Assert.DoesNotContain(kept.Forwards, static one => one.ReplaceSocketFile);
        Assert.Equal([true, false, false, true], replaced.Forwards.Select(static one => one.ReplaceSocketFile).ToArray());
    }

    // An empty address or `*` would ask the server to listen for everybody who reaches it (RFC 4254 section 7.1).
    [Fact(Timeout = 60_000)]
    public async Task The_server_is_asked_to_listen_for_its_own_programs_whatever_GatewayPorts_says()
    {
        var asked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                GlobalRequest = (name, body) =>
                {
                    if (name == "tcpip-forward")
                    {
                        // A string has its length in four bytes in front, and the port behind it is four bytes too.
                        asked.TrySetResult(Encoding.ASCII.GetString(body.Span[4..^4]));
                    }

                    return ReadOnlyMemory<byte>.Empty;
                },
            }
        );
        _folder.Write($"{NoAgent}User user\nGatewayPorts yes\nRemoteForward 8080 localhost:80\n", ".ssh", "config");
        SshResolvedHost host = await _folder.MakeResolver(AcceptOnceAsync, PasswordAsync).ResolveAsync("web", Token);
        host.Options.Route = peer.Route;
        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, Token);

        await connection.AddForward(Assert.Single(host.Forwards)).StartAsync(Token);

        Assert.Equal("localhost", await asked.Task.WaitAsync(Token));
    }

    private static string Describe(SshResolvedHost host) =>
        string.Join(
            ", ",
            host.Forwards.Select(static one => $"{one.Kind} {one.Listen}{(one.Target is null ? "" : $" to {one.Target}")}")
        );
}
