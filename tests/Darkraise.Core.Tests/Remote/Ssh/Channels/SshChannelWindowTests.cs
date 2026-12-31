using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// What the server may send on a channel, and what all channels together may have to hold.
public sealed class SshChannelWindowTests
{
    private const int KiB = 1024;
    private const int MiB = 1024 * KiB;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // With a half given back at a time, no more than half of the window could be on its way.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_quarter_that_was_read_is_given_back()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        byte[] packet = new byte[32 * KiB];
        for (int i = 0; i < 32; i++)
        {
            server.Send(SshMessage.ChannelData, channel.Id, packet);
        }

        await server.SettleAsync(probe);
        await ReadAsync(channel, (512 * KiB) - 1);
        Assert.Empty(await server.FlushAsync(probe));
        await ReadAsync(channel, 1);
        Assert.Equal(new[] { $"ADJUST 1000 {512 * KiB}" }, await server.FlushAsync(probe));

        // While one waits to leave, what is read adds to it.
        server.Link.HoldsSends = true;
        await ReadAsync(channel, 512 * KiB);
        server.Send(SshMessage.ChannelData, channel.Id, packet);
        await ReadAsync(channel, 32 * KiB);
        server.Link.HoldsSends = false;
        Assert.Equal(new[] { $"ADJUST 1000 {544 * KiB}" }, await server.FlushAsync(probe));
    }

    // A window in 100 ms: the server stands still for most of the time. The channel doubles its window as long as its reader
    // gets half of it within two round trips and had to wait for it.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_reader_that_keeps_up_gets_a_larger_window()
    {
        var clock = new ManualClock();
        await using var server = new ChannelServer(new RemoteLimits { MaxChannelWindow = 8 * MiB }, clock);
        SshChannel channel = await OpenAsync(server, clock, TimeSpan.FromMilliseconds(100));
        SshChannel probe = await OpenAsync(server, clock, TimeSpan.FromMilliseconds(100));

        // Half of 2 MiB, in the last moment: the opening of the probe took 100 ms of the 200.
        Assert.Equal(
            Adjustments(channel, 512 * KiB, (512 * KiB) + (2 * MiB)),
            await PushAsync(server, channel, probe, 1 * MiB, clock, TimeSpan.FromMilliseconds(100))
        );

        // Half of 4 MiB. A quarter of it is 1 MiB.
        Assert.Equal(
            Adjustments(channel, 1 * MiB, (1 * MiB) + (4 * MiB)),
            await PushAsync(server, channel, probe, 2 * MiB, clock, TimeSpan.FromMilliseconds(200))
        );

        // 8 MiB is as far as it goes.
        Assert.Equal(
            Adjustments(channel, 2 * MiB, 2 * MiB),
            await PushAsync(server, channel, probe, 4 * MiB, clock, TimeSpan.Zero)
        );
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_link_that_is_slower_than_its_window_keeps_the_window()
    {
        var clock = new ManualClock();
        await using var server = new ChannelServer(time: clock);
        SshChannel channel = await OpenAsync(server, clock, TimeSpan.FromMilliseconds(100));
        SshChannel probe = await OpenAsync(server, clock, TimeSpan.FromMilliseconds(100));

        Assert.Equal(
            Adjustments(channel, 512 * KiB, 512 * KiB),
            await PushAsync(server, channel, probe, 1 * MiB, clock, TimeSpan.FromMilliseconds(101))
        );
    }

    // It finds all of it in the buffer, which a larger window would only make longer.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_reader_that_lags_keeps_its_window()
    {
        var clock = new ManualClock();
        await using var server = new ChannelServer(time: clock);
        SshChannel channel = await OpenAsync(server, clock, TimeSpan.FromMilliseconds(100));
        SshChannel probe = await OpenAsync(server, clock, TimeSpan.FromMilliseconds(100));
        for (int round = 0; round < 2; round++)
        {
            for (int i = 0; i < 32; i++)
            {
                server.Send(SshMessage.ChannelData, channel.Id, new byte[32 * KiB]);
            }

            await server.SettleAsync(probe);
            for (int half = 0; half < 2; half++)
            {
                await ReadAsync(channel, 512 * KiB);
                Assert.Equal(Adjustments(channel, 512 * KiB), await server.FlushAsync(probe));
            }

            // Then it waits for every packet, and the link is too slow. That it has waited here counts for nothing in the next
            // round.
            Assert.Equal(
                Adjustments(channel, 512 * KiB, 512 * KiB),
                await PushAsync(server, channel, probe, 1 * MiB, clock, TimeSpan.FromMilliseconds(201))
            );
        }
    }

    // 6 MiB for two channels: one of them grows to 4 MiB and no further. All of it comes back when the channel is gone, or
    // the next one could not do the same.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_window_grows_as_far_as_the_sum_lets_it()
    {
        var clock = new ManualClock();
        await using var server = new ChannelServer(new RemoteLimits { MaxChannels = 2, MaxTotalWindow = 6 * MiB }, clock);
        SshChannel probe = await OpenAsync(server, clock, TimeSpan.FromMilliseconds(100));
        for (int round = 0; round < 2; round++)
        {
            SshChannel channel = await OpenAsync(server, clock, TimeSpan.FromMilliseconds(100));
            Assert.Equal(
                Adjustments(channel, 512 * KiB, (512 * KiB) + (2 * MiB)),
                await PushAsync(server, channel, probe, 1 * MiB, clock, TimeSpan.Zero)
            );
            Assert.Equal(
                Adjustments(channel, 1 * MiB, 1 * MiB),
                await PushAsync(server, channel, probe, 2 * MiB, clock, TimeSpan.Zero)
            );
            await channel.DisposeAsync();
            await server.ExpectAsync("CLOSE 1001");
            server.Send(SshMessage.ChannelClose, channel.Id);
            await server.SettleAsync(probe);
        }
    }

    // Every answer of the server measures the round trip, a refusal too. Neither the first one counts nor the last one.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData("a request")]
    [InlineData("a global request")]
    [InlineData("an open")]
    public async Task The_smallest_round_trip_is_the_measure(string asked)
    {
        var clock = new ManualClock();
        await using var server = new ChannelServer(time: clock);
        SshChannel channel = await OpenAsync(server, clock, TimeSpan.FromSeconds(10));
        Task answered = asked switch
        {
            "a request" => channel.RequestAsync("a", ReadOnlyMemory<byte>.Empty, Token),
            "a global request" => server.Client.RequestAsync("a", ReadOnlyMemory<byte>.Empty, Token),
            _ => Assert.ThrowsAsync<SshChannelException>(() => server.StartOpening()),
        };
        await server.ReceiveAsync();
        clock.Advance(TimeSpan.FromMilliseconds(10));
        byte[] refusal = asked switch
        {
            "a request" => ChannelServer.Message(SshMessage.ChannelFailure, channel.Id),
            "a global request" => ChannelServer.Message(SshMessage.RequestFailure),
            _ => ChannelServer.Message(SshMessage.ChannelOpenFailure, 1, 4, "", ""),
        };
        server.Link.Deliver(refusal);
        await answered;
        SshChannel probe = await OpenAsync(server, clock, TimeSpan.FromSeconds(10));

        foreach ((int milliseconds, int growth) in new[] { (11, 0), (21, 0), (20, 2 * MiB) })
        {
            Assert.Equal(
                Adjustments(channel, 512 * KiB, (512 * KiB) + growth),
                await PushAsync(server, channel, probe, 1 * MiB, clock, TimeSpan.FromMilliseconds(milliseconds))
            );
        }
    }

    // Its windows add up to more than the 256 MiB of MaxTotalWindow if each channel got what the first ones get.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task All_1024_channels_open_and_the_last_ones_with_one_packet()
    {
        await using var server = new ChannelServer();
        long sum = 0;
        int full = 0;
        for (int count = 0; count < 1_024; count++)
        {
            Task<SshChannel> opening = server.StartOpening();
            byte[] open = await server.ReceiveAsync();
            long left = (256 * MiB) - sum - (32L * KiB * (1_024 - count - 1));
            uint expected = (uint)Math.Min(2 * MiB, left);
            Assert.Equal($"OPEN session {count} {expected} {32 * KiB}", ChannelServer.Describe(open));
            Assert.InRange(left, 32 * KiB, 256 * MiB);
            sum += expected;
            full += expected == 2 * MiB ? 1 : 0;
            server.Confirm(open);
            await opening;
        }

        Assert.Equal(113, full);
        Assert.InRange(sum, 0, 256 * MiB);
        Assert.Equal(1_024, server.Client.Count);
        await Assert.ThrowsAsync<SshChannelException>(() => server.StartOpening());
    }

    // T is MaxTotalWindow. What windows hold above the first one is at most T/2, and all together leave one packet for each
    // channel that may still come.
    [Fact]
    public void Growth_leaves_room_for_the_channels_that_are_still_to_come()
    {
        var limits = new RemoteLimits
        {
            MaxChannels = 10,
            MaxChannelPacketLength = 100,
            InitialChannelWindow = 1_000,
            MaxChannelWindow = 1_000_000,
            MaxTotalWindow = 10_000,
        };
        var budget = new SshChannelBudget(limits);
        Assert.True(budget.TryOpen(out int first));
        Assert.True(budget.TryOpen(out int second));
        Assert.Equal((1_000, 1_000), (first, second));

        // 5,000 is half of the whole: 1,000 to 6,000 is all that both may grow together.
        Assert.False(budget.TryGrow(1_000, 6_001));
        Assert.True(budget.TryGrow(1_000, 5_000));
        Assert.False(budget.TryGrow(1_000, 2_001));
        Assert.True(budget.TryGrow(1_000, 2_000));

        // The sum is 7,000. Of the 3,000 left, the seven channels behind the next one keep 700.
        Assert.True(budget.TryOpen(out int third));
        Assert.True(budget.TryOpen(out int fourth));
        Assert.True(budget.TryOpen(out int fifth));
        Assert.Equal((1_000, 1_000, 500), (third, fourth, fifth));
        for (int i = 5; i < 10; i++)
        {
            Assert.True(budget.TryOpen(out int smallest));
            Assert.Equal(100, smallest);
        }

        Assert.False(budget.TryOpen(out _));
        Assert.Equal(10, budget.Count);

        // A small window may not grow either, while the sum is at its bound, and may when a large one has left.
        Assert.False(budget.TryGrow(100, 200));
        budget.Leave(5_000);
        Assert.Equal(9, budget.Count);
        Assert.True(budget.TryGrow(100, 200));
        Assert.True(budget.TryOpen(out int next));
        Assert.Equal(1_000, next);
    }

    // Whatever the order in which channels open, grow and leave on many threads, all of it comes back.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_budget_is_whole_again_when_all_have_left()
    {
        var limits = new RemoteLimits
        {
            MaxChannels = 8,
            MaxChannelPacketLength = 100,
            InitialChannelWindow = 1_000,
            MaxTotalWindow = 6_000,
        };
        var budget = new SshChannelBudget(limits);

        await Task.WhenAll(
            Enumerable
                .Range(0, 4)
                .Select(seed =>
                    Task.Run(
                        () =>
                        {
                            var random = new Random(seed);
                            var windows = new List<int>();
                            for (int i = 0; i < 20_000; i++)
                            {
                                int choice = random.Next(3);
                                if (choice == 0 && budget.TryOpen(out int window))
                                {
                                    Assert.InRange(window, 100, 1_000);
                                    windows.Add(window);
                                }
                                else if (choice == 1 && windows.Count > 0 && budget.TryGrow(windows[^1], 2 * windows[^1]))
                                {
                                    windows[^1] *= 2;
                                }
                                else if (choice == 2 && windows.Count > 0)
                                {
                                    budget.Leave(windows[^1]);
                                    windows.RemoveAt(windows.Count - 1);
                                }
                            }

                            windows.ForEach(budget.Leave);
                        },
                        Token
                    )
                )
        );

        // As at the beginning: the sixth gets what the two behind it leave of the 6,000.
        Assert.Equal(0, budget.Count);
        int[] opened = [.. Enumerable.Range(0, 8).Select(_ => budget.TryOpen(out int window) ? window : -1)];
        Assert.Equal(new[] { 1_000, 1_000, 1_000, 1_000, 1_000, 800, 100, 100 }, opened);
        Assert.False(budget.TryGrow(100, 200));
        budget.Leave(1_000);
        Assert.True(budget.TryGrow(800, 1_600));
    }

    // Opens a channel over a link with this round trip.
    private static async Task<SshChannel> OpenAsync(ChannelServer server, ManualClock clock, TimeSpan roundTrip)
    {
        Task<SshChannel> opening = server.StartOpening();
        byte[] open = await server.ReceiveAsync();
        clock.Advance(roundTrip);
        server.Confirm(open);
        return await opening;
    }

    // The server sends so much in packets of 32 KiB, each to a read that waits for it, and the time passes before the last
    // one. Returns what the client has said to it, asked after each packet: what it reads while an adjustment waits to leave
    // would go along with that one.
    private static async Task<string[]> PushAsync(
        ChannelServer server,
        SshChannel channel,
        SshChannel probe,
        int length,
        ManualClock clock,
        TimeSpan time
    )
    {
        byte[] packet = new byte[32 * KiB];
        byte[] buffer = new byte[32 * KiB];
        var lines = new List<string>();
        for (int sent = 0; sent < length; sent += packet.Length)
        {
            Task<int> read = channel.ReadAsync(buffer, Token).AsTask();
            if (sent + packet.Length == length)
            {
                clock.Advance(time);
            }

            server.Send(SshMessage.ChannelData, channel.Id, packet);
            Assert.Equal(packet.Length, await read);
            lines.AddRange(await server.FlushAsync(probe));
        }

        return [.. lines];
    }

    private static string[] Adjustments(SshChannel channel, params int[] bytes) =>
        [.. bytes.Select(count => $"ADJUST {ChannelServer.PeerId(channel.Id)} {count}")];

    private static async Task ReadAsync(SshChannel channel, int length)
    {
        byte[] buffer = new byte[length];
        while (length > 0)
        {
            length -= await channel.ReadAsync(buffer.AsMemory(0, length), Token);
        }
    }
}
