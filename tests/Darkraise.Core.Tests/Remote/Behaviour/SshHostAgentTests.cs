using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Logins with OpenSSH's own ssh-agent, whose keys ssh-keygen has made and ssh-add has handed over.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshHostAgentTests
{
    // As the server sees itself, where the other server listens.
    private static readonly RemoteEndpoint Next = new("localhost", 2201);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Before the server knows the keys it refuses them, and nobody has to touch anything.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_security_key_that_ssh_keygen_made_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        string lines = await folder.RunAsync(
            """
            for type in ed25519-sk ecdsa-sk; do ssh-keygen -q -t $type -w "$PROVIDER" -N '' -C "" -f $type >&2; done
            cat ed25519-sk.pub ecdsa-sk.pub
            """
        );
        SshPublicKey[] keys = [.. lines.Split('\n').Select(SshPublicKey.Parse)];
        Assert.Equal(
            [SshSignatureAlgorithm.SecurityKeyEd25519, SshSignatureAlgorithm.SecurityKeyEcdsaNistP256],
            keys.SelectMany(static key => key.SignatureAlgorithms)
        );
        await using HostAgent agent = await HostAgent.StartAsync(own, folder);
        await agent.AddAsync("-S \"$PROVIDER\" ed25519-sk ecdsa-sk");
        var waits = new ConcurrentQueue<SshSecurityKeyWait>();
        var method = new SshAgentAuthentication(agent) { SecurityKeyWait = waits.Enqueue };

        await announced.AssertRefusedAsync(
            method,
            [.. keys.Select(static key => ServerLogins.Attempt(key, SshAuthenticationOutcome.Refused))]
        );
        Assert.Empty(waits);

        // The second key alone is known at first, so each of them gets its turn.
        await using AuthorizedLines second = await AuthorizedLines.AddAsync(own, keys[1].ToString());
        await announced.AssertAcceptedAsync(
            method,
            ServerLogins.Attempt(keys[0], SshAuthenticationOutcome.Refused),
            ServerLogins.Attempt(keys[1], SshAuthenticationOutcome.Accepted)
        );
        await using AuthorizedLines first = await AuthorizedLines.AddAsync(own, keys[0].ToString());
        await announced.AssertAcceptedAsync(method, ServerLogins.Attempt(keys[0], SshAuthenticationOutcome.Accepted));
        Assert.Equal([keys[1], keys[0]], waits.Select(static wait => wait.Key));
        Assert.All(waits, static wait => Assert.True(wait.Completion.IsCompletedSuccessfully));
    }

    // ssh-add takes the certificate that lies beside the key. Before the server is told of the authority it refuses both.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_that_ssh_add_took_along_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        string authority = await folder.RunAsync(
            """
            for name in authority key; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
            ssh-keygen -q -s authority -I agent -n darkraise key.pub
            cat authority.pub
            """
        );
        Dictionary<string, string> files = await folder.ReadAsync("*.pub");
        SshPublicKey key = SshPublicKey.Parse(files["key.pub"]);
        SshCertificate certificate = SshCertificate.Parse(files["key-cert.pub"]);
        await using HostAgent agent = await HostAgent.StartAsync(own, folder);
        await agent.AddAsync("key");
        var method = new SshAgentAuthentication(agent);

        await announced.AssertRefusedAsync(
            method,
            ServerLogins.Attempt(key, SshAuthenticationOutcome.Refused, certificate),
            ServerLogins.Attempt(key, SshAuthenticationOutcome.Refused)
        );

        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, $"cert-authority {authority.TrimEnd()}");
        await announced.AssertAcceptedAsync(method, ServerLogins.Attempt(key, SshAuthenticationOutcome.Accepted, certificate));
    }

    // `ssh-add -h`. Both hosts know the key. The agent shows it to the one that it was added for, and to the other one only when
    // it was added for that one too.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_key_that_was_added_for_one_host_logs_in_there_alone(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        SshPublicKey key = SshPublicKey.Parse(
            await folder.RunAsync(
                """
                for name in key next; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
                cat key.pub
                """
            )
        );
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, key.ToString());
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.Here
                + HostScripts.Serve
                + """
                echo "next $(cut -d' ' -f1,2 next.pub)" >> known
                cp ~/.ssh/authorized_keys authorized
                serve 2201 next
                cut -d' ' -f1,2 next.pub
                """
        );
        RemoteServer next = announced with { Endpoint = Next, HostKeys = [programs.Output] };
        await using HostAgent agent = await HostAgent.StartAsync(own, folder);
        SshAuthenticationAttempt accepted = ServerLogins.Attempt(key, SshAuthenticationOutcome.Accepted);

        await agent.AddAsync("-H known -h here key");
        Assert.Equal([accepted], await LogInAsync(announced, ConnectionRoute.Direct));
        SshAuthenticationAttempt[] elsewhere = await LogInAsync(next, new SshJumpRoute(own));
        Assert.Equal(2, elsewhere.Length);
        Assert.Equal(SshAuthenticationOutcome.NotTried, elsewhere[0].Outcome);
        Assert.Equal("The SSH agent holds no key that may be used.", elsewhere[0].WhyNotTried);
        Assert.Equal(SshAuthenticationOutcome.Accepted, elsewhere[1].Outcome);

        await agent.AddAsync("-D");
        await agent.AddAsync("-H known -h here -h next key");
        Assert.Equal([accepted], await LogInAsync(next, new SshJumpRoute(own)));
        Assert.Equal([accepted], await LogInAsync(announced, ConnectionRoute.Direct));

        // The agent first, and then the key file that both hosts know.
        async Task<SshAuthenticationAttempt[]> LogInAsync(RemoteServer host, ConnectionRoute route)
        {
            SshConnectionOptions options = host.ConnectOptions();
            options.Route = route;
            // The key that `known` has for the host.
            options.Algorithms = SshAlgorithms.Modern with
            {
                HostKeys = [SshSignatureAlgorithm.Ed25519],
                HostCertificates = [],
            };
            options.Authentication = [new SshAgentAuthentication(agent), .. options.Authentication];

            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

            Assert.Equal(announced.User, await connection.AskAsync("whoami"));
            return [.. connection.Info.AuthenticationAttempts];
        }
    }
}
