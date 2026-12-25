using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Configuration;

namespace Darkraise.Tests.Remote.Behaviour;

// Hosts that are reached by the names that a configuration file gives them, as `ssh name` does it.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshResolvedHostTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Everything comes out of the files: where the two hosts are, the way from one to the other, the key that logs in, the keys
    // that the hosts have to show, and what to run.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_host_is_reached_by_the_name_that_a_file_gives_it(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using var folder = new ConfigurationFolder();
        string knownHosts = folder.Write(
            string.Concat(
                announced.HostKeys.Select(key =>
                    $"[{announced.Endpoint.Host}]:{announced.Endpoint.Port} {key}\n127.0.0.1 {key}\n"
                )
            ),
            "known_hosts"
        );
        string file = folder.Write(
            $"""
            Host way-in
              Hostname {announced.Endpoint.Host}
              Port {announced.Endpoint.Port}

            Host inside
              Hostname 127.0.0.1
              ProxyJump way-in
              RemoteCommand whoami

            Host *
              User {announced.User}
              IdentityFile "{Path.GetFullPath(announced.KeyFile)}"
              IdentitiesOnly yes
              IdentityAgent none
              UserKnownHostsFile "{knownHosts}"
              StrictHostKeyChecking yes
            """,
            "config"
        );
        var resolver = new SshHostResolver(new SshConfiguration(file));

        SshResolvedHost host = await resolver.ResolveAsync("inside", Token);

        Assert.Empty(host.NotApplied);
        Assert.Equal(announced.Endpoint.Port, Assert.Single(host.JumpHosts).Port);
        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, Token);
        Assert.Equal(new RemoteEndpoint("127.0.0.1", 22), connection.Endpoint);
        Assert.Equal("publickey", connection.Info.AuthenticationMethod);
        Assert.Equal(announced.User, await connection.AskAsync(host.RemoteCommand!, host.CommandOptions));
    }
}
