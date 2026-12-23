using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// Where a caller goes on after it has waited. One that went on inside a loop would hold up every channel, and one that waited
// there for something of its own connection, as a disposal does, would wait for ever.
public sealed class SshChannelContinuationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData("read")]
    [InlineData("write")]
    [InlineData("request")]
    [InlineData("global request")]
    [InlineData("open")]
    [InlineData("completion")]
    public async Task A_caller_that_blocks_its_thread_holds_up_no_loop(string what)
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        SshChannel other = await server.OpenAsync();
        using var released = new ManualResetEventSlim();
        Task blocked;
        switch (what)
        {
            case "read":
                blocked = BlockAsync(channel.ReadAsync(new byte[1], Token).AsTask());
                server.Send(SshMessage.ChannelData, channel.Id, "x");
                break;
            case "write":
                blocked = BlockAsync(channel.WriteAsync("x"u8.ToArray(), Token).AsTask());
                server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 1);
                await server.ExpectAsync("DATA 1000 x");
                break;
            case "request":
                blocked = BlockAsync(channel.RequestAsync("a", ReadOnlyMemory<byte>.Empty, Token));
                await server.ReceiveAsync();
                server.Send(SshMessage.ChannelSuccess, channel.Id);
                break;
            case "global request":
                blocked = BlockAsync(server.Client.RequestAsync("a", ReadOnlyMemory<byte>.Empty, Token));
                await server.ReceiveAsync();
                server.Send(SshMessage.RequestSuccess);
                break;
            case "open":
                blocked = BlockAsync(server.StartOpening());
                server.Confirm(await server.ReceiveAsync());
                break;
            default:
                blocked = BlockAsync(channel.Completion);
                server.Send(SshMessage.ChannelClose, channel.Id);
                await server.ExpectAsync("CLOSE 1000");
                break;
        }

        // The other channel needs both loops.
        await other.WriteAsync("ping"u8.ToArray(), Token);
        await server.ExpectAsync("DATA 1001 ping");
        await server.SettleAsync(other);
        released.Set();
        await blocked;

        async Task BlockAsync(Task wait)
        {
            await wait.ConfigureAwait(false);
            released.Wait(Token);
        }
    }
}
