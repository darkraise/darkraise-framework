using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Authentication;
using Darkraise.Tests.Remote.Ssh.Configuration;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// The certificates and the security keys of a host's files: which are read, which methods get them, and what is said of a
// certificate that is of no use.
public sealed class SshHostResolverCertificateTests : IDisposable
{
    private const int Limit = 60_000;
    private const string KeyFile = "/home/alice/.ssh/id_ed25519";

    private static readonly SshPrivateKey Authority = PeerKeys.EcdsaP256Host;

    private readonly ConfigurationFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    // The home directory has the key id_ed25519 with a certificate beside it. Each certificate has a name.
    [Fact]
    public async Task Every_method_gets_the_certificates_of_the_lines_or_those_beside_the_key_files()
    {
        const string Own = "agent with ed25519, agent, files";
        const string WithOther = "agent with ed25519 other, agent, files";
        (string Lines, string Methods, string Certificates, string Reported)[] rows =
        [
            ("", "agent with ed25519, agent, own files", "beside", ""),
            ("IdentityFile /keys/deploy", "agent with rsa, agent, own files", "deploy", ""),
            (
                "IdentityFile /keys/deploy\nIdentityFile ~/.ssh/id_ed25519",
                "agent with rsa ed25519, agent, own files",
                "deploy beside",
                ""
            ),
            ("IdentityFile none", "agent", "", ""),
            // The certificate says whose it is where the key file does not, or is not there.
            ("IdentityFile /keys/closed", "agent with other, agent, own files", "closed", ""),
            ("IdentityFile /keys/alone", "agent with p256, agent", "alone", ""),
            // A line takes the place of what lies beside the files.
            ("CertificateFile /keys/named", WithOther, "named", ""),
            ("CertificateFile /keys/named\nCertificateFile /keys/again", WithOther, "named again", ""),
            ("CertificateFile /keys/again\nCertificateFile /keys/again", Own, "again", ""),
            ("CertificateFile none", Own, "", ""),
            ("CertificateFile none\nCertificateFile /keys/again", Own, "again", ""),
            ("CertificateFile ${UNSET}", Own, "", "web CertificateFile ${UNSET}"),
            ("CertificateFile /keys/missing", Own, "", "web CertificateFile /keys/missing"),
            ("CertificateFile /keys/hosts\nCertificateFile /keys/again", Own, "again", "web CertificateFile /keys/hosts"),
            // The agent may hold a key that no file is there for.
            ("IdentityFile none\nCertificateFile /keys/named", "agent with other, agent", "named", ""),
            ("IdentitiesOnly yes", "agent with ed25519, own files", "beside", ""),
            ("IdentitiesOnly yes\nCertificateFile /keys/named", "agent with ed25519 other, files", "named", ""),
            ("IdentityAgent none", "own files", "", ""),
            ("PubkeyAuthentication no\nCertificateFile /keys/missing", "", "", ""),
        ];
        (string Path, string Content)[] files =
        [
            (KeyFile, PeerKeys.Ed25519UserFile),
            ($"{KeyFile}-cert.pub", Certify("beside", LoginKeys.Ed25519.PublicKey)),
            ("/keys/deploy", PeerKeys.RsaUserFile),
            ("/keys/deploy-cert.pub", Certify("deploy", LoginKeys.Rsa.PublicKey)),
            ("/keys/closed", "no key\n"),
            ("/keys/closed-cert.pub", Certify("closed", LoginKeys.Other.PublicKey)),
            ("/keys/alone-cert.pub", Certify("alone", LoginKeys.P256.PublicKey)),
            ("/keys/named", Certify("named", LoginKeys.Other.PublicKey)),
            ("/keys/again", $"# of the desk\r\n\r\n {Certify("again", LoginKeys.Ed25519.PublicKey)}"),
            ("/keys/hosts", Certify("hosts", LoginKeys.Ed25519.PublicKey, role: 2)),
        ];
        List<string> wrong = [];
        foreach ((string lines, string expected, string certificates, string reported) in rows)
        {
            var machine = new FakeMachine(lines);
            foreach ((string path, string content) in files)
            {
                machine.Write(path, content);
            }

            SshResolvedHost host = await machine.ResolveAsync();

            (string methods, string names) = await DescribeAsync(host.Options.Authentication);
            string found = string.Join('\n', ShowLines(host.NotApplied));
            if (methods != expected || names != certificates || found != reported)
            {
                wrong.Add($"{lines}: <{methods}>, <{names}> and <{found}>");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task What_is_wrong_with_a_certificate_is_said_of_the_line_that_names_it()
    {
        List<string> wrong = [];
        foreach ((string? content, string reason) in Useless())
        {
            // The certificate beside the key file does not stand in for the one that is named.
            var machine = new FakeMachine("CertificateFile /keys/one") { Limits = new RemoteLimits { MaxKeyFileLength = 4_096 } };
            machine.Write(KeyFile, PeerKeys.Ed25519UserFile);
            machine.Write($"{KeyFile}-cert.pub", Certify("beside", LoginKeys.Ed25519.PublicKey));
            if (content is not null)
            {
                machine.Write("/keys/one", content);
            }

            SshResolvedHost host = await machine.ResolveAsync();

            string certificates = (await DescribeAsync(host.Options.Authentication)).Certificates;
            string lines = string.Join('\n', ShowLines(host.NotApplied));
            string found = string.Join('\n', host.NotApplied.Select(static one => one.Reason));
            if (
                certificates.Length > 0
                || lines != "web CertificateFile /keys/one"
                || !found.Contains(reason, StringComparison.Ordinal)
                || found.Any(char.IsControl)
            )
            {
                wrong.Add($"{reason}: <{certificates}>, <{lines}> and <{found}>");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // Nobody has named the file, so no line is at fault, and the key is as good as without it.
    [Fact]
    public async Task A_certificate_beside_a_key_file_that_is_of_no_use_is_only_logged()
    {
        (string? Content, string Reason)[] rows =
        [
            .. Useless(),
            (Certify("another", LoginKeys.Rsa.PublicKey), "It certifies another key."),
        ];
        List<string> wrong = [];
        foreach ((string? content, string reason) in rows)
        {
            var machine = new FakeMachine { Limits = new RemoteLimits { MaxKeyFileLength = 4_096 } };
            machine.Write(KeyFile, PeerKeys.Ed25519UserFile);
            if (content is not null)
            {
                machine.Write($"{KeyFile}-cert.pub", content);
            }

            SshResolvedHost host = await machine.ResolveAsync();

            string logged = string.Join('\n', LoggedOfCertificates(machine));
            (string methods, string certificates) = await DescribeAsync(host.Options.Authentication);
            bool isRight = content is null
                ? logged.Length == 0
                : logged.StartsWith($"The certificate file {KeyFile}-cert.pub is passed over. ", StringComparison.Ordinal)
                    && logged.Contains(reason, StringComparison.Ordinal)
                    && !logged.Any(char.IsControl);
            if (!isRight || (methods, certificates) != ("agent with ed25519, agent, own files", "") || host.NotApplied.Count > 0)
            {
                wrong.Add($"{reason}: <{methods}>, <{certificates}> and <{logged}>");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // The words of the system are not quoted, because they are in the user's language and may name anything.
    [Fact]
    public async Task A_certificate_that_the_system_does_not_open_is_as_good_as_none()
    {
        const string Words = "It could not be read (UnauthorizedAccessException).";
        foreach (string line in new[] { "", "CertificateFile /keys/one-cert.pub" })
        {
            var machine = new FakeMachine(line);
            machine.Write(KeyFile, PeerKeys.Ed25519UserFile);
            Func<string, bool, Stream?> open = machine.Machine.OpenFile;
            machine.Machine = machine.Machine with
            {
                OpenFile = (path, isGuarded) =>
                    path is KeyFile + "-cert.pub" or "/keys/one-cert.pub"
                        ? throw new UnauthorizedAccessException("The words of the system.")
                        : open(path, isGuarded),
            };

            SshResolvedHost host = await machine.ResolveAsync();

            string[] expected = line.Length > 0 ? [Words] : [];
            Assert.Equal(expected, host.NotApplied.Select(static one => one.Reason).ToArray());
            string[] logged = line.Length > 0 ? [] : [$"The certificate file {KeyFile}-cert.pub is passed over. {Words}"];
            Assert.Equal(logged, LoggedOfCertificates(machine));
            string files = line.Length > 0 ? "files" : "own files";
            Assert.Equal(($"agent with ed25519, agent, {files}", ""), await DescribeAsync(host.Options.Authentication));
        }
    }

    [Fact]
    public async Task A_path_is_logged_so_that_it_moves_no_cursor()
    {
        const string KeyPath = "/keys/a\e[2J";
        var machine = new FakeMachine($"IdentityFile \"{KeyPath}\"\n");
        machine.Write(KeyPath, PeerKeys.Ed25519UserFile);
        machine.Write($"{KeyPath}-cert.pub", "no certificate\n");

        await machine.ResolveAsync();

        string line = Assert.Single(LoggedOfCertificates(machine));
        Assert.Contains(@"/keys/a\u001B[2J-cert.pub", line, StringComparison.Ordinal);
        Assert.DoesNotContain("\e", line, StringComparison.Ordinal);
    }

    // The names and their order are those of OpenSSH.
    [Fact]
    public async Task Without_a_line_the_files_of_security_keys_are_looked_for_too()
    {
        var machine = new FakeMachine();
        machine.Write("/home/alice/.ssh/id_ed25519_sk", OpenSshKeyFileTests.SecurityKeyFile(OpenSshKeyFileTests.SkEd25519, true));
        machine.Write("/home/alice/.ssh/id_ed25519", PeerKeys.Ed25519UserFile);
        machine.Write("/home/alice/.ssh/id_ecdsa_sk", OpenSshKeyFileTests.SecurityKeyFile(OpenSshKeyFileTests.SkP256, false));
        machine.Write("/home/alice/.ssh/id_ecdsa", OpenSshKeyFileTests.P256);
        machine.Write("/home/alice/.ssh/id_rsa", PeerKeys.RsaUserFile);

        SshResolvedHost host = await machine.ResolveAsync();

        const string Keys = $"rsa file-p256 {OpenSshKeyFileTests.SkP256} ed25519 {OpenSshKeyFileTests.SkEd25519}";
        Assert.Equal(($"agent with {Keys}, agent, own files", ""), await DescribeAsync(host.Options.Authentication));
    }

    // Such a file holds the name of a key that only an agent reaches. The login gets it too, and says what to do when no agent has
    // the key.
    [Fact]
    public async Task The_file_of_a_security_key_picks_a_key_of_the_agent()
    {
        const string Ed25519 = OpenSshKeyFileTests.SkEd25519;
        const string P256 = OpenSshKeyFileTests.SkP256;
        SshPublicKey device = SshPublicKey.Parse(OpenSshKey.SecurityKeyEd25519.Line);
        (string Path, string Methods, string Certificates)[] rows =
        [
            ("/keys/open", $"agent with {P256}, agent, own files", ""),
            ("/keys/locked", $"agent with {Ed25519}, agent, own files", ""),
            ("/keys/shown", $"agent with {P256}, agent", ""),
            ("/keys/shown.pub", $"agent with {P256}, agent", ""),
            ("/keys/certified", $"agent with {Ed25519}, agent, own files", "certified"),
            ("/keys/alone", $"agent with {Ed25519}, agent", "alone"),
        ];
        List<string> wrong = [];
        foreach ((string path, string expected, string certificates) in rows)
        {
            var machine = new FakeMachine($"IdentityFile {path}");
            machine.Write("/keys/open", OpenSshKeyFileTests.SecurityKeyFile(P256, false));
            machine.Write("/keys/locked", OpenSshKeyFileTests.SecurityKeyFile(Ed25519, true));
            machine.Write("/keys/shown.pub", $"{OpenSshKey.SecurityKeyP256.Line} alice@desk\n");
            machine.Write("/keys/certified", OpenSshKeyFileTests.SecurityKeyFile(Ed25519, true));
            machine.Write("/keys/certified-cert.pub", Certify("certified", device));
            machine.Write("/keys/alone-cert.pub", Certify("alone", device));

            SshResolvedHost host = await machine.ResolveAsync();

            (string methods, string names) = await DescribeAsync(host.Options.Authentication);
            if (methods != expected || names != certificates || host.NotApplied.Count > 0)
            {
                wrong.Add($"{path}: <{methods}> and <{names}>, not applied {host.NotApplied.Count}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // Whoever lets a program run in batch mode may still sit in front of the key.
    [Theory]
    [InlineData("", 2)]
    [InlineData("BatchMode yes", 2)]
    [InlineData("IdentitiesOnly yes", 1)]
    public async Task Whoever_waits_for_a_security_key_hears_of_every_key_of_the_agent(string line, int count)
    {
        var machine = new FakeMachine(line);
        machine.Write(KeyFile, PeerKeys.Ed25519UserFile);
        Action<SshSecurityKeyWait> wait = static _ => { };
        var configuration = new SshConfiguration { Machine = machine.Machine };

        SshResolvedHost told = await new SshHostResolver(configuration) { SecurityKeyWait = wait }.ResolveAsync("web", Token);
        SshResolvedHost silent = await new SshHostResolver(configuration).ResolveAsync("web", Token);

        SshAgentAuthentication[] methods = [.. told.Options.Authentication.OfType<SshAgentAuthentication>()];
        Assert.Equal(count, methods.Length);
        Assert.All(methods, method => Assert.Same(wait, method.SecurityKeyWait));
        Assert.All(
            silent.Options.Authentication.OfType<SshAgentAuthentication>(),
            static method => Assert.Null(method.SecurityKeyWait)
        );
    }

    // The key is in the agent and, encrypted, in its file. The server takes nothing but a certificate.
    [Fact(Timeout = Limit)]
    public async Task The_certificate_beside_a_key_file_goes_with_the_key_of_the_agent_and_nobody_is_asked()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
        using SshPrivateKey held = LoginKeys.NewEd25519();
        string path = _folder.PathOf("a");
        await using var agent = new ListeningAgent(path, new ScriptedAgent(held));
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserKeys = [],
                UserAuthorities = [Authority.PublicKey],
                Methods = ["publickey"],
            }
        );
        _folder.Write("User user\nIdentityAgent $AGENT\nIdentityFile ~/locked\n", ".ssh", "config");
        _folder.Write(OpenSshKeyFileTests.Aes256Ctr, "locked");
        _folder.Write(Certify("of the desk", held.PublicKey), "locked-cert.pub");
        List<string> asked = [];
        var resolver = new SshHostResolver(MakeConfiguration(path))
        {
            ConfirmHostKey = AcceptOnceAsync,
            AskPassphrase = (request, _) =>
            {
                asked.Add(request.Path);
                return ValueTask.FromResult<RemoteSecret?>(null);
            },
        };

        await using SshConnection connection = await ConnectAsync(resolver, peer);

        Assert.Empty(asked);
        SshAuthenticationAttempt attempt = connection.Info.AuthenticationAttempts[^1];
        Assert.Equal(SshAuthenticationOutcome.Accepted, attempt.Outcome);
        Assert.Equal("of the desk", attempt.CertificateId);
        Assert.Equal(held.PublicKey.Fingerprint, attempt.KeyFingerprint);
    }

    [Fact(Timeout = Limit)]
    public async Task A_security_key_that_a_file_names_signs_in_the_agent_and_the_application_is_told()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
        using SshPrivateKey device = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519);
        string path = _folder.PathOf("a");
        await using var agent = new ListeningAgent(path, new ScriptedAgent(PeerKeys.RsaUser) { OtherKeys = [device] });
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { UserKeys = [device.PublicKey], Methods = ["publickey"] }
        );
        _folder.Write("User user\nIdentityAgent $AGENT\nIdentityFile ~/device\n", ".ssh", "config");
        _folder.Write($"{device.PublicKey}\n", "device.pub");
        List<SshSecurityKeyWait> waits = [];
        var resolver = new SshHostResolver(MakeConfiguration(path))
        {
            ConfirmHostKey = AcceptOnceAsync,
            SecurityKeyWait = waits.Add,
        };

        await using SshConnection connection = await ConnectAsync(resolver, peer);

        SshSecurityKeyWait wait = Assert.Single(waits);
        Assert.Equal(device.PublicKey, wait.Key);
        Assert.Equal(new RemoteEndpoint("web", 22), wait.Endpoint);
        Assert.Equal("user", wait.UserName);
        Assert.True(wait.Completion.IsCompletedSuccessfully);
    }

    // An ECDSA authority has certified the Ed25519 key of the host. The list of HostKeyAlgorithms names the types of the host's
    // keys and says nothing about whoever signs the certificates.
    [Theory(Timeout = Limit)]
    [InlineData("", "")]
    [InlineData("HostKeyAlgorithms ssh-ed25519,ssh-ed25519-cert-v01@openssh.com", "")]
    [InlineData("HostKeyAlgorithms *-cert-v01@openssh.com", "")]
    [InlineData("CASignatureAlgorithms ecdsa-sha2-nistp256", "")]
    [InlineData("CASignatureAlgorithms ssh-ed25519", "AlgorithmNotAllowed")]
    [InlineData("HostKeyAlgorithms ssh-ed25519", "Missing")]
    public async Task A_host_is_trusted_by_a_certificate_as_far_as_the_lines_allow(string line, string problem)
    {
        SshCertificate certificate = new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, Authority)
        {
            Role = 2,
            Principals = ["web"],
        }.Certificate();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { HostCertificates = [certificate] });
        _folder.Write($"{NoAgent}User user\nGlobalKnownHostsFile none\n{line}\n", ".ssh", "config");
        _folder.Write(PeerKeys.Ed25519UserFile, ".ssh", "id_ed25519");
        _folder.Write($"@cert-authority web {Authority.PublicKey}\n", ".ssh", "known_hosts");
        List<HostKeyPrompt> prompts = [];
        SshHostResolver resolver = _folder.MakeResolver(
            (prompt, _) =>
            {
                prompts.Add(prompt);
                return ValueTask.FromResult(HostKeyAnswer.Reject);
            }
        );

        if (problem.Length > 0)
        {
            await Assert.ThrowsAsync<SshHostKeyException>(() => ConnectAsync(resolver, peer));
            Assert.Equal(problem, Assert.Single(prompts).CertificateProblem.ToString());
            return;
        }

        await using SshConnection connection = await ConnectAsync(resolver, peer);

        Assert.Empty(prompts);
        Assert.NotNull(connection.Info.HostCertificate);
        Assert.True(connection.Info.HostCertificate.Blob.Span.SequenceEqual(certificate.Blob.Span));
    }

    // An old PEM file does not show its key, so only the certificate beside it says which one it holds. Without an agent the
    // passphrase is asked for once the server has said that it takes the certificate, and with one never.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_old_key_file_with_a_certificate_beside_it_asks_nobody_before_the_server_has_judged(bool isInAgent)
    {
        Assert.SkipUnless(!isInAgent || Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
        using SshPrivateKey held = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(OpenSshKeyFileTests.P256));
        string path = _folder.PathOf("a");
        await using ListeningAgent? agent = isInAgent ? new ListeningAgent(path, new ScriptedAgent(held)) : null;
        bool hasJudged = false;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserKeys = [],
                UserAuthorities = [Authority.PublicKey],
                Methods = ["publickey"],
                Outgoing = payload =>
                {
                    hasJudged |= payload.Span[0] == SshMessage.UserAuthReply60;
                    return [payload];
                },
            }
        );
        string lines = isInAgent ? "IdentityAgent $AGENT\nIdentitiesOnly yes\n" : NoAgent;
        _folder.Write($"{lines}User user\nIdentityFile ~/old\n", ".ssh", "config");
        _folder.Write(PemKeyFileTests.P256Sec1Locked, "old");
        _folder.Write(Certify("of the desk", held.PublicKey), "old-cert.pub");
        List<bool> asked = [];
        var resolver = new SshHostResolver(MakeConfiguration(path))
        {
            ConfirmHostKey = AcceptOnceAsync,
            AskPassphrase = (_, _) =>
            {
                asked.Add(hasJudged);
                return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase));
            },
        };

        await using SshConnection connection = await ConnectAsync(resolver, peer);

        Assert.Equal(isInAgent ? [] : [true], asked);
        Assert.Equal(["of the desk Accepted"], ShowAttempts(connection.Info.AuthenticationAttempts));
    }

    // The file beside an old PEM file is left over from a security key. It names no key of this file, and so it hides neither the
    // file nor the certificate over the key that the file does hold. A file that nobody could read may be the security key's.
    [Fact]
    public async Task A_stale_public_file_of_a_security_key_keeps_no_key_file_out()
    {
        SshPublicKey key = SshPublicKey.Parse(OpenSshKeyFileTests.P256Public);
        (bool HasCertificate, bool IsReadable, string Methods, string Certificates)[] rows =
        [
            (false, true, "agent, own files", ""),
            (true, true, "agent with file-p256, agent, own files", "beside"),
            (false, false, "agent with sk-ed25519, agent, own files", ""),
        ];
        foreach ((bool hasCertificate, bool isReadable, string methods, string certificates) in rows)
        {
            var machine = new FakeMachine("IdentityFile /keys/old");
            machine.Write("/keys/old", PemKeyFileTests.P256Sec1Locked);
            machine.Write("/keys/old.pub", $"{LoginKeys.SkEd25519.PublicKey}\n");
            if (hasCertificate)
            {
                machine.Write("/keys/old-cert.pub", Certify("beside", key));
            }

            Func<string, bool, Stream?> open = machine.Machine.OpenFile;
            machine.Machine = machine.Machine with
            {
                OpenFile = (path, isGuarded) =>
                    path == "/keys/old" && !isReadable ? throw new UnauthorizedAccessException() : open(path, isGuarded),
            };

            SshResolvedHost host = await machine.ResolveAsync();

            Assert.Equal((methods, certificates), await DescribeAsync(host.Options.Authentication));
            Assert.Empty(host.NotApplied);
        }
    }

    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_file_of_a_security_key_that_no_agent_has_says_what_to_do_without_a_question(bool isEncrypted)
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Methods = ["publickey"] });
        _folder.Write($"{NoAgent}User user\n", ".ssh", "config");
        byte[] file = OpenSshKeyFileTests.SecurityKeyFile(LoginKeys.SkEd25519.PublicKey.Blob.ToArray(), isEncrypted);
        _folder.Write(Encoding.ASCII.GetString(file), ".ssh", "id_ed25519_sk");
        int asked = 0;
        var resolver = new SshHostResolver(MakeConfiguration(""))
        {
            ConfirmHostKey = AcceptOnceAsync,
            AskPassphrase = (_, _) =>
            {
                asked++;
                return ValueTask.FromResult<RemoteSecret?>(null);
            },
        };

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            ConnectAsync(resolver, peer)
        );

        SshAuthenticationAttempt attempt = Assert.Single(error.Attempts);
        Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
        Assert.Equal(LoginKeys.SkEd25519.PublicKey.Fingerprint, attempt.KeyFingerprint);
        Assert.Contains("ssh-add", attempt.WhyNotTried, StringComparison.Ordinal);
        Assert.Equal(0, asked);
    }

    // The resolver makes two methods over one agent, and the key is in both.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_the_agent_declined_is_asked_for_once_and_logs_in_from_its_file()
    {
        const byte Failure = 5;
        const byte SignRequest = 13;
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
        string path = _folder.PathOf("a");
        var keys = new ScriptedAgent(PeerKeys.Ed25519User)
        {
            Answers = static request => request.Span[0] == SignRequest ? [Failure] : null,
        };
        await using var agent = new ListeningAgent(path, keys);
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Methods = ["publickey"] });
        _folder.Write("User user\nIdentityAgent $AGENT\n", ".ssh", "config");
        _folder.Write(PeerKeys.Ed25519UserFile, ".ssh", "id_ed25519");
        var resolver = new SshHostResolver(MakeConfiguration(path)) { ConfirmHostKey = AcceptOnceAsync };

        await using SshConnection connection = await ConnectAsync(resolver, peer);

        Assert.Equal(1, keys.Requests.Count(static request => request[0] == SignRequest));
        Assert.Equal([" NotSigned", " Accepted"], ShowAttempts(connection.Info.AuthenticationAttempts));
    }

    // Both servers take nothing but a certificate. That of the jump host is over a security key, which has to be touched for it.
    [Fact(Timeout = Limit)]
    public async Task A_jump_host_has_its_own_certificates_and_says_when_its_security_key_waits()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
        string path = _folder.PathOf("a");
        await using var agent = new ListeningAgent(path, new ScriptedAgent(LoginKeys.SkEd25519));
        await using var web = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserKeys = [],
                UserAuthorities = [Authority.PublicKey],
                Methods = ["publickey"],
            }
        );
        await using var jump = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserKeys = [],
                UserAuthorities = [Authority.PublicKey],
                Methods = ["publickey"],
                Program = session => SshJumpRouteTests.LeadAsync(session, web),
            }
        );
        _folder.Write(
            """
            User user
            IdentityAgent $AGENT
            Host web
              ProxyJump one
              IdentityFile ~/own
            Host one
              IdentityFile ~/device
            """,
            ".ssh",
            "config"
        );
        _folder.Write(PeerKeys.Ed25519UserFile, "own");
        _folder.Write(Certify("for web", PeerKeys.Ed25519User.PublicKey), "own-cert.pub");
        _folder.Write($"{LoginKeys.SkEd25519.PublicKey}\n", "device.pub");
        _folder.Write(Certify("for one", LoginKeys.SkEd25519.PublicKey), "device-cert.pub");
        List<SshSecurityKeyWait> waits = [];
        var resolver = new SshHostResolver(MakeConfiguration(path))
        {
            ConfirmHostKey = AcceptOnceAsync,
            SecurityKeyWait = waits.Add,
        };
        SshResolvedHost host = await resolver.ResolveAsync("web", Token);
        SshConnectionOptions hop = Assert.Single(host.JumpHosts);
        hop.Route = jump.Route;

        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, Token);

        Assert.Equal("for one", (await DescribeAsync(hop.Authentication)).Certificates);
        Assert.Equal("for web", (await DescribeAsync(host.Options.Authentication)).Certificates);
        Assert.Equal(new RemoteEndpoint("one", 22), Assert.Single(waits).Endpoint);
        Assert.Equal("for web", connection.Info.AuthenticationAttempts[^1].CertificateId);
    }

    [Fact(Timeout = Limit)]
    public async Task A_PuTTY_file_logs_in_with_the_certificate_that_it_stores()
    {
        SshPublicKey key = SshPublicKey.FromBlob(new PuttyKeyFileTests.Parts().PublicBlob);
        byte[] file = new PuttyKeyFileTests.Parts
        {
            Algorithm = "ssh-ed25519-cert-v01@openssh.com",
            PublicBlob = SshCertificate.Parse(Certify("stored", key)).Blob.ToArray(),
            Passphrase = Encoding.UTF8.GetBytes(OpenSshKeyFileTests.Passphrase),
        }.Write();
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserKeys = [],
                UserAuthorities = [Authority.PublicKey],
                Methods = ["publickey"],
            }
        );
        _folder.Write($"{NoAgent}User user\nIdentityFile ~/key.ppk\n", ".ssh", "config");
        _folder.Write(Encoding.ASCII.GetString(file), "key.ppk");
        int asked = 0;
        var resolver = new SshHostResolver(MakeConfiguration(""))
        {
            ConfirmHostKey = AcceptOnceAsync,
            AskPassphrase = (_, _) =>
            {
                asked++;
                return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase));
            },
        };

        await using SshConnection connection = await ConnectAsync(resolver, peer);

        Assert.Equal(["stored Accepted"], ShowAttempts(connection.Info.AuthenticationAttempts));
        Assert.Equal(1, asked);
    }

    // The server takes the certificate and the key, so what is offered is the choice of the line alone.
    [Theory(Timeout = Limit)]
    [InlineData("", "beside Accepted")]
    [InlineData("PubkeyAcceptedAlgorithms *-cert-v01@openssh.com", "beside Accepted")]
    [InlineData("PubkeyAcceptedAlgorithms ssh-ed25519", "beside NotTried, Accepted")]
    [InlineData("PubkeyAcceptedAlgorithms ecdsa-*,ssh-ed25519", "beside NotTried, Accepted")]
    public async Task A_login_uses_a_certificate_as_far_as_the_lines_allow(string line, string expected)
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { UserAuthorities = [Authority.PublicKey] });
        _folder.Write($"{NoAgent}User user\n{line}\n", ".ssh", "config");
        _folder.Write(PeerKeys.Ed25519UserFile, ".ssh", "id_ed25519");
        _folder.Write(Certify("beside", PeerKeys.Ed25519User.PublicKey), ".ssh", "id_ed25519-cert.pub");

        await using SshConnection connection = await ConnectAsync(_folder.MakeResolver(AcceptOnceAsync), peer);

        Assert.Equal(expected, string.Join(",", ShowAttempts(connection.Info.AuthenticationAttempts)));
    }

    // The two sides have nothing in common then, so nobody is asked about a key.
    [Fact(Timeout = Limit)]
    public async Task A_host_without_a_certificate_is_not_reached_where_the_lines_take_nothing_else()
    {
        await using var peer = new SshServerPeer();
        _folder.Write($"{NoAgent}User user\nHostKeyAlgorithms *-cert-v01@openssh.com\n", ".ssh", "config");
        _folder.Write(PeerKeys.Ed25519UserFile, ".ssh", "id_ed25519");
        int asked = 0;
        SshHostResolver resolver = _folder.MakeResolver(
            (_, _) =>
            {
                asked++;
                return ValueTask.FromResult(HostKeyAnswer.AcceptOnce);
            }
        );

        RemoteProtocolException error = await Assert.ThrowsAnyAsync<RemoteProtocolException>(() => ConnectAsync(resolver, peer));

        Assert.Contains("host key", error.Message, StringComparison.Ordinal);
        Assert.Contains("ssh-ed25519-cert-v01@openssh.com", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, asked);
    }

    // The certificate has run out. Where no authority covers the host, it says nothing, and the host is a new one like any other.
    [Theory(Timeout = Limit)]
    [InlineData("accept-new", true)]
    [InlineData("accept-new", false)]
    [InlineData("no", true)]
    [InlineData("no", false)]
    public async Task A_new_host_is_stored_unasked_unless_an_authority_covers_it(string value, bool isCovered)
    {
        SshCertificate expired = new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, Authority)
        {
            Role = 2,
            Principals = ["web"],
            ValidBefore = 1_000,
        }.Certificate();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { HostCertificates = [expired] });
        string lines = $"{NoAgent}User user\nGlobalKnownHostsFile none\nStrictHostKeyChecking {value}\n";
        _folder.Write(lines, ".ssh", "config");
        _folder.Write(PeerKeys.Ed25519UserFile, ".ssh", "id_ed25519");
        string trusted = $"@cert-authority {(isCovered ? "web" : "db")} {Authority.PublicKey}\n";
        string file = _folder.Write(trusted, ".ssh", "known_hosts");

        // Nobody is there to be asked.
        Exception? error = await Record.ExceptionAsync(async () =>
        {
            await using SshConnection connection = await ConnectAsync(_folder.MakeResolver(), peer);
        });

        string stored = await File.ReadAllTextAsync(file, Token);
        if (isCovered)
        {
            Assert.Contains("valid until", Assert.IsType<SshHostKeyException>(error).Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(trusted, stored);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal($"{trusted}web {PeerKeys.Ed25519Host.PublicKey}\n", stored);
        }
    }

    // What a file may hold in place of the certificate of a user, null for no file, and words of what is said about it.
    private static (string? Content, string Reason)[] Useless()
    {
        SshPublicKey key = LoginKeys.Ed25519.PublicKey;
        var damaged = new CertificateBuilder(key, Authority)
        {
            Field = static (name, content) =>
            {
                if (name == "signature")
                {
                    content[^1] ^= 1;
                }

                return content;
            },
        };
        var odd = new CertificateBuilder(key, Authority)
        {
            Field = static (name, content) => name == "certificate type" ? "ssh-\e[2J"u8.ToArray() : content,
        };
        return
        [
            (null, "There is no such file."),
            ("", "The file holds no certificate."),
            ("# for later\n", "The file holds no certificate."),
            (PeerKeys.Ed25519UserFile, "The file holds no certificate."),
            ($"{key}\n", "ssh-ed25519"),
            (Certify("hosts", key, role: 2), "It is the certificate of a host."),
            (damaged.Line(), "signature"),
            (odd.Line(), @"ssh-\u001B[2J"),
            ("ssh-ed25519-cert-v01@openssh.com *\n", "base64"),
            ($"{new string('\n', 4_096)}{Certify("far down", key)}", "MaxKeyFileLength is 4096"),
        ];
    }

    // The file of a certificate for the user "user", by whose name a test knows it again.
    private static string Certify(string name, SshPublicKey key, uint role = 1) =>
        new CertificateBuilder(key, Authority) { KeyId = name, Role = role }.Line("alice@desk") + "\n";

    // The methods, and the names of the certificates that each of them reads for a login of now. Lists that differ are parted by a
    // bar. Files without a list are "own files": the login looks for the certificates beside them itself, when their turn comes.
    private static async Task<(string Methods, string Certificates)> DescribeAsync(IReadOnlyList<SshAuthenticationMethod> methods)
    {
        List<string> shown = [];
        List<string> lists = [];
        foreach (SshAuthenticationMethod method in methods)
        {
            Func<CancellationToken, Task<SshLoginFiles>>? readFiles = null;
            switch (method)
            {
                case SshAgentAuthentication { OnlyKeys: { } keys } agent:
                    shown.Add($"agent with {string.Join(' ', keys.Select(static key => LoginKeys.NameOf(key.Blob.Span)))}");
                    Assert.Empty(agent.Certificates);
                    readFiles = agent.ReadFiles;
                    break;
                case SshAgentAuthentication agent:
                    shown.Add("agent");
                    Assert.Empty(agent.Certificates);
                    readFiles = agent.ReadFiles;
                    break;
                case SshPublicKeyAuthentication files:
                    shown.Add(files.ReadFiles is null ? "own files" : "files");
                    Assert.Null(files.Certificates);
                    readFiles = files.ReadFiles;
                    break;
                default:
                    shown.Add(method.Name);
                    break;
            }

            if (readFiles is not null)
            {
                IReadOnlyList<SshCertificate> certificates = (await readFiles(Token)).Certificates;
                lists.Add(string.Join(' ', certificates.Select(static one => one.KeyId)));
            }
        }

        return (string.Join(", ", shown), string.Join(" | ", lists.Distinct()));
    }

    // Each attempt as the name of its certificate, nothing for the key itself, and what came of it.
    private static string[] ShowAttempts(IReadOnlyList<SshAuthenticationAttempt> attempts) =>
        [.. attempts.Select(static attempt => $"{attempt.CertificateId} {attempt.Outcome}")];

    private static string[] LoggedOfCertificates(FakeMachine machine) =>
        [.. machine.Logger.Lines.Where(static line => line.Contains("-cert.pub", StringComparison.Ordinal))];

    private static async Task<SshConnection> ConnectAsync(SshHostResolver resolver, SshServerPeer peer)
    {
        SshResolvedHost host = await resolver.ResolveAsync("web", Token);
        host.Options.Route = peer.Route;
        return await SshConnection.ConnectAsync(host.Options, Token);
    }

    // The files of the folder, on a machine whose variable AGENT is the path of the agent's socket.
    private SshConfiguration MakeConfiguration(string agentPath) =>
        new() { Machine = _folder.Machine with { Variable = name => name == "AGENT" ? agentPath : null } };
}
