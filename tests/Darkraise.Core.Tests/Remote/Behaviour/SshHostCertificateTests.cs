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
    // is called for, with a policy that takes no bare key.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_host_is_trusted_by_the_authority_of_its_certificate(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        RecordedOffer offer = RecordedOffer.Of(server);
        SshPublicKey authority = await ReadAuthorityAsync(announced);
        KnownHostsFile file = _folder.Write($"@cert-authority {announced.Endpoint.Host} {authority}\n");
        SshAlgorithms policy = SshAlgorithms.Modern;
        SshSignatureAlgorithm[] algorithms =
        [
            .. policy.HostKeys.Where(each => offer.HostKeys.Contains(SshSignatureAlgorithms.CertificateNameOf(each))),
        ];
        Assert.NotEmpty(algorithms);

        await ConnectAsync(policy, algorithms[0]);
        await EachOf.CheckAsync(algorithms, only => ConnectAsync(policy with { HostKeys = [], HostCertificates = [only] }, only));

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
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_for_another_name_leaves_the_key_to_a_person(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        SshPublicKey authority = await ReadAuthorityAsync(announced);
        KnownHostsFile file = _folder.Write($"@cert-authority localhost {authority}\n");
        var asked = new ConcurrentQueue<HostKeyPrompt>();
        SshConnectionOptions options = announced.ConnectOptions();
        options.Host = "localhost";
        options.HostKeyVerifier = new KnownHostsVerifier(
            file,
            (prompt, _) =>
            {
                asked.Enqueue(prompt);
                return ValueTask.FromResult(HostKeyAnswer.AcceptOnce);
            }
        )
        {
            ReadOnlyFiles = [],
        };

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        HostKeyPrompt question = Assert.Single(asked);
        Assert.Equal(HostKeyStatus.Unknown, question.Status);
        Assert.Equal(HostCertificateProblem.WrongHost, question.CertificateProblem);
        Assert.Equal(authority, question.Context.Certificate?.Authority);
        Assert.Contains(question.Context.Key.ToString(), announced.HostKeys);
        Assert.Equal(question.Context.Key, connection.Info.HostKey);
        Assert.Null(connection.Info.HostCertificate);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
    }

    // The server's start script has made it. The host key is one of the announced ones here, so the answer is the host's own.
    private static async Task<SshPublicKey> ReadAuthorityAsync(RemoteServer announced)
    {
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        return SshPublicKey.Parse(await own.AskAsync("cat /opt/openssh/etc/host_ca.pub"));
    }
}
