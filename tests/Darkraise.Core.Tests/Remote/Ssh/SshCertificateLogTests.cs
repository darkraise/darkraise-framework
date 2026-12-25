using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Authentication;
using Darkraise.Tests.Remote.Ssh.Configuration;
using Darkraise.Tests.Remote.Ssh.Keys;
using Darkraise.Tests.Remote.Ssh.KnownHosts;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// What the README lists of the log lines about certificates, security keys and authorities, each beside the line that a whole
// connect writes for it. A line at another level than Debug begins with its level.
public sealed class SshCertificateLogTests : IDisposable
{
    private const int Limit = 60_000;

    private readonly KnownHostsFolder _folder = new();
    private readonly RecordingLogger _log = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SshPrivateKey Authority => PeerKeys.OtherEd25519Host;

    private static string Trusted => $"@cert-authority {SshFace.Host} {Authority.PublicKey}\n";

    public void Dispose() => _folder.Dispose();

    // The key and its certificate are in an agent, and the certificate is over a security key.
    [Fact(Timeout = Limit)]
    public async Task A_login_by_certificates_and_a_security_key_writes_what_the_readme_lists()
    {
        SshPublicKey key = LoginKeys.SkEd25519.PublicKey;
        var agent = new ScriptedAgent(LoginKeys.SkEd25519)
        {
            Certificates = [new CertificateBuilder(key, Authority) { KeyId = "alice" }.Certificate()],
        };
        await using SshServerPeer peer = Serve(CertifyHost());
        SshConnectionOptions options = OptionsFor(peer, VerifierOf(Trusted, HostKeyAnswer.Reject));
        options.Authentication = [new SshAgentAuthentication(agent)];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        AssertListedAndWritten(
            (
                "the certificate that a host showed, with the type and the fingerprint of its authority, its key id, serial number and validity",
                $"The host key of peer.test:22 came in a certificate signed by ssh-ed25519 {Authority.PublicKey.Fingerprint}: "
                    + "key id \"the host\", serial 7, valid from always to forever."
            ),
            (
                "it says which line of which file has trusted a certificate",
                $"The certificate of peer.test:22 is trusted by {_folder.FilePath}:1."
            ),
            (
                "whether the agent knows which host it signs for",
                "Login to peer.test:22: the SSH agent answered, and its connection is bound to this session."
            ),
            (
                "the wait for a security key, begun and ended",
                $"Login to peer.test:22: waiting for the security key {key.Fingerprint} to sign."
            ),
            (
                "the wait for a security key, begun and ended",
                $"Login to peer.test:22: the wait for the security key {key.Fingerprint} is over."
            ),
            (
                "each attempt of a login, with the key's fingerprint, the certificate's key id and the outcome",
                $"Login to peer.test:22: publickey with the key {key.Fingerprint} in the certificate 'alice' was accepted."
            )
        );
    }

    // The host has no certificate, the file holds a line that revokes nothing, and the one beside the key file is damaged.
    [Fact(Timeout = Limit)]
    public async Task What_is_missing_or_cannot_be_read_writes_what_the_readme_lists()
    {
        string keyFile = _folder.PathOf("id_ed25519");
        await File.WriteAllTextAsync(keyFile, PeerKeys.Ed25519UserFile, Token);
        await File.WriteAllTextAsync($"{keyFile}-cert.pub", "no certificate\n", Token);
        await using SshServerPeer peer = Serve(null);
        SshConnectionOptions options = OptionsFor(
            peer,
            VerifierOf($"@revoked {SshFace.Host} ssh-ed25519 AAAA\n{Trusted}", HostKeyAnswer.AcceptOnce)
        );
        options.Authentication = [new SshPublicKeyAuthentication([keyFile])];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        AssertListedAndWritten(
            (
                "or that the host showed none",
                $"peer.test:22 has shown no certificate, although {_folder.FilePath}:2 names an authority for it."
            ),
            (
                "which `@revoked` line for the host cannot be read",
                $"Warning: {_folder.FilePath}:1 should revoke a key for peer.test:22 and revokes none, because what it holds "
                    + "cannot be read."
            ),
            (
                "a certificate file that is passed over, or at a login any file of a host's lines, with the reason",
                $"Login to peer.test:22: the certificate file {keyFile.Replace(@"\", @"\\", StringComparison.Ordinal)}-cert.pub"
                    + " is passed over. "
            )
        );
    }

