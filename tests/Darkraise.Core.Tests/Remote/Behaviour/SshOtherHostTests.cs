using System.Collections.Concurrent;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote.Behaviour;

// Hosts with keys and certificates that the announced servers do not have. Each is an `sshd` of the test's own, which runs on an
// announced server and is reached through it, by the name `localhost`.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshOtherHostTests : IDisposable
{
    private const string Name = "localhost";
    private const int FirstPort = 2201;

    // The authorities of the certificates below.
    private const string Good = "authority";
    private const string Other = "other";
    private const string Rsa = "rsa";
    private const string Short = "short";

    private static readonly SshAlgorithms NoRsaAuthority = SshAlgorithms.Modern with
    {
        AuthoritySignatures = [SshSignatureAlgorithm.Ed25519],
    };

    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The key is trusted by its own line, or by the certificate over it. It is refused when the line is another host's, and when
    // the authority is another one.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_host_proves_itself_with_a_security_key(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.Certify
                + HostScripts.Serve
                + $"""
                cp ~/.ssh/authorized_keys authorized
                for name in authority other; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
                port={FirstPort}
                for type in ed25519-sk ecdsa-sk; do
                  ssh-keygen -q -t $type -w "$PROVIDER" -N '' -C "" -f $type >&2
                  certify good-$type authority $type -h -n {Name}
                  serve $port $type "HostCertificate $PWD/good-$type-cert.pub"
                  port=$((port + 1))
                done
                """
        );
        Dictionary<string, string> files = await folder.ReadAsync("*.pub");
        SshPublicKey authority = SshPublicKey.Parse(files["authority.pub"]);
        SshPublicKey other = SshPublicKey.Parse(files["other.pub"]);
        (string Type, SshSignatureAlgorithm Algorithm)[] kinds =
        [
            ("ed25519-sk", SshSignatureAlgorithm.SecurityKeyEd25519),
            ("ecdsa-sk", SshSignatureAlgorithm.SecurityKeyEcdsaNistP256),
        ];

        await EachOf.CheckAsync(kinds.Index(), kind => CheckAsync(FirstPort + kind.Index, kind.Item.Type, kind.Item.Algorithm));

        async Task CheckAsync(int port, string type, SshSignatureAlgorithm algorithm)
        {
            SshPublicKey key = SshPublicKey.Parse(files[$"{type}.pub"]);
            SshAlgorithms bare = SshAlgorithms.Modern with { HostKeys = [algorithm], HostCertificates = [] };
            SshAlgorithms certified = bare with
            {
                HostCertificates = [algorithm],
                // Else the authority would have to sign with one of the HostKeys, and its own key is no security key.
                AuthoritySignatures = [SshSignatureAlgorithm.Ed25519],
            };

            SshConnectionInfo info = await ConnectAsync($"[{Name}]:{port} {key}\n", bare);
            Assert.Equal((key, algorithm), (info.HostKey, info.HostKeyAlgorithm));
            Assert.Null(info.HostCertificate);
            Assert.Equal(HostKeyStatus.Unknown, (await RefusedAsync($"[another.example]:{port} {key}\n", bare)).Status);

            info = await ConnectAsync($"@cert-authority {Name} {authority}\n", certified);
            Assert.Equal((key, algorithm), (info.HostKey, info.HostKeyAlgorithm));
            Assert.Equal($"good-{type}", info.HostCertificate?.KeyId);
            SshHostKeyException refused = await RefusedAsync($"@cert-authority {Name} {other}\n", certified);
            Assert.Equal(HostKeyStatus.Unknown, refused.Status);
            Assert.Equal(authority, refused.Context.Certificate?.Authority);

            async Task<SshConnectionInfo> ConnectAsync(string known, SshAlgorithms policy)
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(OptionsOf(known, policy), Token);
                Assert.Equal(announced.User, await connection.AskAsync("whoami"));
                return connection.Info;
            }

            Task<SshHostKeyException> RefusedAsync(string known, SshAlgorithms policy) =>
                Assert.ThrowsAsync<SshHostKeyException>(() => SshConnection.ConnectAsync(OptionsOf(known, policy), Token));

            SshConnectionOptions OptionsOf(string known, SshAlgorithms policy)
            {
                SshConnectionOptions options = OptionsFor(announced, port, new SshJumpRoute(own));
                options.Algorithms = policy;
                options.HostKeyVerifier = HostTrust.Silent(_folder.Write(known));
                return options;
            }
        }
    }

    // An authority covers the host, and one property of its certificate is wrong. Whoever can be asked is asked about the bare
    // key and told what it is, and without anybody to ask the host is refused with the same reason. With that one property put
    // right the certificate settles it, and nobody is asked.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_that_does_not_count_is_told_to_a_person_or_ends_the_connect(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        // Each certificate, the authority that signs it and the options that do.
        (string Name, string Authority, string Options)[] certificates =
        [
            ("good", Good, $"-h -n {Name}"),
            ("stranger", Other, $"-h -n {Name}"),
            ("rsa-signed", Rsa, $"-h -n {Name}"),
            ("short-signed", Short, $"-h -n {Name}"),
            ("user", Good, $"-n {Name}"),
            ("early", Good, $"-h -n {Name} -V 20990101:21000101"),
            ("late", Good, $"-h -n {Name} -V 20200101:20200102"),
            ("elsewhere", Good, "-h -n another.example"),
            ("critical", Good, $"-h -n {Name} -O critical:here@example.org=yes"),
        ];
        string starts = string.Join(
            '\n',
            certificates.Select(
                static (each, index) =>
                    $"certify {each.Name} {each.Authority} next {each.Options}\n"
                    + $"serve {FirstPort + index} next \"HostCertificate $PWD/{each.Name}-cert.pub\""
            )
        );
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.Certify
                + HostScripts.Serve
                + """
                cp ~/.ssh/authorized_keys authorized
                for name in authority other next; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
                ssh-keygen -q -t rsa -b 3072 -N '' -C "" -f rsa
                ssh-keygen -q -t rsa -b 1024 -N '' -C "" -f short

                """
                + starts
        );
        Dictionary<string, string> files = await folder.ReadAsync("*.pub");
        SshPublicKey key = SshPublicKey.Parse(files["next.pub"]);

        (string Certificate, string Authority, SshAlgorithms Policy)[] trusted =
        [
            ("good", Good, SshAlgorithms.Modern),
            ("stranger", Other, SshAlgorithms.Modern),
            ("rsa-signed", Rsa, SshAlgorithms.Modern),
            ("short-signed", Short, SshAlgorithms.Modern with { MinimumRsaKeySize = 1024 }),
        ];
        await EachOf.CheckAsync(
            trusted,
            async each =>
            {
                var asked = new ConcurrentQueue<HostKeyPrompt>();
                SshConnectionInfo info = await ConnectAsync(each.Certificate, each.Authority, each.Policy, asked);
                Assert.Equal(each.Certificate, info.HostCertificate?.KeyId);
                Assert.Empty(asked);
            }
        );

        (string Certificate, string Authority, SshAlgorithms Policy, HostCertificateProblem Problem, string Words)[] failing =
        [
            (
                "stranger",
                Good,
                SshAlgorithms.Modern,
                HostCertificateProblem.UntrustedAuthority,
                "an authority that is not trusted"
            ),
            ("rsa-signed", Rsa, NoRsaAuthority, HostCertificateProblem.AlgorithmNotAllowed, "in a way that is not allowed here"),
            (
                "short-signed",
                Short,
                SshAlgorithms.Modern,
                HostCertificateProblem.AlgorithmNotAllowed,
                "in a way that is not allowed here"
            ),
            ("user", Good, SshAlgorithms.Modern, HostCertificateProblem.NotForHosts, "it is the certificate of a user"),
            ("early", Good, SshAlgorithms.Modern, HostCertificateProblem.NotYetValid, "it is not valid before 20"),
            ("late", Good, SshAlgorithms.Modern, HostCertificateProblem.Expired, "it was valid until 2020-01-0"),
            ("elsewhere", Good, SshAlgorithms.Modern, HostCertificateProblem.WrongHost, "it is not for a host of this name"),
            ("critical", Good, SshAlgorithms.Modern, HostCertificateProblem.CriticalOption, "it holds a critical option"),
        ];
        await EachOf.CheckAsync(
            failing,
            async each =>
            {
                var asked = new ConcurrentQueue<HostKeyPrompt>();
                SshConnectionInfo info = await ConnectAsync(each.Certificate, each.Authority, each.Policy, asked);
                HostKeyPrompt question = Assert.Single(asked);
                Assert.Equal((HostKeyStatus.Unknown, each.Problem), (question.Status, question.CertificateProblem));
                Assert.Equal(key, question.Context.Key);
                Assert.Equal(each.Certificate, question.Context.Certificate?.KeyId);
                Assert.Equal(key, info.HostKey);
                Assert.Null(info.HostCertificate);

                SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
                    ConnectAsync(each.Certificate, each.Authority, each.Policy, asked: null)
                );
                Assert.Equal(HostKeyStatus.Unknown, refused.Status);
                Assert.Contains("the certificate it has shown does not count", refused.Message, StringComparison.Ordinal);
                Assert.Contains(each.Words, refused.Message, StringComparison.Ordinal);
            }
        );

        async Task<SshConnectionInfo> ConnectAsync(
            string certificate,
            string authority,
            SshAlgorithms policy,
            ConcurrentQueue<HostKeyPrompt>? asked
        )
        {
            int port = FirstPort + Array.FindIndex(certificates, each => each.Name == certificate);
            KnownHostsFile file = _folder.Write($"@cert-authority {Name} {files[$"{authority}.pub"].TrimEnd()}\n");
            SshConnectionOptions options = OptionsFor(announced, port, new SshJumpRoute(own));
            options.Algorithms = policy;
            options.HostKeyVerifier = asked is null ? HostTrust.Silent(file) : HostTrust.Asking(file, asked);
            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
            Assert.Equal(announced.User, await connection.AskAsync("whoami"));
            return connection.Info;
        }
    }

    // The certificate is judged once for a connection. Its time runs out while the connection is up, new keys come after that,
    // and the connection goes on. The next connect finds it expired.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task New_keys_come_after_the_time_of_the_certificate_has_run_out(string server)
    {
        // More than one set of keys is good for below.
        const int Length = 3 * 1024 * 1024;
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.Certify
                + HostScripts.Serve
                + $"""
                cp ~/.ssh/authorized_keys authorized
                for name in authority next; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
                cut -d' ' -f1,2 authority.pub
                certify brief authority next -h -n {Name} -V always:+10s
                serve {FirstPort} next "HostCertificate $PWD/brief-cert.pub"
                """
        );
        KnownHostsFile file = _folder.Write($"@cert-authority {Name} {programs.Output}\n");
        var newKeys = new MatchingLines(LogLevel.Debug, "has new keys.");
        SshConnectionOptions options = OptionsFor(announced, FirstPort, new SshJumpRoute(own));
        options.HostKeyVerifier = HostTrust.Silent(file);
        options.RekeyAfterBytes = 1024 * 1024;
        options.Logger = newKeys;

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        DateTimeOffset end = Assert.NotNull(connection.Info.HostCertificate?.ValidBefore);
        TimeSpan left = end - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(100);
        await Task.Delay(left > TimeSpan.Zero ? left : TimeSpan.Zero, Token);
        await newKeys.NextAsync();
        Assert.Equal(0, newKeys.Count);
        Assert.True(DateTimeOffset.UtcNow > end);

        string bytes = await connection.AskAsync(
            $"head -c {Length.ToString(CultureInfo.InvariantCulture)} /dev/zero | tr '\\0' x"
        );
        Assert.Equal(Length, bytes.Length);
        await newKeys.NextAsync();
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));

        var asked = new ConcurrentQueue<HostKeyPrompt>();
        options.HostKeyVerifier = HostTrust.Asking(file, asked);
        await using SshConnection late = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal(HostCertificateProblem.Expired, Assert.Single(asked).CertificateProblem);
    }

    // Each host has an authority of its own, and nobody is asked. When a known authority is another one, that host is refused, and
    // the exception names it.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_jump_host_and_the_host_behind_it_each_show_their_certificate(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        SshPublicKey first = await HostTrust.ReadAuthorityAsync(announced);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await using HostPrograms programs = await folder.StartAsync(
            HostScripts.Certify
                + HostScripts.Serve
                + $"""
                cp ~/.ssh/authorized_keys authorized
                for name in authority next; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
                cut -d' ' -f1,2 authority.pub
                certify behind authority next -h -n {Name}
                serve {FirstPort} next "HostCertificate $PWD/behind-cert.pub"
                """
        );
        SshPublicKey second = SshPublicKey.Parse(programs.Output);

        await using (SshConnection jumpHost = await SshConnection.ConnectAsync(JumpOptions(first, second), Token))
        {
            Assert.Equal(first, jumpHost.Info.HostCertificate?.Authority);
        }

        await using (SshConnection connection = await SshConnection.ConnectAsync(Options(first, second), Token))
        {
            Assert.Equal(second, connection.Info.HostCertificate?.Authority);
            Assert.Equal("behind", connection.Info.HostCertificate?.KeyId);
            Assert.Equal(announced.User, await connection.AskAsync("whoami"));
        }

        Assert.Equal(announced.Endpoint, await RefusedAsync(second, second));
        Assert.Equal(new RemoteEndpoint(Name, FirstPort), await RefusedAsync(first, first));

        async Task<RemoteEndpoint> RefusedAsync(SshPublicKey ofJumpHost, SshPublicKey ofHost)
        {
            SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
                SshConnection.ConnectAsync(Options(ofJumpHost, ofHost), Token)
            );
            Assert.Equal(HostKeyStatus.Unknown, refused.Status);
            Assert.NotNull(refused.Context.Certificate);
            return refused.Context.Endpoint;
        }

        SshConnectionOptions Options(SshPublicKey ofJumpHost, SshPublicKey ofHost)
        {
            SshConnectionOptions jump = JumpOptions(ofJumpHost, ofHost);
            SshConnectionOptions options = OptionsFor(announced, FirstPort, new SshJumpRoute(jump));
            options.HostKeyVerifier = jump.HostKeyVerifier;
            return options;
        }

        SshConnectionOptions JumpOptions(SshPublicKey ofJumpHost, SshPublicKey ofHost)
        {
            SshConnectionOptions options = announced.ConnectOptions();
            options.HostKeyVerifier = HostTrust.Silent(
                _folder.Write($"@cert-authority {announced.Endpoint.Host} {ofJumpHost}\n@cert-authority {Name} {ofHost}\n")
            );
            return options;
        }
    }

    public void Dispose() => _folder.Dispose();

    // The user logs in with the key file, which `authorized` names there too.
    private static SshConnectionOptions OptionsFor(RemoteServer announced, int port, SshJumpRoute route)
    {
        SshConnectionOptions options = (announced with { Endpoint = new RemoteEndpoint(Name, port) }).ConnectOptions();
        options.Route = route;
        return options;
    }
}
