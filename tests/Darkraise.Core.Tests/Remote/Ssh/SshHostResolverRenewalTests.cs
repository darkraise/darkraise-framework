using System.Net.Sockets;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Authentication;
using Darkraise.Tests.Remote.Ssh.Configuration;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// A host is resolved once and connected to many times. What its files hold may change meanwhile: a certificate that runs out
// after a day is renewed, and a key is replaced. The connection that comes back logs in with what they hold then.
public sealed class SshHostResolverRenewalTests : IDisposable
{
    private const int Limit = 60_000;
    private const string NeedsSockets = "This system has no Unix sockets.";
    private const string Agent = "IdentityAgent $AGENT\n";

    // The first server trusts the one, and every later server the other: what let the user in once is of no use again.
    private static readonly SshPrivateKey Authority = PeerKeys.EcdsaP256Host;
    private static readonly SshPrivateKey LaterAuthority = PeerKeys.OtherEd25519Host;

    private readonly ConfigurationFolder _folder = new();
    private readonly ManualClock _clock = new();
    private readonly RecordingLogger _logger = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string AgentPath => _folder.PathOf("a");

    public void Dispose() => _folder.Dispose();

    // The key in its file, or in the agent, for which the file is locked and nobody has the passphrase.
    [Theory(Timeout = Limit)]
    [InlineData(false, "")]
    [InlineData(false, "CertificateFile ~/key-cert.pub\n")]
    [InlineData(true, "")]
    [InlineData(true, "CertificateFile ~/key-cert.pub\n")]
    [InlineData(true, "IdentitiesOnly yes\n")]
    public async Task A_certificate_renewed_on_disk_is_found_when_a_connection_comes_back(bool isInAgent, string line)
    {
        Assert.SkipUnless(!isInAgent || Socket.OSSupportsUnixDomainSockets, NeedsSockets);
        using SshPrivateKey held = LoginKeys.NewEd25519();
        await using ListeningAgent? agent = isInAgent ? new ListeningAgent(AgentPath, new ScriptedAgent(held)) : null;
        _folder.Write($"{(isInAgent ? Agent : NoAgent)}User user\nIdentityFile ~/key\n{line}", ".ssh", "config");
        _folder.Write(isInAgent ? OpenSshKeyFileTests.Aes256Ctr : OpenSshKeyFileTests.Ed25519, "key");
        _folder.Write(Certify("first", held.PublicKey, Authority), "key-cert.pub");
        await using var host = new ReconnectHost(OnlyCertificates);
        await using SshReconnectingConnection connection = await ConnectAsync(await ResolveAsync(), host);
        var events = new ReconnectEvents(connection);
        Assert.Equal(["first Accepted"], ShowAttempts(connection.Current));

        _folder.Write(Certify("second", held.PublicKey, LaterAuthority), "key-cert.pub");
        Assert.Equal(["second Accepted"], ShowAttempts(await host.ComeBackAsync(connection, events, _clock)));

        // It is read at each login, and not at the second alone.
        _folder.Write(Certify("third", held.PublicKey, LaterAuthority), "key-cert.pub");
        Assert.Equal(["third Accepted"], ShowAttempts(await host.ComeBackAsync(connection, events, _clock)));
    }

