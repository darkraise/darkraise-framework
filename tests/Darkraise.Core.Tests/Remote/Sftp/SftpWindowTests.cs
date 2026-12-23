using Darkraise.Remote;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// The room of one transfer: who gets it, when it grows, and who holds the share of an answer.
public sealed class SftpWindowTests
{
    private const int MiB = 1024 * 1024;

    // What a window starts with when the limit is larger.
    private const int Initial = 2 * MiB;

    private static readonly TimeSpan RoundTrip = TimeSpan.FromMilliseconds(100);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(32 * MiB, 2 * MiB)]
    [InlineData(2 * MiB, 2 * MiB)]
    [InlineData(100_000, 100_000)]
    public void A_window_starts_at_2_MiB_or_at_the_limit(int limit, int size) => Assert.Equal(size, WindowOf(limit).Size);

    [Fact]
    public void No_more_is_given_out_than_the_window_holds()
    {
        SftpWindow window = WindowOf(100_000);

        Assert.True(window.TryTake(60_000));
        Assert.False(window.TryTake(40_001));
        Assert.True(window.TryTake(40_000));
        Assert.False(window.TryTake(1));

        window.Give(40_000);
        Assert.False(window.TryTake(40_001));
        Assert.True(window.TryTake(40_000));
        Assert.Equal(100_000, window.Size);
    }

    // Where the limit is below the length of one request, a transfer goes on with one at a time.
    [Fact]
    public void A_request_that_is_larger_than_the_window_goes_alone()
    {
        SftpWindow window = WindowOf(100_000);

        Assert.True(window.TryTake(250_000));
        Assert.False(window.TryTake(1));
        window.Give(250_000);

        Assert.True(window.TryTake(1));
        Assert.False(window.TryTake(250_000));
    }

    // The round trip is 100 ms, or 1,000,000 ticks. Whether somebody was short of room meanwhile, and how long the window took to
    // come back.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(true, 1L, true)]
    [InlineData(true, 2_000_000L, true)]
    [InlineData(true, 2_000_001L, false)]
    [InlineData(false, 1_000_000L, false)]
    public async Task The_window_doubles_when_it_is_what_holds_the_transfer_up(bool isShort, long ticks, bool doubles)
    {
        SftpSessionLinkForTests link = await OpenAsync();
        var window = new SftpWindow(link.Session);
        Assert.True(window.TryTake(Initial / 2));
        Assert.True(window.TryTake(Initial / 2));
        if (isShort)
        {
            Assert.False(window.TryTake(1));
        }

        link.Clock.Advance(TimeSpan.FromTicks(ticks));
        window.Give(Initial / 2);
        Assert.Equal(Initial, window.Size);
        window.Give(Initial / 2);

        Assert.Equal(doubles ? 2 * Initial : Initial, window.Size);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task The_window_grows_up_to_the_limit()
    {
        SftpSessionLinkForTests link = await OpenAsync(new RemoteLimits { MaxTransferWindow = 5 * MiB });
        var window = new SftpWindow(link.Session);

        List<long> sizes = [];
        for (int i = 0; i < 3; i++)
        {
            Exhaust(window);
            link.Clock.Advance(RoundTrip);
            window.Give((int)window.Size);
            sizes.Add(window.Size);
        }

        Assert.Equal([4 * MiB, 5 * MiB, 5 * MiB], sizes);
    }

    // Each window that came back is measured by itself: a slow one keeps nothing from growing later, and a rest between two files
    // says nothing about the line.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Only_the_time_of_the_window_itself_counts()
    {
        SftpSessionLinkForTests link = await OpenAsync();
        var window = new SftpWindow(link.Session);

        Exhaust(window);
        link.Clock.Advance(TimeSpan.FromSeconds(1));
        window.Give(Initial);
        Assert.Equal(Initial, window.Size);

        Assert.True(window.TryTake(1_000));
        window.Give(1_000);
        link.Clock.Advance(TimeSpan.FromMinutes(1));
        Exhaust(window);
        link.Clock.Advance(RoundTrip);
        window.Give(Initial);
        Assert.Equal(2 * Initial, window.Size);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Whoever_waits_is_served_in_his_turn_and_before_anybody_else()
    {
        SftpWindow window = WindowOf(100_000);
        Assert.True(window.TryTake(100_000));
        Task first = window.TakeAsync(60_000, Token).AsTask();
        Task second = window.TakeAsync(50_000, Token).AsTask();
        Task third = window.TakeAsync(10_000, Token).AsTask();

        // There would be room for the second now, or for the third, but the first is before them.
        window.Give(50_000);
        Assert.False(window.TryTake(1));
        Assert.False(first.IsCompleted || second.IsCompleted || third.IsCompleted);

        window.Give(10_000);
        await first.WaitAsync(Token);
        Assert.False(second.IsCompleted || third.IsCompleted);

        window.Give(60_000);
        await second.WaitAsync(Token);
        await third.WaitAsync(Token);
        Assert.False(window.TryTake(1));
        window.Give(100_000);
        Assert.True(window.TryTake(100_000));
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_cancelled_wait_takes_nothing_and_lets_the_next_one_in()
    {
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        SftpWindow window = WindowOf(100_000);
        Assert.True(window.TryTake(90_000));
        Task first = window.TakeAsync(50_000, cancelling.Token).AsTask();
        Task second = window.TakeAsync(10_000, Token).AsTask();
        Assert.False(second.IsCompleted);

        await cancelling.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            first.WaitAsync(Token)
        );
        Assert.Equal(cancelling.Token, cancelled.CancellationToken);
        await second.WaitAsync(Token);

        // One that is cancelled from the start does not even get what is there.
        window.Give(100_000);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => window.TakeAsync(1, cancelling.Token).AsTask());
        Assert.True(window.TryTake(100_000));
    }

    // A slow disk slows the server in this way: what was not written yet is room that no request gets.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_answer_holds_its_share_until_it_is_disposed()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxTransferWindow = 1_000 });
        var window = new SftpWindow(link.Session);
        Assert.True(window.TryTake(1_000));
        SftpCall read = link.Start(SftpMessageType.Read, SftpMessageType.Data, maxData: 1_000, window, share: 1_000);
        link.Say(SftpPeerMessages.Data(read.Id, new byte[400]));

        SftpReply reply = await read.Answer.WaitAsync(Token);
        Assert.False(window.TryTake(1));

        // The 600 bytes that did not come are asked for under the share that is there.
        reply.KeepShare(600);
        Assert.Throws<ArgumentOutOfRangeException>(() => reply.KeepShare(401));
        Assert.Throws<ArgumentOutOfRangeException>(() => reply.KeepShare(-1));
        reply.Dispose();
        reply.Dispose();
        Assert.True(reply.Body.IsEmpty);
        Assert.False(window.TryTake(401));
        Assert.True(window.TryTake(400));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_share_of_an_abandoned_request_comes_back_with_its_answer(bool isThere)
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxTransferWindow = 1_000 });
        var window = new SftpWindow(link.Session);
        Assert.True(window.TryTake(1_000));
        SftpCall read = link.Start(SftpMessageType.Read, SftpMessageType.Data, maxData: 1_000, window, share: 1_000);
        byte[] answer = SftpPeerMessages.Data(read.Id, new byte[1_000]);
        if (isThere)
        {
            link.Say(answer);
        }

        read.Abandon();
        if (!isThere)
        {
            Assert.False(window.TryTake(1));
            link.Say(answer);
        }

        Assert.True(window.TryTake(1_000));
    }

    // Four takers on threads of their own, and room for two or three of them.
    [Fact(Timeout = 60_000)]
    public async Task Nobody_is_forgotten_and_no_more_is_out_than_the_window_holds()
    {
        const int Size = 100_000;
        SftpWindow window = WindowOf(Size);
        int taken = 0;
        int excesses = 0;

        await Task.WhenAll(Enumerable.Range(1, 4).Select(seed => Task.Run(() => TakeAndGiveAsync(new Random(seed)), Token)))
            .WaitAsync(Token);

        Assert.Equal(0, excesses);
        Assert.True(window.TryTake(Size));

        async Task TakeAndGiveAsync(Random random)
        {
            for (int i = 0; i < 1_000; i++)
            {
                int bytes = random.Next(1, 60_000);
                await window.TakeAsync(bytes, Token);
                if (Interlocked.Add(ref taken, bytes) > Size)
                {
                    Interlocked.Increment(ref excesses);
                }

                if (i % 3 == 0)
                {
                    await Task.Yield();
                }

                Interlocked.Add(ref taken, -bytes);
                window.Give(bytes);
            }
        }
    }

    private static SftpWindow WindowOf(int limit) =>
        new(SftpSessionLinkForTests.Open(new RemoteLimits { MaxTransferWindow = limit }).Session);

    // A session whose server has answered once, after 100 ms.
    private static async Task<SftpSessionLinkForTests> OpenAsync(RemoteLimits? limits = null)
    {
        var link = SftpSessionLinkForTests.Open(limits);
        SftpCall read = link.Read();
        link.Clock.Advance(RoundTrip);
        link.Say(SftpPeerMessages.Data(read.Id, []));
        (await read.Answer.WaitAsync(Token)).Dispose();
        Assert.Equal(RoundTrip, link.Session.RoundTrip);
        return link;
    }

    // Takes all of it, and then somebody is short.
    private static void Exhaust(SftpWindow window)
    {
        Assert.True(window.TryTake((int)window.Size));
        Assert.False(window.TryTake(1));
    }
}
