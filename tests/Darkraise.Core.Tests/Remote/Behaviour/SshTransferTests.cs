using System.Diagnostics;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Many bytes, for which one set of keys is not enough.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshTransferTests(ITestOutputHelper output)
{
    private const int Length = 64 * 1024 * 1024;
    private const int ChunkLength = 64 * 1024;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // A byte that is lost, doubled or out of place while the keys change shows, because no part of the stream repeats. The keys
    // come from P-521: about every second shared secret of it starts with a zero byte, which has no place in the exchange hash.
    // An old server has no curves, and a group of 2,048 bits takes their place there.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Both_ways_stay_whole_while_the_keys_are_replaced(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        var newKeys = new MatchingLines(LogLevel.Debug, "has new keys.");
        SshConnectionOptions options = announced.ConnectOptions();
        SshKeyExchangeAlgorithm keyExchange = announced.IsLegacy
            ? SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1
            : SshKeyExchangeAlgorithm.EcdhNistP521;
        options.Algorithms = options.Algorithms with { KeyExchanges = [keyExchange] };
        options.RekeyAfterBytes = 4 * 1024 * 1024;
        options.Logger = newKeys;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        await using SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token);
        var watch = Stopwatch.StartNew();

        Task writing = WriteAsync(command.StandardInput);
        await ReadAsync(command.StandardOutput);
        await writing;

        Assert.Equal(new TerminalExit(0), await command.Completion.WaitAsync(Token));

        // The first keys count too. How many follow depends on how much is under way when they are asked for.
        int replaced = newKeys.Count - 1;
        output.WriteLine($"{server}: 64 MiB each way in {watch.ElapsedMilliseconds} ms, with new keys {replaced} times.");
        Assert.True(replaced >= 4, $"The keys were replaced {replaced} times.");
    }

    private static async Task WriteAsync(Stream input)
    {
        var bytes = new Random(Length);
        byte[] chunk = new byte[ChunkLength];
        for (int sent = 0; sent < Length; sent += ChunkLength)
        {
            bytes.NextBytes(chunk);
            await input.WriteAsync(chunk, Token);
        }

        await input.DisposeAsync();
    }

    private static async Task ReadAsync(Stream echo)
    {
        var bytes = new Random(Length);
        byte[] expected = new byte[ChunkLength];
        byte[] chunk = new byte[ChunkLength];
        for (int read = 0; read < Length; read += ChunkLength)
        {
            bytes.NextBytes(expected);
            await echo.ReadExactlyAsync(chunk, Token);
            Assert.True(chunk.AsSpan().SequenceEqual(expected), $"The {ChunkLength} bytes from {read} on are others.");
        }

        Assert.Equal(0, await echo.ReadAsync(chunk, Token));
    }
}
