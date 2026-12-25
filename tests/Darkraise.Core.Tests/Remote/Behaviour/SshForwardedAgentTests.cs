using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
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

    // `Here` begins its file anew, so the other hosts come from one that stays.
    private const string Known = HostScripts.Here + "if [ -f hosts ]; then cp hosts known; fi\n";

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

    // The agent is OpenSSH's own and holds a key with its certificate. The server knows the authority and not the key, so the
    // same login fails when the agent has the key alone.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_program_on_the_server_logs_in_with_a_certificate_of_the_agent(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);
        string authority = await folder.RunAsync(
            """
            for name in authority key; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
            cp key alone
            ssh-keygen -q -s authority -I agent -n darkraise key.pub
            cat authority.pub
            """
        );
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            connection,
            $"cert-authority {authority.TrimEnd()}"
        );
        await using HostAgent agent = await HostAgent.StartAsync(connection, folder);
        var forwarding = new SshCommandOptions { ForwardAgent = agent };

        await agent.AddAsync("alone");
        Assert.Equal("Permission denied", await folder.RunAsync(Refused("here 22"), forwarding));

        await agent.AddAsync("-D");
        await agent.AddAsync("key");
        Assert.Equal("in", await folder.RunAsync(Accepted("here 22"), forwarding));
    }

    // `ssh-add -h` with a way of two hosts: here, and from here to `next`. A program here logs in there and not at `third`, which
    // knows the key as well. When the key is added for that way too, it gets in.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_key_that_was_added_for_a_way_leads_a_program_to_its_end_and_nowhere_else(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        SshConnectionOptions options = announced.ConnectOptions();
        // The agent is told the key that the host has shown, and `known` has this one for it.
        options.Algorithms = SshAlgorithms.Modern with
        {
            HostKeys = [SshSignatureAlgorithm.Ed25519],
            HostCertificates = [],
        };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        await using HostFolder folder = await HostFolder.MakeAsync(connection);
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.Here
                + HostScripts.Serve
                + """
                for name in key next third; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
                cp key.pub authorized
                for name in next third; do echo "$name $(cut -d' ' -f1,2 $name.pub)" >> known; done
                cp known hosts
                serve 2201 next
                serve 2202 third
                """
        );
        await using HostAgent agent = await HostAgent.StartAsync(connection, folder);
        var forwarding = new SshCommandOptions { ForwardAgent = agent };

        await agent.AddAsync("-H hosts -h here -h 'here>next' key");
        Assert.Equal("in", await folder.RunAsync(Accepted("next 2201"), forwarding));
        Assert.Equal("Permission denied", await folder.RunAsync(Refused("third 2202"), forwarding));

        await agent.AddAsync("-D");
        await agent.AddAsync("-H hosts -h here -h 'here>next' -h 'here>third' key");
        Assert.Equal("in", await folder.RunAsync(Accepted("third 2202"), forwarding));
    }

    // Logins from the server with `ssh`, at a host of the file `hosts` or at the server itself.
    private static string Accepted(string host) => $"{Known}hop {host} 127.0.0.1 echo in";

    private static string Refused(string host) =>
        $"{Known}! hop {host} 127.0.0.1 echo in 2>refused\ngrep -o 'Permission denied' refused";
}
