using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Programs on the server that use an SSH agent of this machine.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshForwardedAgentTests
{
    // Requests to an agent (RFC 9987 section 6.1).
    private const byte SignRequest = 13;
    private const byte Extension = 27;

    // Asks the agent for its keys, which takes one byte, and prints the answer. The hosts have no other program in common that
    // can, and perl is on every Debian.
    private const string AskForKeys = """
        perl -MIO::Socket::UNIX -e '
          my $agent = IO::Socket::UNIX->new(Peer => $ENV{SSH_AUTH_SOCK}) or die "no agent: $!";
          syswrite($agent, pack("NC", 1, 11)) or die "nothing sent: $!";
          read($agent, my $length, 4) == 4 or die "no answer";
          read($agent, my $answer, unpack("N", $length)) or die "an empty answer";
          print unpack("H*", $answer);'
        """;

    // From the server to itself. It gives up by itself, so that nothing is left of it.
    private const string LogInAgain =
        "timeout 20 /opt/openssh/bin/ssh -n -o BatchMode=yes -o StrictHostKeyChecking=accept-new "
        + "-o UserKnownHostsFile=/dev/null -o ConnectTimeout=10 127.0.0.1 whoami";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The key logs in to the server, so a client there gets in with it. Only OpenSSH's image has one.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_program_on_the_server_uses_the_keys_of_the_agent(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(announced.KeyFile, cancellationToken: Token);
        var agent = new ScriptedAgent(key);
        var forwarding = new SshCommandOptions { ForwardAgent = agent };
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);

        // Asked first, because OpenSSH goes on naming the socket to the sessions behind one that forwards.
        Assert.Equal("", await connection.AskAsync("echo \"$SSH_AUTH_SOCK\""));
        Assert.Equal(0, agent.Connections);

        string answer = await connection.AskAsync(AskForKeys, forwarding);

        // The answer to that request, with one key.
        Assert.StartsWith("0c00000001", answer, StringComparison.Ordinal);
        Assert.Contains(Convert.ToHexStringLower(key.PublicKey.Blob.Span), answer, StringComparison.Ordinal);
        Assert.Equal(1, agent.Connections);

        // It hears of the session before anything that the server says.
        Assert.Equal(Extension, agent.Requests[0][0]);

        if (announced.Software != "openssh")
        {
            return;
        }

        string listed = await connection.AskAsync("/opt/openssh/bin/ssh-add -l", forwarding);
        Assert.Contains($"{key.PublicKey.Fingerprint} the scripted agent's key", listed, StringComparison.Ordinal);
        Assert.DoesNotContain(agent.Requests, static request => request[0] == SignRequest);

        Assert.Equal(announced.User, await connection.AskAsync(LogInAgain, forwarding));
        Assert.Contains(agent.Requests, static request => request[0] == SignRequest);
    }
}