    // The agent has both keys all the time, and the files say which one is meant.
    [Theory(Timeout = Limit)]
    [InlineData(false, "")]
    [InlineData(false, "CertificateFile ~/key-cert.pub\n")]
    [InlineData(true, "")]
    [InlineData(true, "IdentitiesOnly yes\n")]
    [InlineData(true, "IdentitiesOnly yes\nCertificateFile ~/key-cert.pub\n")]
    public async Task A_key_replaced_with_its_certificate_is_found_when_a_connection_comes_back(bool isInAgent, string line)
    {
        Assert.SkipUnless(!isInAgent || Socket.OSSupportsUnixDomainSockets, NeedsSockets);
        var keys = new ScriptedAgent(PeerKeys.Ed25519User) { OtherKeys = [PeerKeys.RsaUser] };
        await using ListeningAgent? agent = isInAgent ? new ListeningAgent(AgentPath, keys) : null;
        _folder.Write($"{(isInAgent ? Agent : NoAgent)}User user\nIdentityFile ~/key\n{line}", ".ssh", "config");
        WriteKey(PeerKeys.Ed25519User, PeerKeys.Ed25519UserFile);
        _folder.Write(Certify("first", PeerKeys.Ed25519User.PublicKey, Authority), "key-cert.pub");
        await using var host = new ReconnectHost(OnlyCertificates);
        await using SshReconnectingConnection connection = await ConnectAsync(await ResolveAsync(), host);
        var events = new ReconnectEvents(connection);
        Assert.Equal(["first Accepted"], ShowAttempts(connection.Current));

        WriteKey(PeerKeys.RsaUser, PeerKeys.RsaUserFile);
        _folder.Write(Certify("second", PeerKeys.RsaUser.PublicKey, LaterAuthority), "key-cert.pub");
        SshConnection back = await host.ComeBackAsync(connection, events, _clock);

        Assert.Equal(["second Accepted"], ShowAttempts(back));
        Assert.Equal(PeerKeys.RsaUser.PublicKey.Fingerprint, back.Info.AuthenticationAttempts[^1].KeyFingerprint);

        // For the agent only the public half is there.
        void WriteKey(SshPrivateKey key, string file) =>
            _folder.Write(isInAgent ? $"{key.PublicKey}\n" : file, isInAgent ? "key.pub" : "key");
    }

