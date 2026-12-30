using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh;
using Darkraise.Tests.Remote.Ssh.Configuration;
using Darkraise.Tests.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote.Behaviour;

// The Legacy profile: against a server that needs it, and what it adds to Modern against every server that still knows it.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class LegacyServerTests(ITestOutputHelper output)
{
    // The least after which new keys can be asked for, and an output that is longer.
    private const int LeastRekeyBytes = 1024 * 1024;
    private const int Bulk = LeastRekeyBytes + LeastRekeyBytes / 4;

    // What the old server needs of the module that Modern does not have, each as a line of an ssh_config, with the kind of the
    // connect's refusal when that line alone is missing. Without the last one the connect goes through, and the login is refused.
    private static readonly (string Line, SshAlgorithmKind? Missing)[] WhatItNeeds =
    [
        ("KexAlgorithms +diffie-hellman-group14-sha1", SshAlgorithmKind.KeyExchange),
        ("HostKeyAlgorithms +ssh-rsa", SshAlgorithmKind.HostKey),
        ("MACs +hmac-sha1", SshAlgorithmKind.Mac),
        ("RequiredRSASize 1024", SshAlgorithmKind.HostKey),
        ("PubkeyAcceptedAlgorithms +ssh-rsa", null),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The server's key is from the time when Dropbear made both primes a byte too long.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.LegacyIds), MemberType = typeof(AnnouncedServers))]
    public async Task An_old_server_is_reached_with_the_legacy_profile_alone(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using RemoteSecret password = RemoteSecret.FromText(announced.Password);

        SshAlgorithmException refused = await RefuseAsync(announced, SshAlgorithms.Modern);
        Assert.Equal(SshAlgorithmKind.KeyExchange, refused.Kind);
        Assert.True(refused.LegacyWouldHelp);
        Assert.Equal(announced.Endpoint, refused.Endpoint);
        Assert.Contains("diffie-hellman-group14-sha1", refused.ServerAlgorithms);

        (string method, string? fingerprint, string[] warnings) = await LogInAsync(announced, announced.ConnectOptions());
        Assert.Equal("publickey", method);
        Assert.Equal(2, warnings.Length);
        AssertIsInUseForAnOldServer(announced, warnings[0]);
        Assert.Equal(
            $"Login to {announced.Endpoint}: the key {fingerprint} signs with ssh-rsa, which is RSA with the broken hash SHA-1.",
            warnings[1]
        );

        SshConnectionOptions withPassword = announced.ConnectOptions();
        withPassword.Authentication = [new SshPasswordAuthentication(password)];
        (method, _, warnings) = await LogInAsync(announced, withPassword);
        Assert.Equal("password", method);
        AssertIsInUseForAnOldServer(announced, Assert.Single(warnings));

        refused = await RefuseAsync(announced, SshAlgorithms.Legacy with { MinimumRsaKeySize = 2048 });
        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
    }

    // Every member of the profile that Modern does not have and the server does, each on a connection of its own on which nothing
    // else of its kind can be agreed on. The new keys come from the member too, and what is said after them has to arrive.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Each_legacy_algorithm_that_a_server_has_works(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        RecordedOffer offer = RecordedOffer.Of(server);
        string[] offered = [.. offer.KeyExchanges, .. offer.HostKeys, .. offer.Macs];
        Dictionary<string, SshAlgorithms> policies = PoliciesOfOneMember();
        string[] shared = [.. policies.Keys.Where(name => offered.Contains(name))];
        Assert.NotEmpty(shared);

        await EachOf.CheckAsync(shared, name => TimeAsync(server, name, () => UseAsync(announced, name, policies[name])));
    }

    // A server of today gets from the whole profile what it gets from Modern, and nothing is said. The same connect with an old
    // MAC as the only one is said, so the silence is the connection's and not the log's.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_of_today_uses_nothing_old_under_the_whole_profile(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);

        (SshConnectionInfo modern, _) = await ConnectAsync(SshAlgorithms.Modern);
        (SshConnectionInfo info, string[] warnings) = await ConnectAsync(SshAlgorithms.Legacy);

        Assert.Equal((modern.KeyExchange, modern.HostKeyAlgorithm), (info.KeyExchange, info.HostKeyAlgorithm));
        Assert.Empty(info.LegacyAlgorithms);
        Assert.False(info.UsesLegacy);
        Assert.Empty(warnings);

        SshAlgorithms oldMac = SshAlgorithms.Legacy with
        {
            Ciphers = [SshCipherAlgorithm.Aes256Ctr],
            Macs = [SshMacAlgorithm.HmacSha1],
        };
        (info, warnings) = await ConnectAsync(oldMac);
        Assert.Equal(["hmac-sha1"], info.LegacyAlgorithms);
        Assert.True(info.UsesLegacy);
        Assert.Equal([$"{announced.Endpoint}: in use for an old server: hmac-sha1"], warnings);

        async Task<(SshConnectionInfo Info, string[] Warnings)> ConnectAsync(SshAlgorithms policy)
        {
            var log = new SessionLog();
            SshConnectionOptions options = announced.ConnectOptions();
            options.Algorithms = policy;
            options.Logger = log;
            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
            Assert.Equal(announced.User, await connection.AskAsync("whoami"));
            return (connection.Info, WarningsOf(log));
        }
    }

    // The Host block that most people will write. Each of its lines is needed, and in the system's file they allow nothing.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.LegacyIds), MemberType = typeof(AnnouncedServers))]
    public async Task The_lines_of_the_users_own_file_reach_an_old_server_and_no_others_do(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using var folder = new ConfigurationFolder();
        string[] lines = [.. WhatItNeeds.Select(static each => each.Line)];

        (SshResolvedHost host, string[] allowed) = await ResolveAsync(lines, []);
        Assert.Empty(host.NotApplied);
        Assert.Equal(lines.Length, allowed.Length);
        Assert.All(
            allowed,
            static line => Assert.Contains(" allows what only an old server needs: ", line, StringComparison.Ordinal)
        );
        (string method, _, string[] warnings) = await LogInAsync(announced, host.Options);
        Assert.Equal("publickey", method);
        Assert.Equal(2, warnings.Length);

        await EachOf.CheckAsync(
            WhatItNeeds,
            async each =>
            {
                (SshResolvedHost lacking, _) = await ResolveAsync([.. lines.Where(line => line != each.Line)], []);
                if (each.Missing is { } kind)
                {
                    SshAlgorithmException refused = await RefusedAsync(lacking);
                    Assert.Equal(kind, refused.Kind);
                    Assert.True(refused.LegacyWouldHelp);
                    return;
                }

                SshAuthenticationException login = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
                    SshConnection.ConnectAsync(lacking.Options, Token)
                );
                Assert.Equal(SshAuthenticationOutcome.Refused, Assert.Single(login.Attempts).Outcome);
                Assert.True(login.LegacyMightHelp);
            }
        );

        (SshResolvedHost bySystem, string[] refusals) = await ResolveAsync([], lines);
        Assert.Equal(lines.Length, bySystem.NotApplied.Count);
        Assert.Equal(lines.Length, refusals.Length);
        Assert.Equal(SshAlgorithmKind.KeyExchange, (await RefusedAsync(bySystem)).Kind);

        static Task<SshAlgorithmException> RefusedAsync(SshResolvedHost host) =>
            Assert.ThrowsAsync<SshAlgorithmException>(() => SshConnection.ConnectAsync(host.Options, Token));

        // What the two files make of the host, and what was warned of. Where it is and who logs in stands in the user's.
        async Task<(SshResolvedHost Host, string[] Warnings)> ResolveAsync(string[] ofUser, string[] ofSystem)
        {
            string known = $"[{announced.Endpoint.Host}]:{announced.Endpoint.Port} {Assert.Single(announced.HostKeys)}\n";
            string userFile = folder.Write(
                $"""
                Host old
                  Hostname {announced.Endpoint.Host}
                  Port {announced.Endpoint.Port}
                  User {announced.User}
                  IdentityFile "{Path.GetFullPath(announced.KeyFile)}"
                  IdentitiesOnly yes
                  IdentityAgent none
                  UserKnownHostsFile "{folder.Write(known, "known_hosts")}"
                  StrictHostKeyChecking yes
                  {string.Join("\n  ", ofUser)}
                """,
                "config"
            );
            string systemFile = folder.Write($"Host old\n  {string.Join("\n  ", ofSystem)}\n", "system");
            var log = new SessionLog();
            var resolver = new SshHostResolver(new SshConfiguration(userFile, systemFile)) { Logger = log };
            return (await resolver.ResolveAsync("old", Token), WarningsOf(log));
        }
    }

    // Its key has an odd size and is of the type that most files hold for other reasons.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.LegacyIds), MemberType = typeof(AnnouncedServers))]
    public async Task The_key_of_an_old_server_is_stored_found_again_and_refused_once_it_has_changed(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using var folder = new KnownHostsFolder();
        string name = $"[{announced.Endpoint.Host}]:{announced.Endpoint.Port}";
        var asked = new ConcurrentQueue<HostKeyPrompt>();
        var asking = new KnownHostsVerifier(
            new KnownHostsFile(folder.FilePath),
            (question, _) =>
            {
                asked.Enqueue(question);
                return ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember);
            }
        )
        {
            ReadOnlyFiles = [],
        };

        await LogInAsync(announced, OptionsWith(asking));
        HostKeyPrompt prompt = Assert.Single(asked);
        Assert.Equal(HostKeyStatus.Unknown, prompt.Status);
        Assert.Equal(SshSignatureAlgorithm.RsaSha1, prompt.Context.HostKeyAlgorithm);
        Assert.Equal($"{name} {Assert.Single(announced.HostKeys)}\n", folder.Read());

        await LogInAsync(announced, OptionsWith(HostTrust.Silent(new KnownHostsFile(folder.FilePath))));

        KnownHostsFile changed = folder.Write($"{name} {PeerKeys.RsaHost.PublicKey}\n");
        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
            SshConnection.ConnectAsync(OptionsWith(HostTrust.Silent(changed)), Token)
        );
        Assert.Equal(HostKeyStatus.Changed, refused.Status);
        Assert.Equal([PeerKeys.RsaHost.PublicKey], refused.KnownKeys.ToArray());
        Assert.Contains($"({changed.Path}:1)", refused.Message, StringComparison.Ordinal);

        SshConnectionOptions OptionsWith(IHostKeyVerifier verifier)
        {
            SshConnectionOptions options = announced.ConnectOptions();
            options.HostKeyVerifier = verifier;
            return options;
        }
    }

    // The server is older than the algorithms of such certificates, so asking for one would cost a try.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.LegacyIds), MemberType = typeof(AnnouncedServers))]
    public async Task An_old_server_gets_the_bare_key_and_no_certificate_over_it(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(announced.KeyFile, cancellationToken: Token);
        SshCertificate certificate = new CertificateBuilder(key.PublicKey, authority)
        {
            KeyId = "for newer servers",
            Principals = [announced.User],
        }.Certificate();
        SshConnectionOptions options = announced.ConnectOptions();
        options.Authentication = [new SshPublicKeyAuthentication(key) { Certificates = [certificate] }];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        string fingerprint = key.PublicKey.Fingerprint;
        SshAuthenticationAttempt passedOver = new("publickey", fingerprint, SshAuthenticationOutcome.NotTried)
        {
            CertificateId = certificate.KeyId,
            WhyNotTried =
                $"The server shows RSA with SHA-1 alone, and no such server takes the certificate over the key {fingerprint}.",
        };
        Assert.Equal(
            [passedOver, ServerLogins.Attempt(key.PublicKey, SshAuthenticationOutcome.Accepted)],
            connection.Info.AuthenticationAttempts
        );
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
    }

    // The connection has the profile that it began with. The options have the default one by then, with which the server is
    // refused.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.LegacyIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_connection_to_an_old_server_that_was_cut_comes_back_with_its_profile(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using var relay = new LoopbackRelay(announced.Endpoint);
        var log = new SessionLog();
        SshConnectionOptions options = (announced with { Endpoint = relay.Endpoint }).ConnectOptions();
        options.Logger = log;
        var policy = new SshReconnectPolicy
        {
            FirstDelay = TimeSpan.FromMilliseconds(100),
            LongestDelay = TimeSpan.FromSeconds(2),
        };
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(options, policy, Token);
        var events = new ReconnectEvents(connection);
        SshConnection first = await connection.WaitForConnectionAsync(Token);
        options.Algorithms = SshAlgorithms.Modern;

        relay.Cut();

        await events.NextAsync(SshReconnectState.Waiting);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Connected);
        SshConnection second = await connection.WaitForConnectionAsync(Token);
        Assert.NotSame(first, second);
        Assert.Equal(["diffie-hellman-group14-sha1", "ssh-rsa", "hmac-sha1"], second.Info.LegacyAlgorithms);
        Assert.Equal(announced.User, await second.AskAsync("whoami"));
        string[] said =
        [
            .. WarningsOf(log).Where(static line => line.Contains("in use for an old server", StringComparison.Ordinal)),
        ];
        Assert.Equal(2, said.Length);

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );
        Assert.Equal(SshAlgorithmKind.KeyExchange, refused.Kind);
        Assert.True(refused.LegacyWouldHelp);
    }

    // The name comes first, so that a test whose time runs out names the connection that it hung on.
    private async Task TimeAsync(string server, string name, Func<Task> use)
    {
        output.WriteLine($"{server}: {name} begins.");
        var watch = Stopwatch.StartNew();
        try
        {
            await use();
        }
        finally
        {
            output.WriteLine($"{server}: {name} took {watch.ElapsedMilliseconds} ms.");
        }
    }

    // By the name of the member. A MAC is agreed on only where the cipher needs one.
    private static Dictionary<string, SshAlgorithms> PoliciesOfOneMember()
    {
        SshAlgorithms legacy = SshAlgorithms.Legacy;
        var policies = new Dictionary<string, SshAlgorithms>();
        foreach (SshKeyExchangeAlgorithm each in legacy.KeyExchanges.Where(static each => SshAlgorithms.IsLegacy(each)))
        {
            policies.Add(SshAlgorithms.NameOf(each), legacy with { KeyExchanges = [each] });
        }

        foreach (SshSignatureAlgorithm each in legacy.HostKeys.Where(static each => SshAlgorithms.IsLegacy(each)))
        {
            policies.Add(SshAlgorithms.NameOf(each), legacy with { HostKeys = [each] });
        }

        foreach (SshMacAlgorithm each in legacy.Macs.Where(static each => SshAlgorithms.IsLegacy(each)))
        {
            SshAlgorithms policy = legacy with { Ciphers = [SshCipherAlgorithm.Aes256Ctr], Macs = [each] };
            policies.Add(SshAlgorithms.NameOf(each), policy);
        }

        return policies;
    }

    private static async Task UseAsync(RemoteServer announced, string name, SshAlgorithms policy)
    {
        var newKeys = new MatchingLines(LogLevel.Debug, "has new keys.");
        SshConnectionOptions options = announced.ConnectOptions();
        options.Algorithms = policy;
        options.RekeyAfterBytes = LeastRekeyBytes;
        options.Logger = newKeys;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Contains(name, connection.Info.LegacyAlgorithms);
        Assert.Equal("works", await connection.AskAsync("printf works"));

        // This side asks for new keys while these come. It opens no session before it has them, so that the last answer is one
        // under the new keys.
        SshCommandResult bulk = await connection.RunCommandAsync($"head -c {Bulk} /dev/zero", cancellationToken: Token);
        Assert.Equal(Bulk, bulk.StandardOutput.Length);
        Assert.Equal("works still", await connection.AskAsync("printf 'works still'"));

        // The first keys count too.
        Assert.True(newKeys.Count > 1, "The keys were not replaced.");
    }

    // Connects under the profile that the options have, and looks at what is the same for every login.
    private static async Task<(string Method, string? Fingerprint, string[] Warnings)> LogInAsync(
        RemoteServer announced,
        SshConnectionOptions options
    )
    {
        var log = new SessionLog();
        options.Logger = log;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        SshConnectionInfo info = connection.Info;
        Assert.Equal(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, info.KeyExchange);
        Assert.Equal(SshSignatureAlgorithm.RsaSha1, info.HostKeyAlgorithm);
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, info.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, info.CipherToClient);
        Assert.Equal(SshMacAlgorithm.HmacSha1, info.MacToServer);
        Assert.Equal(SshMacAlgorithm.HmacSha1, info.MacToClient);
        Assert.Equal(["diffie-hellman-group14-sha1", "ssh-rsa", "hmac-sha1"], info.LegacyAlgorithms);
        Assert.InRange(info.HostKey.KeySize, 1039, 1040);
        Assert.False(info.UsesStrictKeyExchange);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));

        Assert.True(info.UsesLegacy);
        return (info.AuthenticationMethod, Assert.Single(info.AuthenticationAttempts).KeyFingerprint, WarningsOf(log));
    }

    private static string[] WarningsOf(SessionLog log) =>
        [.. log.Lines.Where(static line => line.Level >= LogLevel.Warning).Select(static line => line.Message)];

    private static void AssertIsInUseForAnOldServer(RemoteServer announced, string warning)
    {
        const string InUse = "in use for an old server: diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1, an RSA host key of 10";
        Assert.StartsWith($"{announced.Endpoint}: {InUse}", warning, StringComparison.Ordinal);
    }

    private static Task<SshAlgorithmException> RefuseAsync(RemoteServer announced, SshAlgorithms policy)
    {
        SshConnectionOptions options = announced.ConnectOptions();
        options.Algorithms = policy;
        return Assert.ThrowsAsync<SshAlgorithmException>(() => SshConnection.ConnectAsync(options, Token));
    }
}
