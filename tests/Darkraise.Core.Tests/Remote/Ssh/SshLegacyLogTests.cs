using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Behaviour;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// What the README says of an old server that an ssh_config(5) allows: the block of such a device, which is read out of it, and
// what it lists of the log, each beside the line that a whole connect writes for it.
public sealed class SshLegacyLogTests
{
    private const int Limit = 60_000;
    private const string Exchange = "diffie-hellman-group14-sha1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = Limit)]
    public async Task The_block_of_the_readme_reaches_an_old_device_and_writes_what_the_readme_lists()
    {
        using var folder = new ConfigurationFolder();
        var log = new RecordingLogger();
        await using var peer = new SshServerPeer(OldDevice());
        SshConnectionOptions options = await ResolveAsync(folder, log, Block(), "", peer);

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal("publickey", connection.Info.AuthenticationMethod);
        Assert.Equal([Exchange, "ssh-rsa", "hmac-sha1"], connection.Info.LegacyAlgorithms);
        Assert.True(connection.Info.UsesLegacy);
        string user = folder.PathOf(".ssh", "config");
        ReadmeLogLines.AssertListedAndWritten(
            log,
            (
                "what a connection to an old server uses, its algorithms and an RSA host key of fewer than 2,048 bits",
                $"Warning: 192.0.2.7:22: in use for an old server: {Exchange}, ssh-rsa, hmac-sha1, an RSA host key of 1024 bits"
            ),
            (
                "a login signed with `ssh-rsa`, with the key's fingerprint",
                $"Warning: Login to 192.0.2.7:22: the key {PeerKeys.RsaUser.PublicKey.Fingerprint} signs with ssh-rsa"
            ),
            ("a line of the user's `ssh_config` that allows such an algorithm or such a size", $"Warning: {user} line ")
        );
    }

    // So the block has no line too many, and the system's file cannot stand in for one.
    [Fact(Timeout = Limit)]
    public async Task With_any_one_line_in_the_file_of_the_system_the_old_device_is_not_reached()
    {
        string[] block = Block();
        string[] needed =
        [
            .. block.Where(line => line.StartsWith("    ", StringComparison.Ordinal) && !line.Contains("HostName")),
        ];
        Assert.Equal(5, needed.Length);
        foreach (string line in needed)
        {
            using var folder = new ConfigurationFolder();
            await using var peer = new SshServerPeer(OldDevice());
            var log = new RecordingLogger();
            SshConnectionOptions options = await ResolveAsync(folder, log, [.. block.Except([line])], line, peer);

            Exception refused = await Assert.ThrowsAnyAsync<Exception>(() => SshConnection.ConnectAsync(options, Token));

            Assert.True(
                refused
                    is SshAlgorithmException { LegacyWouldHelp: true }
                        or SshAuthenticationException { LegacyMightHelp: true },
                $"Without \"{line.Trim()}\": {refused}"
            );
            string system = folder.PathOf("etc", "ssh_config");
            ReadmeLogLines.AssertListedAndWritten(
                log,
                ("a line of the system's file that was meant to allow one and does not", $"Warning: {system} line 2: ")
            );
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_short_key_and_a_later_exchange_write_what_the_readme_lists()
    {
        List<string> exchanges = ["curve25519-sha256"];
        var log = new RecordingLogger();
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { KeyExchanges = exchanges, UserKeys = [PeerKeys.Rsa1024Host.PublicKey] }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Algorithms = SshAlgorithms.Legacy;
        options.Authentication = [new SshPublicKeyAuthentication(PeerKeys.Rsa1024Host)];
        options.Logger = log;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Empty(connection.Info.LegacyAlgorithms);
        exchanges[0] = Exchange;

        await peer.RekeyAsync().WaitAsync(Token);

        ReadmeLogLines.AssertListedAndWritten(
            log,
            (
                "a login signed by an RSA key of fewer than 2,048 bits, with its fingerprint and its size",
                $"Warning: Login to peer.test:22: the key {PeerKeys.Rsa1024Host.PublicKey.Fingerprint} signs, and has 1024 bits"
            ),
            (
                "once more when a later key exchange agrees on another such algorithm",
                $"Warning: peer.test:22: in use for an old server: {Exchange}"
            )
        );
    }

    // The lines between the fences below "Old servers".
    private static string[] Block()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Remote/README.md"));
        int start = Assert.Single(Enumerable.Range(0, readme.Length), i => readme[i] == "```sshconfig");
        return readme[(start + 1)..Array.IndexOf(readme, "```", start)];
    }

    private static SshServerPeerOptions OldDevice()
    {
        RecordedOffer offer = RecordedOffer.Of("dropbear-2013.60");
        return new SshServerPeerOptions
        {
            Identification = offer.Identification,
            HostKeys = [PeerKeys.Rsa1024Host],
            KeyExchanges = offer.KeyExchanges,
            HostKeyAlgorithms = offer.HostKeys,
            Ciphers = offer.Ciphers,
            Macs = offer.Macs,
            Markers = [],
            Methods = ["publickey"],
            UserKeys = [PeerKeys.RsaUser.PublicKey],
            LoginAlgorithms = ["ssh-rsa"],
        };
    }

    // The block in the user's file, and a line of it in the system's.
    private static async Task<SshConnectionOptions> ResolveAsync(
        ConfigurationFolder folder,
        RecordingLogger log,
        string[] block,
        string ofSystem,
        SshServerPeer peer
    )
    {
        folder.Write(PeerKeys.RsaUserFile, "key");
        folder.Write($"{NoAgent}User user\nIdentityFile ~/key\n{string.Join('\n', block)}\n", ".ssh", "config");
        folder.Write($"Host old-switch\n{ofSystem}\n", "etc", "ssh_config");
        SshHostResolver resolver = new(new SshConfiguration { Machine = folder.Machine with { Variable = static _ => null } })
        {
            ConfirmHostKey = AcceptOnceAsync,
            Logger = log,
        };
        SshConnectionOptions options = (await resolver.ResolveAsync("old-switch", Token)).Options;
        options.Route = peer.Route;
        return options;
    }
}