    // Without a certificate the servers take the second key alone, so only what OnlyKeys of the agent's method holds decides.
    [Fact(Timeout = Limit)]
    public async Task Under_IdentitiesOnly_a_key_that_is_named_no_more_is_not_offered()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, NeedsSockets);
        var keys = new ScriptedAgent(PeerKeys.Ed25519User) { OtherKeys = [PeerKeys.RsaUser] };
        await using var agent = new ListeningAgent(AgentPath, keys);
        _folder.Write($"{Agent}User user\nIdentityFile ~/key\nIdentitiesOnly yes\n", ".ssh", "config");
        _folder.Write($"{PeerKeys.Ed25519User.PublicKey}\n", "key.pub");
        await using var host = new ReconnectHost(static number => new SshServerPeerOptions
        {
            UserKeys = [number == 1 ? PeerKeys.Ed25519User.PublicKey : PeerKeys.RsaUser.PublicKey],
            Methods = ["publickey"],
        });
        await using SshReconnectingConnection connection = await ConnectAsync(await ResolveAsync(), host);
        var events = new ReconnectEvents(connection);

        _folder.Write($"{PeerKeys.RsaUser.PublicKey}\n", "key.pub");
        Assert.Equal([" Accepted"], ShowAttempts(await host.ComeBackAsync(connection, events, _clock)));

        // Nothing is named any more, which does not mean every key of the agent.
        File.Delete(_folder.PathOf("key.pub"));
        SshReconnectEventArgs waiting = await host.LoseAsync(events);
        _clock.Advance(waiting.Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        SshReconnectEventArgs stopped = await events.NextAsync(SshReconnectState.Stopped);
        var error = Assert.IsType<SshAuthenticationException>(stopped.Failure);
        Assert.Equal([SshAuthenticationOutcome.NotTried], error.Attempts.Select(static attempt => attempt.Outcome));
        Assert.Contains(
            _logger.Lines,
            static line =>
                line.StartsWith("The IdentityFile ", StringComparison.Ordinal)
                && line.EndsWith("is passed over. There is no such file.", StringComparison.Ordinal)
        );
    }

    // Both hosts take nothing but a certificate, and both certificates were renewed.
    [Fact(Timeout = Limit)]
    public async Task The_certificates_of_a_jump_host_and_of_the_host_behind_it_are_read_again()
    {
        List<SshServerPeer> behind = [];
        await using var jump = new ReconnectHost(number =>
        {
            var web = new SshServerPeer(OnlyCertificates(number));
            behind.Add(web);
            return OnlyCertificates(number, session => SshJumpRouteTests.LeadAsync(session, web));
        });
        _folder.Write(
            $"""
            {NoAgent}User user
            Host web
              ProxyJump one
              IdentityFile ~/web
              CertificateFile ~/web-cert.pub
            Host one
              IdentityFile ~/one
              CertificateFile ~/one-cert.pub
            """,
            ".ssh",
            "config"
        );
        _folder.Write(PeerKeys.Ed25519UserFile, "web");
        _folder.Write(PeerKeys.RsaUserFile, "one");
        WriteCertificates("first", Authority);
        SshResolvedHost host = await ResolveAsync();
        SshConnectionOptions hop = Assert.Single(host.JumpHosts);
        await using SshReconnectingConnection connection = await ConnectAsync(host, jump, hop);
        var events = new ReconnectEvents(connection);
        Assert.Equal(["first Accepted"], ShowAttempts(connection.Current));

        WriteCertificates("second", LaterAuthority);
        SshConnection back = await jump.ComeBackAsync(connection, events, _clock);

        // The jump host has let the user in too, and that server takes what the later authority has signed alone.
        Assert.Equal(["second Accepted"], ShowAttempts(back));
        Assert.Equal(2, behind.Count);
        foreach (SshServerPeer web in behind)
        {
            await web.DisposeAsync();
        }

        void WriteCertificates(string name, SshPrivateKey authority)
        {
            _folder.Write(Certify(name, PeerKeys.Ed25519User.PublicKey, authority), "web-cert.pub");
            _folder.Write(Certify(name, PeerKeys.RsaUser.PublicKey, authority), "one-cert.pub");
        }
    }

    // The key alone is good enough for this server. Nobody hears of a line that is at fault now: that was said of the host as it
    // was resolved, and only the log says it later.
    [Theory(Timeout = Limit)]
    [InlineData(true, "gone", "There is no such file.")]
    [InlineData(true, "damaged", "The file holds no certificate.")]
    [InlineData(true, "closed", "It could not be read (UnauthorizedAccessException).")]
    [InlineData(false, "gone", null)]
    [InlineData(false, "damaged", "The file holds no certificate.")]
    [InlineData(false, "closed", "It could not be read (UnauthorizedAccessException).")]
    public async Task A_certificate_file_that_cannot_be_read_at_a_later_login_is_passed_over(
        bool isNamed,
        string fault,
        string? reason
    )
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, NeedsSockets);
        using SshPrivateKey held = LoginKeys.NewEd25519();
        await using var agent = new ListeningAgent(AgentPath, new ScriptedAgent(held));
        string line = isNamed ? "CertificateFile ~/key-cert.pub\n" : "";
        _folder.Write($"{Agent}User user\nIdentityFile ~/key\n{line}", ".ssh", "config");
        _folder.Write(OpenSshKeyFileTests.Aes256Ctr, "key");
        string path = _folder.Write(Certify("first", held.PublicKey, Authority), "key-cert.pub");
        bool isClosed = false;
        await using var host = new ReconnectHost(_ => new SshServerPeerOptions
        {
            UserKeys = [held.PublicKey],
            UserAuthorities = [Authority.PublicKey],
            Methods = ["publickey"],
        });
        SshResolvedHost resolved = await ResolveAsync(machine =>
            machine with
            {
                OpenFile = (name, isGuarded) =>
                    isClosed && name.EndsWith("-cert.pub", StringComparison.Ordinal)
                        ? throw new UnauthorizedAccessException("The words of the system.")
                        : machine.OpenFile(name, isGuarded),
            }
        );
        await using SshReconnectingConnection connection = await ConnectAsync(resolved, host);
        var events = new ReconnectEvents(connection);
        Assert.Equal(["first Accepted"], ShowAttempts(connection.Current));
        Assert.DoesNotContain(_logger.Lines, IsPassedOver);

        switch (fault)
        {
            case "gone":
                File.Delete(path);
                break;
            case "damaged":
                _folder.Write("no certificate\n", "key-cert.pub");
                break;
            default:
                isClosed = true;
                break;
        }

        SshConnection back = await host.ComeBackAsync(connection, events, _clock);

        Assert.Equal([" Accepted"], ShowAttempts(back));
        Assert.Empty(resolved.NotApplied);
        string[] said = [.. _logger.Lines.Where(IsPassedOver)];
        if (reason is null)
        {
            Assert.Empty(said);
        }
        else
        {
            Assert.NotEmpty(said);
            Assert.All(said, one => Assert.Contains("key-cert.pub", one, StringComparison.Ordinal));
            Assert.All(said, one => Assert.EndsWith(reason, one, StringComparison.Ordinal));
        }

        static bool IsPassedOver(string line) => line.Contains("is passed over", StringComparison.Ordinal);
    }

    // The server refuses the key, takes the password and wants the key as well: so each method has two turns in a login.
    [Fact(Timeout = Limit)]
    public async Task A_method_reads_the_files_once_in_a_login_however_often_its_turn_comes()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserKeys = [],
                Methods = ["publickey", "password"],
                RequiresAllMethods = true,
            }
        );
        int ofAgent = 0;
        int ofFiles = 0;
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Authentication =
        [
            new SshAgentAuthentication(new ScriptedAgent(PeerKeys.RsaUser)) { ReadFiles = _ => ReadAsync(ref ofAgent) },
            new SshPublicKeyAuthentication([_folder.Write(PeerKeys.Ed25519UserFile, "key")])
            {
                ReadFiles = _ => ReadAsync(ref ofFiles),
            },
            new SshPasswordAuthentication(PasswordAsync),
        ];

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        Assert.Equal(4, error.Attempts.Count(static attempt => attempt.Outcome == SshAuthenticationOutcome.Refused));
        Assert.Equal((1, 1), (ofAgent, ofFiles));

        static Task<SshLoginFiles> ReadAsync(ref int count)
        {
            count++;
            return Task.FromResult(new SshLoginFiles([], []));
        }
    }

    private static SshServerPeerOptions OnlyCertificates(int number) => OnlyCertificates(number, program: null);

    private static SshServerPeerOptions OnlyCertificates(int number, Func<PeerSession, Task>? program) =>
        new()
        {
            UserKeys = [],
            UserAuthorities = [(number == 1 ? Authority : LaterAuthority).PublicKey],
            Methods = ["publickey"],
            Program = program,
        };

    // The file of a certificate for the user "user", by whose name a test knows it again.
    private static string Certify(string name, SshPublicKey key, SshPrivateKey authority) =>
        new CertificateBuilder(key, authority) { KeyId = name }.Line("alice@desk") + "\n";

    // Each attempt as the name of its certificate, nothing for the key itself, and what came of it.
    private static string[] ShowAttempts(SshConnection? connection) =>
        [.. connection!.Info.AuthenticationAttempts.Select(static attempt => $"{attempt.CertificateId} {attempt.Outcome}")];

    private async Task<SshResolvedHost> ResolveAsync(Func<ConfigurationMachine, ConfigurationMachine>? change = null)
    {
        ConfigurationMachine machine = _folder.Machine with { Variable = name => name == "AGENT" ? AgentPath : null };
        var configuration = new SshConfiguration { Machine = change is null ? machine : change(machine) };
        SshResolvedHost host = await new SshHostResolver(configuration)
        {
            ConfirmHostKey = AcceptOnceAsync,
            Logger = _logger,
        }.ResolveAsync("web", Token);
        Assert.Empty(host.NotApplied);
        return host;
    }

    // Leads there with the first connection of the way to the host, on the clock of the test.
    private Task<SshReconnectingConnection> ConnectAsync(
        SshResolvedHost host,
        ReconnectHost server,
        SshConnectionOptions? first = null
    )
    {
        (first ?? host.Options).Route = server;
        foreach (SshConnectionOptions options in host.JumpHosts.Append(host.Options))
        {
            options.Time = _clock;
            options.KeepAliveInterval = TimeSpan.Zero;
        }

        return SshReconnectingConnection.ConnectAsync(host.Options, cancellationToken: Token);
    }
}
