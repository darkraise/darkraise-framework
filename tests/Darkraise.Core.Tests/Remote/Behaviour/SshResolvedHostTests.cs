using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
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

    // The files name no key of a host or of the user's that a server knows: the authorities vouch for both, on the way in and for
    // the host behind it. Without the line for the certificate the user is refused, and with another authority the host is.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task The_certificates_that_the_files_name_reach_a_host(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using var files = new ConfigurationFolder();
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await folder.RunAsync(
            $"""
            for name in authority work; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
            ssh-keygen -q -s authority -I "for work" -n {announced.User} work.pub
            cp /opt/openssh/etc/host_ca.pub .
            """
        );
        Dictionary<string, string> made = await folder.ReadAsync("authority.pub work work-cert.pub host_ca.pub");
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            own,
            $"cert-authority {made["authority.pub"].TrimEnd()}"
        );
        string key = files.Write(made["work"], "work");
        string certificateLine = $"CertificateFile \"{files.Write(made["work-cert.pub"], "signed.pub")}\"";

        SshResolvedHost host = await ResolveAsync("inside", certificateLine, made["host_ca.pub"]);

        Assert.Empty(host.NotApplied);
        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, Token);
        SshPublicKey authority = SshPublicKey.Parse(made["host_ca.pub"]);
        Assert.Equal(new RemoteEndpoint("127.0.0.1", 22), connection.Endpoint);
        Assert.Equal(authority, connection.Info.HostCertificate?.Authority);
        Assert.Equal("for work", Assert.Single(connection.Info.AuthenticationAttempts).CertificateId);
        Assert.Equal(announced.User, await connection.AskAsync(host.RemoteCommand!, host.CommandOptions));

        SshResolvedHost bare = await ResolveAsync("way-in", "", made["host_ca.pub"]);
        SshAuthenticationException user = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            SshConnection.ConnectAsync(bare.Options, Token)
        );
        Assert.Equal(SshAuthenticationOutcome.Refused, Assert.Single(user.Attempts).Outcome);
        SshResolvedHost stranger = await ResolveAsync("way-in", certificateLine, made["authority.pub"]);
        SshHostKeyException unknown = await Assert.ThrowsAsync<SshHostKeyException>(() =>
            SshConnection.ConnectAsync(stranger.Options, Token)
        );
        Assert.Equal(HostKeyStatus.Unknown, unknown.Status);

        async Task<SshResolvedHost> ResolveAsync(string name, string line, string hostAuthority)
        {
            string knownHosts = files.Write($"@cert-authority 127.0.0.1 {hostAuthority.TrimEnd()}\n", "known_hosts");
            string file = files.Write(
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
                  IdentityFile "{key}"
                  {line}
                  IdentitiesOnly yes
                  IdentityAgent none
                  UserKnownHostsFile "{knownHosts}"
                  StrictHostKeyChecking yes
                """,
                "config"
            );
            return await new SshHostResolver(new SshConfiguration(file)).ResolveAsync(name, Token);
        }
    }
}
