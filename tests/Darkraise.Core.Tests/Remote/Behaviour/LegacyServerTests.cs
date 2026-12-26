using System.Diagnostics;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh;

namespace Darkraise.Tests.Remote.Behaviour;

// The Legacy profile: against a server that needs it, and what it adds to Modern against every server that still knows it.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class LegacyServerTests(ITestOutputHelper output)
{
    // The least after which new keys can be asked for, and an output that is longer.
    private const int LeastRekeyBytes = 1024 * 1024;
    private const int Bulk = LeastRekeyBytes + LeastRekeyBytes / 4;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The server's key is from the time when Dropbear made both primes a byte too long.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.LegacyIds), MemberType = typeof(AnnouncedServers))]
    public async Task An_old_server_is_reached_with_the_legacy_profile_alone(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using RemoteSecret password = RemoteSecret.FromText(announced.Password);

        SshAlgorithmException refused = await RefuseAsync(announced, SshAlgorithms.Modern);
        Assert.Equal(SshAlgorithmKind.KeyExchange, refused.Kind);
        Assert.True(refused.LegacyWouldHelp);
        Assert.Equal(announced.Endpoint, refused.Endpoint);
        Assert.Contains("diffie-hellman-group14-sha1", refused.ServerAlgorithms);

        (string method, string? fingerprint, string[] warnings) = await LogInAsync(announced, announced.ConnectOptions());
        Assert.Equal("publickey", method);
        Assert.Equal(2, warnings.Length);
        AssertIsInUseForAnOldServer(announced, warnings[0]);
        Assert.Equal(
            $"Login to {announced.Endpoint}: the key {fingerprint} signs with ssh-rsa, which is RSA with the broken hash SHA-1.",
            warnings[1]
        );

        SshConnectionOptions withPassword = announced.ConnectOptions();
        withPassword.Authentication = [new SshPasswordAuthentication(password)];
        (method, _, warnings) = await LogInAsync(announced, withPassword);
        Assert.Equal("password", method);
        AssertIsInUseForAnOldServer(announced, Assert.Single(warnings));

        refused = await RefuseAsync(announced, SshAlgorithms.Legacy with { MinimumRsaKeySize = 2048 });
        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
    }

    // Every member of the profile that Modern does not have and the server does, each on a connection of its own on which nothing
    // else of its kind can be agreed on. The new keys come from the member too, and what is said after them has to arrive.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Each_legacy_algorithm_that_a_server_has_works(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        RecordedOffer offer = RecordedOffer.Of(server);
        string[] offered = [.. offer.KeyExchanges, .. offer.HostKeys, .. offer.Macs];
        Dictionary<string, SshAlgorithms> policies = PoliciesOfOneMember();
        string[] shared = [.. policies.Keys.Where(name => offered.Contains(name))];
        Assert.NotEmpty(shared);

        await EachOf.CheckAsync(shared, name => TimeAsync(server, name, () => UseAsync(announced, name, policies[name])));
    }

    // The name comes first, so that a test whose time runs out names the connection that it hung on.
    private async Task TimeAsync(string server, string name, Func<Task> use)
    {
        output.WriteLine($"{server}: {name} begins.");
        var watch = Stopwatch.StartNew();
        try
        {
            await use();
        }
        finally
        {
            output.WriteLine($"{server}: {name} took {watch.ElapsedMilliseconds} ms.");
        }
    }

    // By the name of the member. A MAC is agreed on only where the cipher needs one.
    private static Dictionary<string, SshAlgorithms> PoliciesOfOneMember()
    {
        SshAlgorithms legacy = SshAlgorithms.Legacy;
        var policies = new Dictionary<string, SshAlgorithms>();
        foreach (SshKeyExchangeAlgorithm each in legacy.KeyExchanges.Where(static each => SshAlgorithms.IsLegacy(each)))
        {
            policies.Add(SshAlgorithms.NameOf(each), legacy with { KeyExchanges = [each] });
        }

        foreach (SshSignatureAlgorithm each in legacy.HostKeys.Where(static each => SshAlgorithms.IsLegacy(each)))
        {
            policies.Add(SshAlgorithms.NameOf(each), legacy with { HostKeys = [each] });
        }

        foreach (SshMacAlgorithm each in legacy.Macs.Where(static each => SshAlgorithms.IsLegacy(each)))
        {
            SshAlgorithms policy = legacy with { Ciphers = [SshCipherAlgorithm.Aes256Ctr], Macs = [each] };
            policies.Add(SshAlgorithms.NameOf(each), policy);
        }

        return policies;
    }

    private static async Task UseAsync(RemoteServer announced, string name, SshAlgorithms policy)
    {
        var newKeys = new MatchingLines(LogLevel.Debug, "has new keys.");
        SshConnectionOptions options = announced.ConnectOptions();
        options.Algorithms = policy;
        options.RekeyAfterBytes = LeastRekeyBytes;
        options.Logger = newKeys;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Contains(name, connection.Info.LegacyAlgorithms);
        Assert.Equal("works", await connection.AskAsync("printf works"));

        // This side asks for new keys while these come. It opens no session before it has them, so that the last answer is one
        // under the new keys.
        SshCommandResult bulk = await connection.RunCommandAsync($"head -c {Bulk} /dev/zero", cancellationToken: Token);
        Assert.Equal(Bulk, bulk.Output.Length);
        Assert.Equal("works still", await connection.AskAsync("printf 'works still'"));

        // The first keys count too.
        Assert.True(newKeys.Count > 1, "The keys were not replaced.");
    }

    // Connects under the profile that the options have, and looks at what is the same for every login.
    private static async Task<(string Method, string? Fingerprint, string[] Warnings)> LogInAsync(
        RemoteServer announced,
        SshConnectionOptions options
    )
    {
        var log = new SessionLog();
        options.Logger = log;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        SshConnectionInfo info = connection.Info;
        Assert.Equal(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, info.KeyExchange);
        Assert.Equal(SshSignatureAlgorithm.RsaSha1, info.HostKeyAlgorithm);
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, info.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, info.CipherToClient);
        Assert.Equal(SshMacAlgorithm.HmacSha1, info.MacToServer);
        Assert.Equal(SshMacAlgorithm.HmacSha1, info.MacToClient);
        Assert.Equal(["diffie-hellman-group14-sha1", "ssh-rsa", "hmac-sha1"], info.LegacyAlgorithms);
        Assert.InRange(info.HostKey.KeySize, 1039, 1040);
        Assert.False(info.StrictKeyExchange);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));

        string[] warnings =
        [
            .. log.Lines.Where(static line => line.Level >= LogLevel.Warning).Select(static line => line.Message),
        ];
        return (info.AuthenticationMethod, Assert.Single(info.AuthenticationAttempts).KeyFingerprint, warnings);
    }

    private static void AssertIsInUseForAnOldServer(RemoteServer announced, string warning)
    {
        const string InUse = "in use for an old server: diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1, an RSA host key of 10";
        Assert.StartsWith($"{announced.Endpoint}: {InUse}", warning, StringComparison.Ordinal);
    }

    private static Task<SshAlgorithmException> RefuseAsync(RemoteServer announced, SshAlgorithms policy)
    {
        SshConnectionOptions options = announced.ConnectOptions();
        options.Algorithms = policy;
        return Assert.ThrowsAsync<SshAlgorithmException>(() => SshConnection.ConnectAsync(options, Token));
    }
}
