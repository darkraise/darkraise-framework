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
    private const byte TouchedWithPin = 5;

    // The reasons in OpenSSH's log.
    private const string NoTouch = "rejected: user presence (authenticator touch) requirement not met";
    private const string NoPin = "rejected: user verification requirement not met";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Before the server knows the keys it refuses them, and asks for no signature.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_security_key_of_each_kind_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        Dictionary<SshSignatureAlgorithm, SshPrivateKey> keys = KeysOf("ssh:bare");
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await EachOf.CheckAsync(keys.Keys, kind => RefuseAsync(announced, keys[kind], certificate: null, signs: false));

        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, LinesOf(keys.Values));
        await EachOf.CheckAsync(keys.Keys, kind => LogInAsync(announced, keys[kind], certificate: null));
    }

    // The host is told of the authority alone, and of that one after it has refused the same certificates.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_over_a_security_key_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        Dictionary<SshSignatureAlgorithm, SshPrivateKey> keys = KeysOf("ssh:certified");
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        Dictionary<SshSignatureAlgorithm, SshCertificate> certificates = keys.ToDictionary(
            static key => key.Key,
            key => new CertificateBuilder(key.Value.PublicKey, authority) { Principals = [announced.User] }.Certificate()
        );
        await EachOf.CheckAsync(keys.Keys, kind => RefuseAsync(announced, keys[kind], certificates[kind], signs: false));

        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, $"cert-authority {authority.PublicKey}");
        await EachOf.CheckAsync(keys.Keys, kind => LogInAsync(announced, keys[kind], certificates[kind]));
    }

    // The servers would take both keys and ask for a signature. It says that nobody touched the key, and no server lets the user
    // in with that. The key file comes next. With a touch the same keys log in.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_signature_without_a_touch_is_refused(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        SshPrivateKey[] keys = [.. KeysOf("ssh:untouched", Untouched).Values];
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, LinesOf(keys));
        ServerLog? log = await LogOfAsync(announced, own);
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
        await SaysAsync(log, NoTouch);

        Dictionary<SshSignatureAlgorithm, SshPrivateKey> touched = KeysOf("ssh:untouched");
        await EachOf.CheckAsync(touched.Keys, kind => LogInAsync(announced, touched[kind], certificate: null));
    }

    // `verify-required` in the line of a key, and for OpenSSH in a certificate too: a touch is not enough, a PIN has to be typed.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_key_that_wants_a_PIN_is_refused_without_one(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        Dictionary<SshSignatureAlgorithm, SshPrivateKey> keys = KeysOf("ssh:pin");
        Dictionary<SshSignatureAlgorithm, SshPrivateKey> withPin = KeysOf("ssh:pin", TouchedWithPin);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using (await AuthorizedLines.AddAsync(own, LinesOf(keys.Values, "verify-required ")))
        {
            await EachOf.CheckAsync(keys.Keys, kind => CheckAsync(kind, certificate: null));
        }

        if (announced.Software != "openssh")
        {
            return;
        }

        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, $"cert-authority {authority.PublicKey}");
        await EachOf.CheckAsync(
            keys.Keys,
            kind =>
                CheckAsync(
                    kind,
                    new CertificateBuilder(keys[kind].PublicKey, authority)
                    {
                        Principals = [announced.User],
                        CriticalOptions = [("verify-required", [])],
                    }.Certificate()
                )
        );

        async Task CheckAsync(SshSignatureAlgorithm kind, SshCertificate? certificate)
        {
            ServerLog? log = await LogOfAsync(announced, own);
            await RefuseAsync(announced, keys[kind], certificate, signs: true);
            await SaysAsync(log, NoPin);
            await LogInAsync(announced, withPin[kind], certificate);
        }
    }

    // `no-touch-required` in the line of a key. Without the word the same key and the same signature are refused.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_key_whose_line_wants_no_touch_logs_in_without_one(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        Dictionary<SshSignatureAlgorithm, SshPrivateKey> keys = KeysOf("ssh:no-touch", Untouched);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using (await AuthorizedLines.AddAsync(own, LinesOf(keys.Values)))
        {
            ServerLog? log = await LogOfAsync(announced, own);
            await EachOf.CheckAsync(keys.Keys, kind => RefuseAsync(announced, keys[kind], certificate: null, signs: true));
            await SaysAsync(log, NoTouch);
        }

        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, LinesOf(keys.Values, "no-touch-required "));
        await EachOf.CheckAsync(keys.Keys, kind => LogInAsync(announced, keys[kind], certificate: null));
    }

    // Both the line of the authority and the certificate have to say so. The certificate without the extension is refused.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_that_wants_no_touch_logs_in_without_one(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        Dictionary<SshSignatureAlgorithm, SshPrivateKey> keys = KeysOf("ssh:no-touch-certified", Untouched);
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            own,
            $"cert-authority,no-touch-required {authority.PublicKey}"
        );

        await EachOf.CheckAsync(
            keys.Keys,
            async kind =>
            {
                ServerLog? log = await LogOfAsync(announced, own);
                await RefuseAsync(announced, keys[kind], Certify(kind, []), signs: true);
                await SaysAsync(log, NoTouch);
                await LogInAsync(announced, keys[kind], Certify(kind, [("no-touch-required", [])]));
            }
        );

        SshCertificate Certify(SshSignatureAlgorithm kind, IReadOnlyList<(string, byte[])> extensions) =>
            new CertificateBuilder(keys[kind].PublicKey, authority)
            {
                Principals = [announced.User],
                Extensions = extensions,
            }.Certificate();
    }

    // The server refuses the key, or the certificate and then the key in it, which it was not told of. It asks for a signature
    // only when it would take what it was shown.
    private static async Task RefuseAsync(RemoteServer announced, SshPrivateKey key, SshCertificate? certificate, bool signs)
    {
        var waits = new ConcurrentQueue<SshSecurityKeyWait>();
        var agent = new ScriptedAgent(key) { Certificates = certificate is null ? [] : [certificate] };
        SshAuthenticationAttempt refused = Attempt(key, SshAuthenticationOutcome.Refused);

        await announced.AssertRefusedAsync(
            new SshAgentAuthentication(agent) { SecurityKeyWait = waits.Enqueue },
            certificate is null ? [refused] : [refused with { CertificateId = certificate.KeyId }, refused]
        );

        Assert.Equal(signs ? 1 : 0, waits.Count);
    }

    // Dropbear's log is not kept where a test can read it.
    private static async Task<ServerLog?> LogOfAsync(RemoteServer announced, SshConnection own) =>
        announced.Software == "openssh" ? await ServerLog.FromNowAsync(own) : null;

    private static Task SaysAsync(ServerLog? log, string text) => log?.AssertSaysAsync(text) ?? Task.CompletedTask;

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

    // The lines of the keys in authorized_keys, with their options in front.
    private static string[] LinesOf(IEnumerable<SshPrivateKey> keys, string options = "") =>
        [.. keys.Select(key => $"{options}{key.PublicKey}")];

    private static SshAuthenticationAttempt Attempt(SshPrivateKey key, SshAuthenticationOutcome outcome) =>
        new("publickey", key.PublicKey.Fingerprint, outcome);
}
