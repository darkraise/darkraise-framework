using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Configuration;

namespace Darkraise.Tests.Remote.Behaviour;

// Key files as users have them: the programs that write them run on the server, and the module logs in with what they wrote.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshKeyFileTests : IDisposable
{
    private const string Passphrase = "a passphrase";

    private readonly ConfigurationFolder _files = new();
    private int _asked;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _files.Dispose();

    // PuTTYgen makes the keys too. Before the server knows them it refuses every one. It writes a file of its own again only
    // with --reencrypt: a new passphrase from a file is no reason for it.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task Each_file_that_puttygen_writes_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        string printed = await folder.RunAsync(
            $$"""
            echo > none
            printf '{{Passphrase}}' > passphrase
            save() { puttygen $1.ppk -O private --reencrypt -o $1-$2.ppk "${@:3}"; }
            make() {
              puttygen -q "${@:2}" -C $1 -O private --new-passphrase none -o $1.ppk >&2
              save $1 locked --new-passphrase passphrase
              save $1 old --ppk-param version=2
              save $1 old-locked --ppk-param version=2 --new-passphrase passphrase
              puttygen $1.ppk -L
            }
            make ed25519 -t ed25519
            make p256 -t ecdsa -b 256
            make p384 -t ecdsa -b 384
            make p521 -t ecdsa -b 521
            make rsa -t rsa -b 2048
            save ed25519 argon2i --ppk-param kdf=argon2i --new-passphrase passphrase
            save ed25519 argon2d --ppk-param kdf=argon2d --new-passphrase passphrase
            """
        );
        string[] lines = [.. printed.Split('\n').Select(static line => line.TrimEnd())];
        Dictionary<string, SshPublicKey> keys = lines.ToDictionary(
            static line => line.Split(' ')[2],
            static line => SshPublicKey.Parse(line)
        );
        Assert.Equal(["ed25519", "p256", "p384", "p521", "rsa"], keys.Keys);
        Dictionary<string, string> files = await folder.ReadAsync("*.ppk");
        Assert.Equal((5 * 4) + 2, files.Count);
        Assert.Equal(5 + 5 + 2, files.Values.Count(static file => file.Contains("aes256-cbc", StringComparison.Ordinal)));

        await announced.AssertRefusedAsync(
            Method([.. keys.Keys.Select(name => _files.Write(files[$"{name}.ppk"], $"{name}.ppk"))]),
            [.. keys.Values.Select(static key => ServerLogins.Attempt(key, SshAuthenticationOutcome.Refused))]
        );

        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, lines);
        await EachOf.CheckAsync(
            files.Keys,
            name =>
                announced.AssertAcceptedAsync(
                    Method(_files.Write(files[name], name)),
                    ServerLogins.Attempt(keys[name.Split('-', '.')[0]], SshAuthenticationOutcome.Accepted)
                )
        );
        Assert.Equal(5 + 5 + 2, _asked);
    }

    // The file is encrypted, and the certificate in it stands in the clear. As long as the server does not know the authority it
    // takes neither the certificate nor the key, and nobody is asked for the passphrase.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_that_puttygen_stored_is_offered_before_anybody_is_asked(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await folder.RunAsync(
            $"""
            printf '{Passphrase}' > passphrase
            for name in authority key; do ssh-keygen -q -t ed25519 -N '' -C "" -f $name; done
            ssh-keygen -q -s authority -I listed -n {announced.User} key.pub
            mv key-cert.pub listed.pub
            ssh-keygen -q -s authority -I stored -n {announced.User} key.pub
            puttygen key -O private -o plain.ppk
            puttygen plain.ppk -O private --certificate key-cert.pub --new-passphrase passphrase -o certified.ppk
            """
        );
        Dictionary<string, string> files = await folder.ReadAsync("authority.pub listed.pub key-cert.pub certified.ppk");
        SshCertificate stored = SshCertificate.Parse(files["key-cert.pub"]);
        SshCertificate listed = SshCertificate.Parse(files["listed.pub"]);
        string path = _files.Write(files["certified.ppk"], "certified.ppk");
        SshAuthenticationAttempt accepted = ServerLogins.Attempt(stored.Key, SshAuthenticationOutcome.Accepted, stored);
        SshAuthenticationAttempt refused = ServerLogins.Attempt(stored.Key, SshAuthenticationOutcome.Refused);

        await announced.AssertRefusedAsync(
            Method(path, [listed]),
            refused with
            {
                CertificateId = "stored",
            },
            refused with
            {
                CertificateId = "listed",
            },
            refused
        );
        Assert.Equal(0, _asked);

        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            own,
            $"cert-authority {files["authority.pub"].TrimEnd()}"
        );
        await announced.AssertAcceptedAsync(Method(path), accepted);
        await announced.AssertAcceptedAsync(Method(path, []), accepted);
        await announced.AssertAcceptedAsync(Method(path, [listed]), accepted);
        Assert.Equal(3, _asked);
    }

    // The server knows the authority alone, so the same file without the certificate beside it is refused.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task The_certificate_beside_a_key_file_of_each_format_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await folder.RunAsync(
            $$"""
            ssh-keygen -q -t ed25519 -N '' -C "" -f authority
            for format in RFC4716 PEM PKCS8; do
              ssh-keygen -q -t ecdsa -m $format -N '' -C "" -f key-$format-plain
              ssh-keygen -q -t ecdsa -m $format -N '{{Passphrase}}' -C "" -f key-$format-locked
            done
            for key in key-*.pub; do ssh-keygen -q -s authority -I "${key%.pub}" -n {{announced.User}} $key; done
            """
        );
        Dictionary<string, string> files = await folder.ReadAsync("authority.pub key-*");
        string[] names =
        [
            .. files.Keys.Where(static name =>
                name.StartsWith("key-", StringComparison.Ordinal) && !name.EndsWith(".pub", StringComparison.Ordinal)
            ),
        ];
        Assert.Equal(6, names.Length);
        Assert.StartsWith("-----BEGIN OPENSSH PRIVATE KEY-----", files["key-RFC4716-locked"]);
        Assert.StartsWith("-----BEGIN EC PRIVATE KEY-----", files["key-PEM-locked"]);
        Assert.StartsWith("-----BEGIN ENCRYPTED PRIVATE KEY-----", files["key-PKCS8-locked"]);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            own,
            $"cert-authority {files["authority.pub"].TrimEnd()}"
        );

        await EachOf.CheckAsync(names, CheckAsync);

        async Task CheckAsync(string name)
        {
            SshCertificate certificate = SshCertificate.Parse(files[$"{name}-cert.pub"]);
            string path = _files.Write(files[name], name);
            await announced.AssertRefusedAsync(
                Method(path),
                ServerLogins.Attempt(certificate.Key, SshAuthenticationOutcome.Refused)
            );

            _files.Write(files[$"{name}-cert.pub"], $"{name}-cert.pub");
            await announced.AssertAcceptedAsync(
                Method(path),
                ServerLogins.Attempt(certificate.Key, SshAuthenticationOutcome.Accepted, certificate)
            );
        }
    }

    private SshPublicKeyAuthentication Method(params string[] paths) => new(paths, AnswerAsync);

    private SshPublicKeyAuthentication Method(string path, SshCertificate[] certificates) =>
        new([path], AnswerAsync) { Certificates = certificates };

    private ValueTask<RemoteSecret?> AnswerAsync(SshPassphraseRequest request, CancellationToken cancellationToken)
    {
        _asked++;
        return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(Passphrase));
    }
}