    // Two connects at once, one of which waits for what somebody says to the other.
    [Fact(Timeout = Limit)]
    public async Task A_certificate_that_does_not_count_writes_what_the_readme_lists()
    {
        var person = new KnownHostsPerson();
        await using SshServerPeer one = Serve(CertifyHost(validBefore: 1_000));
        await using SshServerPeer other = Serve(CertifyHost(validBefore: 1_000));
        KnownHostsVerifier verifier = new(_folder.Write(Trusted), person.AskAsync) { Logger = _log, ReadOnlyFiles = [] };
        Task<SshConnection> first = SshConnection.ConnectAsync(OptionsFor(one, verifier), Token);
        KnownHostsQuestion question = await person.NextAsync();
        Task<SshConnection> second = SshConnection.ConnectAsync(OptionsFor(other, verifier), Token);
        await _log.WaitForAsync("waits for the answer", Token);
        question.Answer.SetResult(HostKeyAnswer.AcceptOnce);
        await using SshConnection a = await first;
        await using SshConnection b = await second;

        SshPublicKey key = PeerKeys.Ed25519Host.PublicKey;
        AssertListedAndWritten(
            (
                "that a certificate does not count, and why",
                $"Warning: The certificate that peer.test:22 has shown does not count, although {_folder.FilePath}:1 names an "
                    + "authority for it: "
            ),
            (
                "that a connect waits for the answer to a question that another one has asked",
                "A connect to peer.test:22 waits for the answer to the question that another one has asked about "
                    + $"{key.KeyType} {key.Fingerprint}."
            )
        );
    }

    // The files are good when the host is resolved, and gone at the login.
    [Fact(Timeout = Limit)]
    public async Task A_file_of_a_host_that_is_gone_at_the_login_writes_what_the_readme_lists()
    {
        using var folder = new ConfigurationFolder();
        folder.Write($"{NoAgent}User user\nIdentityFile ~/key\nCertificateFile ~/key-cert.pub\n", ".ssh", "config");
        folder.Write(PeerKeys.Ed25519UserFile, "key");
        folder.Write(new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, Authority).Line() + "\n", "key-cert.pub");
        SshResolvedHost host = await new SshHostResolver(
            new SshConfiguration { Machine = folder.Machine with { Variable = static _ => null } }
        )
        {
            ConfirmHostKey = AcceptOnceAsync,
            Logger = _log,
        }.ResolveAsync("web", Token);
        File.Delete(folder.PathOf("key-cert.pub"));
        await using SshServerPeer peer = Serve(null);
        host.Options.Route = peer.Route;

        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, Token);

        string written = Assert.Single(_log.Lines, static line => line.Contains("is passed over", StringComparison.Ordinal));
        Assert.StartsWith("The CertificateFile ", written, StringComparison.Ordinal);
        Assert.EndsWith("key-cert.pub is passed over. There is no such file.", written, StringComparison.Ordinal);
    }

    // Everything of the section's table and of the paragraph behind it, its lines joined.
    private static string ListedLines()
    {
        string text = File.ReadAllText(RepositoryFiles.Path("src/Darkraise/Remote/README.md"));
        int start = text.IndexOf("| Level | Lines |", StringComparison.Ordinal);
        int end = text.IndexOf("\n## ", start, StringComparison.Ordinal);
        return string.Join(' ', text[start..end].Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    // The beginning of a line is enough where the rest is the system's.
    private void AssertListedAndWritten(params (string Listed, string Written)[] rows)
    {
        string listed = ListedLines();
        string[] lines = [.. _log.Lines];
        List<string> wrong =
        [
            .. rows.Where(row => !listed.Contains(row.Listed, StringComparison.Ordinal))
                .Select(row => $"not listed: {row.Listed}"),
            .. rows.Where(row => !lines.Any(line => line.StartsWith(row.Written, StringComparison.Ordinal)))
                .Select(row => $"not written: {row.Written}"),
        ];
        Assert.True(wrong.Count == 0, string.Join('\n', [.. wrong, "", .. lines]));
    }

    private static SshServerPeer Serve(SshCertificate? certificate) =>
        new(
            new SshServerPeerOptions
            {
                HostCertificates = certificate is null ? [] : [certificate],
                UserAuthorities = [Authority.PublicKey],
            }
        );

    private static SshCertificate CertifyHost(ulong validBefore = ulong.MaxValue) =>
        new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, Authority)
        {
            Role = 2,
            Serial = 7,
            KeyId = "the host",
            Principals = [SshFace.Host],
            ValidBefore = validBefore,
        }.Certificate();

    private SshConnectionOptions OptionsFor(SshServerPeer peer, KnownHostsVerifier verifier)
    {
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.HostKeyVerifier = verifier;
        options.Logger = _log;
        return options;
    }

    private KnownHostsVerifier VerifierOf(string content, HostKeyAnswer answer) =>
        new(_folder.Write(content), (_, _) => ValueTask.FromResult(answer)) { Logger = _log, ReadOnlyFiles = [] };
}
