using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// The algorithms of the module against other people's implementations of them.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshAlgorithmTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Every connection has one algorithm of each kind to agree on, and takes the next ones, until none is left. The two ciphers
    // in counter mode stand side by side in the list, so they get both MACs. With an algorithm that no server has a key for there is
    // no connection.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task Each_algorithm_that_a_server_shares_with_the_policy_works(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        RecordedOffer offer = RecordedOffer.Of(server);
        SshAlgorithms policy = SshAlgorithms.Modern;
        SshKeyExchangeAlgorithm[] keyExchanges =
        [
            .. policy.KeyExchanges.Where(each => offer.KeyExchanges.Contains(SshAlgorithms.NameOf(each))),
        ];
        SshSignatureAlgorithm[] hostKeys =
        [
            .. policy.HostKeys.Where(each => offer.HostKeys.Contains(SshAlgorithms.NameOf(each))),
        ];
        SshMacAlgorithm[] macs = [.. policy.Macs.Where(each => offer.Macs.Contains(SshAlgorithms.NameOf(each)))];
        SshCipherAlgorithm[] ciphers =
        [
            .. policy.Ciphers.Where(each => offer.Ciphers.Contains(SshAlgorithms.NameOf(each)) && IsUsable(each)),
        ];
        var failures = new List<string>();

        for (int i = 0; i < Math.Max(keyExchanges.Length, Math.Max(hostKeys.Length, ciphers.Length)); i++)
        {
            SshAlgorithms only = policy with
            {
                KeyExchanges = [keyExchanges[i % keyExchanges.Length]],
                HostKeys = [hostKeys[i % hostKeys.Length]],
                Ciphers = [ciphers[i % ciphers.Length]],
                Macs = macs.Length == 0 ? policy.Macs : [macs[i % macs.Length]],
            };
            try
            {
                await UseAsync(announced, only);
            }
            catch (Exception e) when (e is RemoteException or AssertionFailedException)
            {
                failures.Add($"{only.KeyExchanges[0]}, {only.HostKeys[0]}, {only.Ciphers[0]}, {only.Macs[0]}: {e.Message}");
            }
        }

        Assert.True(failures.Count == 0, string.Join('\n', failures));
        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            UseAsync(announced, policy with { HostKeys = [SshSignatureAlgorithm.SecurityKeyEd25519] })
        );
        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
        Assert.False(refused.LegacyWouldHelp);
        if (!offer.IsStrict)
        {
            await RefuseChaChaAsync(announced);
        }

        // A cipher in counter mode needs a MAC, and ChaCha20 a server with strict key exchange.
        bool IsUsable(SshCipherAlgorithm cipher) =>
            IsCounterMode(cipher) ? macs.Length > 0 : offer.IsStrict || cipher != SshCipherAlgorithm.ChaCha20Poly1305;
    }

    private static async Task UseAsync(RemoteServer announced, SshAlgorithms only)
    {
        SshConnectionOptions options = announced.ConnectOptions();
        options.Algorithms = only;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        SshConnectionInfo info = connection.Info;
        Assert.Equal(only.KeyExchanges[0], info.KeyExchange);
        Assert.Equal(only.HostKeys[0], info.HostKeyAlgorithm);
        Assert.Equal(only.Ciphers[0], info.CipherToServer);
        Assert.Equal(only.Ciphers[0], info.CipherToClient);
        SshMacAlgorithm? mac = IsCounterMode(only.Ciphers[0]) ? only.Macs[0] : null;
        Assert.Equal(mac, info.MacToServer);
        Assert.Equal(mac, info.MacToClient);

        Assert.Equal("works", await connection.AskAsync("printf works"));
    }

    // Such a server would take it. Packets could be cut out of the start of the connection then, and nobody would notice
    // (CVE-2023-48795).
    private static async Task RefuseChaChaAsync(RemoteServer announced)
    {
        SshConnectionOptions options = announced.ConnectOptions();
        options.Algorithms = SshAlgorithms.Modern with { Ciphers = [SshCipherAlgorithm.ChaCha20Poly1305] };

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        Assert.Equal(SshAlgorithmKind.Cipher, refused.Kind);
        Assert.Contains("strict key exchange", refused.Message, StringComparison.Ordinal);
    }

    private static bool IsCounterMode(SshCipherAlgorithm cipher) =>
        cipher is SshCipherAlgorithm.Aes256Ctr or SshCipherAlgorithm.Aes128Ctr;
}
