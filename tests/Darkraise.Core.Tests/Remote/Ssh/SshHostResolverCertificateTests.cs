using System.Net.Sockets;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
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
            ("", Own, "beside", ""),
            ("IdentityFile /keys/deploy", "agent with rsa, agent, files", "deploy", ""),
            (
                "IdentityFile /keys/deploy\nIdentityFile ~/.ssh/id_ed25519",
                "agent with rsa ed25519, agent, files",
                "deploy beside",
                ""
            ),
            ("IdentityFile none", "agent", "", ""),
            // The certificate says whose it is where the key file does not, or is not there.
            ("IdentityFile /keys/closed", "agent with other, agent, files", "closed", ""),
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
            ("IdentitiesOnly yes", "agent with ed25519, files", "beside", ""),
            ("IdentitiesOnly yes\nCertificateFile /keys/named", "agent with ed25519 other, files", "named", ""),
            ("IdentityAgent none", "files", "beside", ""),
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

            (string methods, string names) = Describe(host.Options.Authentication);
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

            string certificates = Describe(host.Options.Authentication).Certificates;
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

            (string methods, string certificates) = Describe(host.Options.Authentication);
            string logged = string.Join('\n', LoggedOfCertificates(machine));
            bool isRight = content is null
                ? logged.Length == 0
                : logged.StartsWith($"The certificate file {KeyFile}-cert.pub is passed over. ", StringComparison.Ordinal)
                    && logged.Contains(reason, StringComparison.Ordinal)
                    && !logged.Any(char.IsControl);
            if (!isRight || (methods, certificates) != ("agent with ed25519, agent, files", "") || host.NotApplied.Count > 0)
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

            Assert.Equal(("agent with ed25519, agent, files", ""), Describe(host.Options.Authentication));
            string[] expected = line.Length > 0 ? [Words] : [];
            Assert.Equal(expected, host.NotApplied.Select(static one => one.Reason).ToArray());
            string[] logged = line.Length > 0 ? [] : [$"The certificate file {KeyFile}-cert.pub is passed over. {Words}"];
            Assert.Equal(logged, LoggedOfCertificates(machine));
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
        Assert.Equal(($"agent with {Keys}, agent, files", ""), Describe(host.Options.Authentication));
    }

    // Such a file holds the name of a key that only an agent reaches. The login does not get it, or it would ask for a passphrase
    // that is of no use.
    [Fact]
    public async Task The_file_of_a_security_key_picks_a_key_of_the_agent()
    {
        const string Ed25519 = OpenSshKeyFileTests.SkEd25519;
        const string P256 = OpenSshKeyFileTests.SkP256;
        SshPublicKey device = SshPublicKey.Parse(OpenSshKey.SecurityKeyEd25519.Line);
        (string Path, string Methods, string Certificates)[] rows =
        [
            ("/keys/open", $"agent with {P256}, agent", ""),
            ("/keys/locked", $"agent with {Ed25519}, agent", ""),
            ("/keys/shown", $"agent with {P256}, agent", ""),
            ("/keys/shown.pub", $"agent with {P256}, agent", ""),
            ("/keys/certified", $"agent with {Ed25519}, agent", "certified"),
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

            (string methods, string names) = Describe(host.Options.Authentication);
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

    // The methods, and the names of the certificates that each of them has. Lists that differ are parted by a bar.
    private static (string Methods, string Certificates) Describe(IReadOnlyList<SshAuthenticationMethod> methods)
    {
        List<string> shown = [];
        List<string> lists = [];
        foreach (SshAuthenticationMethod method in methods)
        {
            IReadOnlyList<SshCertificate>? certificates = null;
            switch (method)
            {
                case SshAgentAuthentication { OnlyKeys: { } keys } agent:
                    shown.Add($"agent with {string.Join(' ', keys.Select(static key => LoginKeys.NameOf(key.Blob.Span)))}");
                    certificates = agent.Certificates;
                    break;
                case SshAgentAuthentication agent:
                    shown.Add("agent");
                    certificates = agent.Certificates;
                    break;
                case SshPublicKeyAuthentication files:
                    shown.Add("files");
                    certificates = files.Certificates;
                    break;
                default:
                    shown.Add(method.Name);
                    break;
            }

            lists.Add(certificates is null ? "null" : string.Join(' ', certificates.Select(static one => one.KeyId)));
        }

        return (string.Join(", ", shown), string.Join(" | ", lists.Distinct()));
    }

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
