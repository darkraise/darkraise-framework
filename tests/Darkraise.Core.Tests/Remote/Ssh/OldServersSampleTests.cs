using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Behaviour;

namespace Darkraise.Tests.Remote.Ssh;

// The sample of the README's section "Old servers", over scripted servers that have the lists of a real one.
public sealed class OldServersSampleTests
{
    private const int Limit = 60_000;

    // The names of the Cipher Block Chaining mode, which no profile has.
    private const string ChainingSuffix = "-cbc";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = Limit)]
    public async Task A_yes_connects_with_the_legacy_profile()
    {
        await using var host = new OldHost();
        SshConnectionOptions options = SshFace.OptionsFor(host);
        var asked = new List<SshAlgorithmException>();

        await using SshConnection connection = await ConnectAsync(options, Answer(asked, isYes: true), Token);

        SshAlgorithmException question = Assert.Single(asked);
        Assert.Equal(SshAlgorithmKind.KeyExchange, question.Kind);
        Assert.Equal(new RemoteEndpoint(SshFace.Host, 22), question.Endpoint);
        Assert.Equal(2, host.Connects);
        Assert.Same(SshAlgorithms.Legacy, options.Algorithms);
        Assert.Equal(["diffie-hellman-group14-sha1", "ssh-rsa", "hmac-sha1"], connection.Info.LegacyAlgorithms);
    }

    [Fact(Timeout = Limit)]
    public async Task A_no_lets_the_exception_out()
    {
        await using var host = new OldHost();
        SshConnectionOptions options = SshFace.OptionsFor(host);
        var asked = new List<SshAlgorithmException>();

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            ConnectAsync(options, Answer(asked, isYes: false), Token)
        );

        Assert.Same(Assert.Single(asked), refused);
        Assert.Equal(1, host.Connects);
        Assert.Same(SshAlgorithms.Modern, options.Algorithms);
    }

    // The question would be about the wrong host: a yes would weaken the connection to the target, which is not the old one.
    [Fact(Timeout = Limit)]
    public async Task An_old_jump_host_is_nothing_to_ask_about_the_target()
    {
        await using var old = new OldHost();
        var jumpHost = new SshConnectionOptions("jump.test", "user")
        {
            HostKeyVerifier = new StubVerifier(),
            Authentication = [new SshPasswordAuthentication(SshFace.Password)],
            Route = old,
        };
        SshConnectionOptions options = SshFace.OptionsFor(new SshJumpRoute(jumpHost));
        var asked = new List<SshAlgorithmException>();

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            ConnectAsync(options, Answer(asked, isYes: true), Token)
        );

        Assert.Equal(new RemoteEndpoint("jump.test", 22), refused.Endpoint);
        Assert.True(refused.LegacyWouldHelp);
        Assert.Empty(asked);
        Assert.Equal(1, old.Connects);
        Assert.Same(SshAlgorithms.Modern, options.Algorithms);
    }

    // A yes would lead nowhere.
    [Fact(Timeout = Limit)]
    public async Task Nobody_is_asked_about_a_server_that_the_legacy_profile_does_not_reach_either()
    {
        await using var host = new OldHost(static cipher => cipher.EndsWith(ChainingSuffix, StringComparison.Ordinal));
        SshConnectionOptions options = SshFace.OptionsFor(host);
        var asked = new List<SshAlgorithmException>();

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            ConnectAsync(options, Answer(asked, isYes: true), Token)
        );

        Assert.False(refused.LegacyWouldHelp);
        Assert.Empty(asked);
        Assert.Equal(1, host.Connects);
    }

    // Where only the login needs what is old, the README allows that one name and leaves the rest of the policy as it is, the
    // list of the user's keys too.
    [Fact(Timeout = Limit)]
    public async Task A_login_that_wants_SHA1_needs_no_more_than_the_list_of_the_users_keys()
    {
        var server = new SshServerPeerOptions { UserKeys = [PeerKeys.RsaUser.PublicKey], LoginAlgorithms = ["ssh-rsa"] };
        await using var first = new SshServerPeer(server);
        SshConnectionOptions options = SshFace.OptionsFor(first.Route);
        options.Algorithms = SshAlgorithms.Modern with
        {
            Ciphers = [SshCipherAlgorithm.Aes128Gcm],
            UserKeys = [SshSignatureAlgorithm.RsaSha512],
        };
        options.Authentication = [new SshPublicKeyAuthentication(PeerKeys.RsaUser)];
        SshAuthenticationException refused = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );
        Assert.True(refused.LegacyMightHelp);
        Assert.Equal(new RemoteEndpoint(SshFace.Host, 22), refused.Endpoint);

        options.Algorithms = options.Algorithms with
        {
            UserKeys = [.. options.Algorithms.UserKeys, SshSignatureAlgorithm.RsaSha1],
        };
        await using var second = new SshServerPeer(server);
        options.Route = second.Route;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal(["ssh-rsa"], connection.Info.LegacyAlgorithms);
        Assert.Equal(SshCipherAlgorithm.Aes128Gcm, connection.Info.CipherToServer);
        Assert.Equal([SshSignatureAlgorithm.RsaSha512, SshSignatureAlgorithm.RsaSha1], options.Algorithms.UserKeys.ToArray());
        string readme = await File.ReadAllTextAsync(RepositoryFiles.Path("src/Darkraise/Remote/README.md"), Token);
        Assert.Contains(
            "`with { UserKeys = [.. options.Algorithms.UserKeys, SshSignatureAlgorithm.RsaSha1] }`",
            readme,
            StringComparison.Ordinal
        );
    }

    private static async Task<SshConnection> ConnectAsync(
        SshConnectionOptions options,
        Func<SshAlgorithmException, CancellationToken, Task<bool>> askUser,
        CancellationToken cancellationToken
    )
    {
        // README:old-servers
        var host = new RemoteEndpoint(options.Host, options.Port);
        SshConnection connection;
        try
        {
            connection = await SshConnection.ConnectAsync(options, cancellationToken);
        }
        catch (SshAlgorithmException refused) when (refused.LegacyWouldHelp && refused.Endpoint == host)
        {
            // It may be an old device, or somebody on the path: a person decides, once for each host.
            if (!await askUser(refused, cancellationToken))
            {
                throw;
            }

            options.Algorithms = SshAlgorithms.Legacy;
            connection = await SshConnection.ConnectAsync(options, cancellationToken);
        }
        // README:end

        return connection;
    }

    private static Func<SshAlgorithmException, CancellationToken, Task<bool>> Answer(
        List<SshAlgorithmException> asked,
        bool isYes
    ) =>
        (refused, _) =>
        {
            asked.Add(refused);
            return Task.FromResult(isYes);
        };

    // Every connect gets a scripted server of its own, because one of them serves a single connection. It offers what
    // tools/remote/offers.json records of Dropbear 2013.60, or of its ciphers those that the test keeps, and shows a key of
    // 1,024 bits.
    private sealed class OldHost(Func<string, bool>? keepsCipher = null) : ConnectionRoute, IAsyncDisposable
    {
        private readonly RecordedOffer _offer = RecordedOffer.Of("dropbear-2013.60");
        private readonly List<SshServerPeer> _servers = [];

        public int Connects => _servers.Count;

        public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
        {
            var server = new SshServerPeer(
                new SshServerPeerOptions
                {
                    Identification = _offer.Identification,
                    HostKeys = [PeerKeys.Rsa1024Host],
                    KeyExchanges = _offer.KeyExchanges,
                    HostKeyAlgorithms = _offer.HostKeys,
                    Ciphers = [.. _offer.Ciphers.Where(cipher => keepsCipher is null || keepsCipher(cipher))],
                    Macs = _offer.Macs,
                    Markers = [],
                }
            );
            _servers.Add(server);
            return server.Route.OpenAsync(request, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (SshServerPeer server in _servers)
            {
                await server.DisposeAsync();
            }
        }
    }
}
