using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh;
using Darkraise.Tests.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote.Behaviour;

// What the old release among the announced servers cannot show, because Modern does not get as far with it: an OpenSSH of today
// that is set up as an old one in one thing. Each is an `sshd` of the test's own, which HostScripts.ServeOld describes. It runs
// on an announced server and is reached through it, by the name `localhost`.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class LegacySetUpTests : IDisposable
{
    private const string Name = "localhost";
    private const int Port = 2201;
    private const int NextPort = 2202;

    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The server takes the key with SHA-1 alone, and nothing else about it is old.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.SettledOpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_login_that_wants_SHA1_is_refused_by_default_and_works_with_the_legacy_profile(string server)
    {
        SshPublicKey key = PeerKeys.RsaUser.PublicKey;
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.ServeOld + $"echo '{key}' > authorized\nold_login {Port}\ncut -d' ' -f1,2 old_login.pub"
        );
        KnownHostsFile file = Know(Port, programs.Output);

        SshAuthenticationException refused = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            SshConnection.ConnectAsync(Options(SshAlgorithms.Modern), Token)
        );
        Assert.Equal([ServerLogins.Attempt(key, SshAuthenticationOutcome.Refused)], refused.Attempts);
        Assert.True(refused.LegacyMightHelp);

        (SshConnectionInfo info, string[] warnings) = await ConnectAsync(announced, Options(SshAlgorithms.Legacy));
        Assert.Equal("publickey", info.AuthenticationMethod);
        Assert.Equal(SshSignatureAlgorithm.EcdsaNistP256, info.HostKeyAlgorithm);
        Assert.Equal(["ssh-rsa"], info.LegacyAlgorithms);
        Assert.True(info.UsesLegacy);
        Assert.Equal(
            [$"Login to {Name}:{Port}: the key {key.Fingerprint} signs with ssh-rsa, which is RSA with the broken hash SHA-1."],
            warnings
        );

        SshConnectionOptions Options(SshAlgorithms policy)
        {
            SshConnectionOptions options = OptionsFor(announced, own, Port, file, policy);
            options.Authentication = [new SshPublicKeyAuthentication(PeerKeys.RsaUser)];
            return options;
        }
    }

    // No profile has such a cipher, so nobody is sent to one. The same server with a cipher in counter mode is reached.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_with_nothing_but_a_cipher_in_CBC_mode_is_refused_under_both_profiles(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.ServeOld
                + $"""
                cp ~/.ssh/authorized_keys authorized
                old_cipher {Port}
                serve {NextPort} old_cipher "Ciphers aes256-ctr"
                cut -d' ' -f1,2 old_cipher.pub
                """
        );

        await EachOf.CheckAsync(
            [("Modern", SshAlgorithms.Modern), ("Legacy", SshAlgorithms.Legacy)],
            async ((string Name, SshAlgorithms Policy) profile) =>
            {
                SshConnectionOptions options = OptionsFor(announced, own, Port, Know(Port, programs.Output), profile.Policy);
                SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
                    SshConnection.ConnectAsync(options, Token)
                );
                Assert.Equal(SshAlgorithmKind.Cipher, refused.Kind);
                Assert.False(refused.LegacyWouldHelp);
                Assert.Equal(["aes256-cbc"], refused.ServerAlgorithms);
                Assert.EndsWith(
                    " No profile of this module reaches it: it has no cipher to the server in common with SshAlgorithms.Legacy.",
                    refused.Message,
                    StringComparison.Ordinal
                );

                options = OptionsFor(announced, own, NextPort, Know(NextPort, programs.Output), profile.Policy);
                (SshConnectionInfo info, _) = await ConnectAsync(announced, options);
                Assert.Equal(SshCipherAlgorithm.Aes256Ctr, info.CipherToServer);
            }
        );
    }

    // It signs with SHA-2, so nothing in use has an old name, and only the size tells.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_host_key_of_1024_bits_is_refused_by_default_and_said_with_the_legacy_profile(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.ServeOld + $"cp ~/.ssh/authorized_keys authorized\nshort_key {Port}\ncut -d' ' -f1,2 short_key.pub"
        );
        KnownHostsFile file = Know(Port, programs.Output);

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(OptionsFor(announced, own, Port, file, SshAlgorithms.Modern), Token)
        );
        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
        Assert.True(refused.LegacyWouldHelp);
        Assert.Contains("has 1024 bits; at least 2048 are asked for.", refused.Message, StringComparison.Ordinal);

        (SshConnectionInfo info, string[] warnings) = await ConnectAsync(
            announced,
            OptionsFor(announced, own, Port, file, SshAlgorithms.Legacy)
        );
        Assert.Equal(SshSignatureAlgorithm.RsaSha512, info.HostKeyAlgorithm);
        Assert.Equal(1024, info.HostKey.KeySize);
        Assert.Empty(info.LegacyAlgorithms);
        Assert.True(info.UsesLegacy);
        Assert.Equal([$"{Name}:{Port}: in use for an old server: an RSA host key of 1024 bits"], warnings);
    }

    public void Dispose() => _folder.Dispose();

    // A known_hosts file with the one key in it, as a program printed it.
    private KnownHostsFile Know(int port, string key) => _folder.Write($"[{Name}]:{port} {key}\n");

    // The user logs in with the key file, unless the test puts something else in its place.
    private static SshConnectionOptions OptionsFor(
        RemoteServer announced,
        SshConnection own,
        int port,
        KnownHostsFile file,
        SshAlgorithms policy
    )
    {
        SshConnectionOptions options = (announced with { Endpoint = new RemoteEndpoint(Name, port) }).ConnectOptions();
        options.Route = new SshJumpRoute(own);
        options.HostKeyVerifier = HostTrust.Silent(file);
        options.Algorithms = policy;
        return options;
    }

    // Connects, runs a command, and gives what is known of the connection and what was warned of.
    private static async Task<(SshConnectionInfo Info, string[] Warnings)> ConnectAsync(
        RemoteServer announced,
        SshConnectionOptions options
    )
    {
        var log = new SessionLog();
        options.Logger = log;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
        string[] warnings =
        [
            .. log.Lines.Where(static line => line.Level >= LogLevel.Warning).Select(static line => line.Message),
        ];
        return (connection.Info, warnings);
    }
}
