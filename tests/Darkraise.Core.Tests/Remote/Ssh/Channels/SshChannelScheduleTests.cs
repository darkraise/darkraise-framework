using System.Buffers.Binary;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// Many channels at once. A number says for each of them how long its writes are and what is cancelled, how much the server
// sends, and which side ends or closes the channel, and when; the threads make the order. Every byte that arrives on either
// side is held against the one that was sent.
public sealed class SshChannelScheduleTests
{
    private const int Workers = 24;
    private const int ChannelsOfEach = 4;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Every_byte_arrives_whatever_else_happens(int run)
    {
        await using var server = new ScheduledServer(run);
        Task serving = server.ServeAsync();
        Task clients = Task.WhenAll(
            Enumerable
                .Range(0, Workers)
                .Select(worker =>
                    Task.Run(
                        async () =>
                        {
                            for (int i = 0; i < ChannelsOfEach; i++)
                            {
                                await UseAsync(server, (((run * 1_000) + worker) * 10) + i);
                            }
                        },
                        Token
                    )
                )
        );

        // A server that finds a fault in what it gets says so at once, for the channels would wait for it.
        await await Task.WhenAny(clients, serving);
        await clients;

        // A channel that was cancelled while it opened is closed behind its caller's back, and answers may be on their way.
        while (!serving.IsCompleted && (server.Client.Count > 0 || server.Unanswered > 0))
        {
            await Task.Delay(1, Token);
        }

        Assert.False(server.Link.Closed.IsCompleted);
        Assert.Equal(0, server.Link.Unknown);

        // What it finds in the last messages counts too.
        await server.DisposeAsync();
        await serving;
    }

    // One channel from its open to its end.
    private static async Task UseAsync(ScheduledServer server, int seed)
    {
        var plan = new SchedulePlan(seed);
        var random = new Random(~seed);
        byte[] extra = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(extra, seed);
        using var cancel = new CancellationTokenSource();
        Task<SshChannel> opening = server.Client.OpenAsync("session", extra, SshErrorOutput.Discard, null, cancel.Token);
        if (random.Next(10) == 0)
        {
            await PassAsync(random, 4);
            await cancel.CancelAsync();
        }

        SshChannel channel;
        try
        {
            channel = await opening;
            Assert.False(plan.IsRefused);
        }
        catch (Exception e) when (e is OperationCanceledException || (e is SshChannelException && plan.IsRefused))
        {
            return;
        }

        Task<List<(int Length, bool IsSent)>> writing = WriteAsync(channel, plan, new Random(random.Next()));
        Task reading = ReadAsync(channel, plan, new Random(random.Next()));
        if (plan.DisposesEarly)
        {
            await PassAsync(random, 60);
            await channel.DisposeAsync();
        }

        List<(int Length, bool IsSent)> writes = await writing;
        await reading;
        await channel.DisposeAsync();
        CheckWrites(await server.ReceivedAsync(seed), writes);
    }

    private static async Task<List<(int Length, bool IsSent)>> WriteAsync(SshChannel channel, SchedulePlan plan, Random random)
    {
        var writes = new List<(int Length, bool IsSent)>();
        try
        {
            foreach (int length in plan.Writes)
            {
                byte[] buffer = new byte[length];
                for (int i = 0; i < length; i++)
                {
                    buffer[i] = ClientByte(writes.Count, i);
                }

                bool isSent = false;
                using var cancel = new CancellationTokenSource();
                bool cancels = random.Next(4) == 0;
                try
                {
                    Task write = channel.WriteAsync(buffer, cancels ? cancel.Token : CancellationToken.None).AsTask();
                    if (cancels)
                    {
                        await PassAsync(random, 6);
                        await cancel.CancelAsync();
                    }

                    await write;
                    isSent = true;
                }
                catch (OperationCanceledException) when (cancels)
                {
                    // What was sent of it stays sent.
                }
                finally
                {
                    // The caller has its memory back, and nothing of what stands there from here on may be sent.
                    buffer.AsSpan().Fill(byte.MaxValue);
                    writes.Add((length, isSent));
                }

                if (random.Next(5) == 0)
                {
                    int number = random.Next(100);
                    Assert.Equal(number % 2 == 0, await channel.RequestAsync("even", new[] { (byte)number }, Token));
                }
            }

            if (plan.EndsWrites)
            {
                await channel.SendEofAsync(Token);
            }
        }
        catch (SshChannelException) when (plan.End == ScheduledEnd.Close)
        {
            // The server has closed the channel in the middle of it.
        }
        catch (ObjectDisposedException) when (plan.DisposesEarly)
        {
            // This side has.
        }

        return writes;
    }

    private static async Task ReadAsync(SshChannel channel, SchedulePlan plan, Random random)
    {
        int position = 0;
        byte[] buffer = new byte[40_000];
        try
        {
            // A server that says nothing at the end of its data gives no 0 to wait for.
            while (plan.End != ScheduledEnd.None || position < plan.ServerBytes)
            {
                using var cancel = new CancellationTokenSource();
                bool cancels = random.Next(6) == 0;
                int length = random.Next(3) == 0 ? random.Next(1, 100) : random.Next(1, buffer.Length);
                int read;
                try
                {
                    Task<int> waiting = channel
                        .ReadAsync(buffer.AsMemory(0, length), cancels ? cancel.Token : CancellationToken.None)
                        .AsTask();
                    if (cancels)
                    {
                        await PassAsync(random, 3);
                        await cancel.CancelAsync();
                    }

                    read = await waiting;
                }
                catch (OperationCanceledException) when (cancels)
                {
                    continue;
                }

                if (read == 0)
                {
                    break;
                }

                for (int i = 0; i < read; i++)
                {
                    if (buffer[i] != ServerByte(plan.Seed, position + i))
                    {
                        Assert.Fail($"Byte {position + i} of the server's data is wrong.");
                    }
                }

                position += read;
            }

            Assert.Equal(plan.ServerBytes, position);
        }
        catch (ObjectDisposedException) when (plan.DisposesEarly)
        {
            // What was not read by then is gone.
        }
    }

    // The writes stand behind one another in what the server got, each whole or, when it was cut off, with its beginning.
    private static void CheckWrites(ReadOnlySpan<byte> received, List<(int Length, bool IsSent)> writes)
    {
        int position = 0;
        for (int write = 0; write < writes.Count; write++)
        {
            int length = 0;
            while (length < writes[write].Length && position < received.Length && received[position] == ClientByte(write, length))
            {
                length++;
                position++;
            }

            if (writes[write].IsSent && length < writes[write].Length)
            {
                Assert.Fail($"Of write {write} only {length} of {writes[write].Length} bytes have arrived.");
            }
        }

        Assert.Equal(received.Length, position);
    }

    // Lets the others run for a moment, a different one each time.
    private static async Task PassAsync(Random random, int most)
    {
        for (int i = random.Next(most); i > 0; i--)
        {
            await Task.Yield();
        }
    }

    // A byte of the server's data, by its position.
    internal static byte ServerByte(int seed, int position) => (byte)((position * 31) + (position >> 8) + seed);

    // A byte of a write: which write it is, of 15 at most, and where the byte stands in it. No write has a byte 0xFF.
    internal static byte ClientByte(int write, int offset) => (byte)((write << 4) | (offset & 0x0F));
}
