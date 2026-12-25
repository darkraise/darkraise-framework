using System.Collections.Concurrent;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Security keys in an agent. No device is here: the keys sign as one does, and say of themselves whether somebody has touched
// them. Every test has an application of its own in its keys, which makes them keys of its own.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshSecurityKeyTests
{
    // The flags of a signature.
    private const byte Untouched = 0;
    private const byte Touched = 1;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_security_key_of_each_kind_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        Dictionary<SshSignatureAlgorithm, SshPrivateKey> keys = KeysOf("ssh:bare");
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, LinesOf(keys.Values));

        await EachOf.CheckAsync(keys.Keys, kind => LogInAsync(announced, keys[kind], certificate: null));
    }

    // The host is told of the authority alone.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_over_a_security_key_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        Dictionary<SshSignatureAlgorithm, SshPrivateKey> keys = KeysOf("ssh:certified");
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, $"cert-authority {authority.PublicKey}");

        await EachOf.CheckAsync(
            keys.Keys,
            kind =>
            {
                var builder = new CertificateBuilder(keys[kind].PublicKey, authority) { Principals = [announced.User] };
                return LogInAsync(announced, keys[kind], builder.Certificate());
            }
        );
    }

    // The servers would take both keys and ask for a signature. It says that nobody touched the key, and no server lets the user
    // in with that. The key file comes next.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_signature_without_a_touch_is_refused(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        SshPrivateKey[] keys = [.. KeysOf("ssh:untouched", Untouched).Values];
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, LinesOf(keys));
        var waits = new ConcurrentQueue<SshSecurityKeyWait>();
        var agent = new ScriptedAgent(keys[0]) { OtherKeys = keys[1..] };
        SshConnectionOptions options = announced.ConnectOptions();
        options.Authentication =
        [
            new SshAgentAuthentication(agent) { SecurityKeyWait = waits.Enqueue },
            .. options.Authentication,
        ];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal(keys.Select(static key => key.PublicKey), waits.Select(static wait => wait.Key));
        Assert.Collection(
            connection.Info.AuthenticationAttempts,
            first => Assert.Equal(Attempt(keys[0], SshAuthenticationOutcome.Refused), first),
            second => Assert.Equal(Attempt(keys[1], SshAuthenticationOutcome.Refused), second),
            keyFile => Assert.Equal(SshAuthenticationOutcome.Accepted, keyFile.Outcome)
        );
    }

    // The application is told whom the key is asked for, once, and hears that the wait is over.
    private static async Task LogInAsync(RemoteServer announced, SshPrivateKey key, SshCertificate? certificate)
    {
        var waits = new ConcurrentQueue<SshSecurityKeyWait>();
        var agent = new ScriptedAgent(key) { Certificates = certificate is null ? [] : [certificate] };
        SshConnectionOptions options = announced.ConnectOptions();
        options.Authentication = [new SshAgentAuthentication(agent) { SecurityKeyWait = waits.Enqueue }];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        SshAuthenticationAttempt accepted = Attempt(key, SshAuthenticationOutcome.Accepted) with
        {
            CertificateId = certificate?.KeyId,
        };
        Assert.Equal(accepted, Assert.Single(connection.Info.AuthenticationAttempts));
        SshSecurityKeyWait wait = Assert.Single(waits);
        Assert.Equal(announced.Endpoint, wait.Endpoint);
        Assert.Equal(announced.User, wait.UserName);
        Assert.Equal(key.PublicKey, wait.Key);
        await wait.Completion.WaitAsync(Token);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
    }

    // A key of each kind.
    private static Dictionary<SshSignatureAlgorithm, SshPrivateKey> KeysOf(string application, byte flags = Touched) =>
        new[] { SshSignatureAlgorithm.SecurityKeyEd25519, SshSignatureAlgorithm.SecurityKeyEcdsaNistP256 }.ToDictionary(
            static kind => kind,
            kind => SoftwareSecurityKey.Create(kind, flags, application: application)
        );

    private static string[] LinesOf(IEnumerable<SshPrivateKey> keys) => [.. keys.Select(static key => key.PublicKey.ToString())];

    private static SshAuthenticationAttempt Attempt(SshPrivateKey key, SshAuthenticationOutcome outcome) =>
        new("publickey", key.PublicKey.Fingerprint, outcome);
}
