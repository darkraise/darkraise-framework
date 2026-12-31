using System.Collections.Concurrent;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote.Behaviour;

// Hosts that an authority vouches for. The servers have a certificate over each of their keys, and the only name in it is the
// address 127.0.0.1.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshHostCertificateTests : IDisposable
{
    private readonly KnownHostsFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    // There is nobody to ask. A host whose authority is known shows a certificate by itself, and after that each one that it has
    // is called for, with a policy that takes no bare key. When the known authority is another one, the same connect is refused.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_host_is_trusted_by_the_authority_of_its_certificate(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        RecordedOffer offer = RecordedOffer.Of(server);
        SshPublicKey authority = await HostTrust.ReadAuthorityAsync(announced);
        KnownHostsFile file = _folder.Write($"@cert-authority {announced.Endpoint.Host} {authority}\n");
        SshAlgorithms policy = SshAlgorithms.Modern;
        SshSignatureAlgorithm[] algorithms =
        [
            .. policy.HostKeys.Where(each => offer.HostKeys.Contains(SshSignatureAlgorithms.CertificateNameOf(each))),
        ];
        Assert.NotEmpty(algorithms);

        await ConnectAsync(policy, algorithms[0]);
        await EachOf.CheckAsync(algorithms, only => ConnectAsync(policy with { HostKeys = [], HostCertificates = [only] }, only));

        using SshPrivateKey stranger = AuthorizedLines.NewAuthority();
        SshConnectionOptions elsewhere = announced.ConnectOptions();
        elsewhere.HostKeyVerifier = new KnownHostsVerifier(
            _folder.Write($"@cert-authority {announced.Endpoint.Host} {stranger.PublicKey}\n")
        )
        {
            ReadOnlyFiles = [],
        };
        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
            SshConnection.ConnectAsync(elsewhere, Token)
        );
        Assert.Equal(HostKeyStatus.Unknown, refused.Status);
        Assert.Equal(authority, refused.Context.Certificate?.Authority);

        async Task ConnectAsync(SshAlgorithms used, SshSignatureAlgorithm expected)
        {
            SshConnectionOptions options = announced.ConnectOptions();
            options.Algorithms = used;
            options.HostKeyVerifier = new KnownHostsVerifier(file) { ReadOnlyFiles = [] };

            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

            SshConnectionInfo info = connection.Info;
            Assert.Equal(authority, info.HostCertificate?.Authority);
            Assert.Equal(expected, info.HostKeyAlgorithm);
            Assert.Contains(info.HostKey.ToString(), announced.HostKeys);
            Assert.Equal(announced.User, await connection.AskAsync("whoami"));
        }
    }

    // The authority covers the name that is connected to, and the certificate is for another one. The key is then a new host's.
    // Under the name that the certificate has, nobody is asked.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_for_another_name_leaves_the_key_to_a_person(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        SshPublicKey authority = await HostTrust.ReadAuthorityAsync(announced);
        KnownHostsFile file = _folder.Write($"@cert-authority localhost {authority}\n");
        var asked = new ConcurrentQueue<HostKeyPrompt>();
        SshConnectionOptions options = announced.ConnectOptions();
        options.Host = "localhost";
        options.HostKeyVerifier = HostTrust.Asking(file, asked);

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        HostKeyPrompt question = Assert.Single(asked);
        Assert.Equal(HostKeyStatus.Unknown, question.Status);
        Assert.Equal(HostCertificateProblem.WrongHost, question.CertificateProblem);
        Assert.Equal(authority, question.Context.Certificate?.Authority);
        Assert.Contains(question.Context.Key.ToString(), announced.HostKeys);
        Assert.Equal(question.Context.Key, connection.Info.HostKey);
        Assert.Null(connection.Info.HostCertificate);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));

        asked.Clear();
        _folder.Write($"@cert-authority {announced.Endpoint.Host} {authority}\n");
        options.Host = announced.Endpoint.Host;
        await using SshConnection named = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal(authority, named.Info.HostCertificate?.Authority);
        Assert.Empty(asked);
    }

    // An authority covers the host, which shows its key alone: Dropbear has no certificates, and OpenSSH is asked for none here. A
    // person is told that one is missing. Of a host that no authority covers nothing of the kind is said, and where OpenSSH may
    // show its certificate nobody is asked.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_covered_host_that_shows_no_certificate_is_asked_about(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        bool hasCertificates = announced.Software == "openssh";
        using SshPrivateKey made = AuthorizedLines.NewAuthority();
        SshPublicKey authority = hasCertificates ? await HostTrust.ReadAuthorityAsync(announced) : made.PublicKey;
        SshAlgorithms bare = hasCertificates ? SshAlgorithms.Modern with { HostCertificates = [] } : SshAlgorithms.Modern;

        HostKeyPrompt missing = Assert.Single(await ConnectAsync(announced.Endpoint.Host, bare));
        Assert.Equal(HostKeyStatus.Unknown, missing.Status);
        Assert.Equal(HostCertificateProblem.Missing, missing.CertificateProblem);
        Assert.Null(missing.Context.Certificate);

        HostKeyPrompt unknown = Assert.Single(await ConnectAsync("another.example", bare));
        Assert.Equal(HostKeyStatus.Unknown, unknown.Status);
        Assert.Null(unknown.CertificateProblem);

        if (hasCertificates)
        {
            Assert.Empty(await ConnectAsync(announced.Endpoint.Host, SshAlgorithms.Modern));
        }

        async Task<HostKeyPrompt[]> ConnectAsync(string covered, SshAlgorithms policy)
        {
            var asked = new ConcurrentQueue<HostKeyPrompt>();
            SshConnectionOptions options = announced.ConnectOptions();
            options.Algorithms = policy;
            options.HostKeyVerifier = HostTrust.Asking(_folder.Write($"@cert-authority {covered} {authority}\n"), asked);
            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
            Assert.Equal(announced.User, await connection.AskAsync("whoami"));
            return [.. asked];
        }
    }

    // The host shows a valid certificate of a known authority. A line that revokes its key, the authority or the certificate
    // refuses it, and nobody is asked. The same line for another host changes nothing. No certificate is called for when the only
    // authority is revoked, as long as the key alone would do: the host shows that, and a person hears that a certificate is
    // missing.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_host_is_refused_when_its_key_or_its_authority_is_revoked(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        SshPublicKey authority = await HostTrust.ReadAuthorityAsync(announced);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        Dictionary<string, string> revoked = new()
        {
            ["the key"] = announced.HostKeys.Single(static key => key.StartsWith("ssh-ed25519 ", StringComparison.Ordinal)),
            ["the authority"] = authority.ToString(),
            ["the certificate"] = await own.AskAsync("cut -d' ' -f1,2 /opt/openssh/etc/ssh_host_ed25519_key-cert.pub"),
        };

        SshAlgorithms either = SshAlgorithms.Modern with { HostKeys = [SshSignatureAlgorithm.Ed25519] };
        SshAlgorithms certified = either with { HostKeys = [], HostCertificates = [SshSignatureAlgorithm.Ed25519] };

        await EachOf.CheckAsync(revoked.Keys, what => CheckAsync(what, certified));
        await EachOf.CheckAsync(["the key", "the certificate"], what => CheckAsync(what, either));

        var questions = new ConcurrentQueue<HostKeyPrompt>();
        await using SshConnection bare = await SshConnection.ConnectAsync(
            OptionsFor(announced.Endpoint.Host, "the authority", either, questions),
            Token
        );
        HostKeyPrompt question = Assert.Single(questions);
        Assert.Equal(HostKeyStatus.Unknown, question.Status);
        Assert.Equal(HostCertificateProblem.Missing, question.CertificateProblem);
        Assert.Null(bare.Info.HostCertificate);

        async Task CheckAsync(string what, SshAlgorithms policy)
        {
            var asked = new ConcurrentQueue<HostKeyPrompt>();
            SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
                SshConnection.ConnectAsync(OptionsFor(announced.Endpoint.Host, what, policy, asked), Token)
            );
            Assert.Equal(HostKeyStatus.Revoked, refused.Status);

            await using SshConnection connection = await SshConnection.ConnectAsync(
                OptionsFor("another.example", what, policy, asked),
                Token
            );
            Assert.Equal(authority, connection.Info.HostCertificate?.Authority);
            Assert.Empty(asked);
        }

        SshConnectionOptions OptionsFor(string host, string what, SshAlgorithms policy, ConcurrentQueue<HostKeyPrompt> asked)
        {
            SshConnectionOptions options = announced.ConnectOptions();
            options.Algorithms = policy;
            options.HostKeyVerifier = HostTrust.Asking(
                _folder.Write($"@cert-authority {announced.Endpoint.Host} {authority}\n@revoked {host} {revoked[what]}\n"),
                asked
            );
            return options;
        }
    }
}
