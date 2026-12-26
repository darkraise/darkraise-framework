using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// Who may ask Pageant's window next. Each test has a turn of its own, so that none waits for another test's.
public sealed class PageantTurnTests
{
    // Milliseconds; far more than a test here takes, so that an exchange that hangs fails its test.
    private const int Limit = 30_000;

    [Fact(Timeout = Limit)]
    public async Task A_second_exchange_waits_for_its_turn_without_a_thread()
    {
        const int count = 200;
        CancellationToken token = TestContext.Current.CancellationToken;
        var turn = new PageantTurn();
        using var first = new HeldExchange(token);
        var begun = new ConcurrentQueue<int>();
        Task<byte[]> holding = turn.RunAsync(first.Run, token);
        await first.Begun;
        int threads = CountThreads();

        Task<byte[]>[] waiting =
        [
            .. Enumerable
                .Range(0, count)
                .Select(i =>
                    turn.RunAsync(
                        () =>
                        {
                            Assert.True(holding.IsCompleted || first.IsReleased);
                            begun.Enqueue(i);
                            return [(byte)i];
                        },
                        token
                    )
                ),
        ];

        // Other tests have threads as well, but not half as many as these would be.
        Assert.InRange(CountThreads(), 1, threads + (count / 2));
        Assert.Empty(begun);
        Assert.All(waiting, static task => Assert.False(task.IsCompleted));

        first.Release();
        Assert.Equal(HeldExchange.Answer, await holding);
        byte[][] answers = await Task.WhenAll(waiting);
        Assert.Equal(Enumerable.Range(0, count), begun);
        Assert.Equal(Enumerable.Range(0, count).Select(static i => (byte)i), answers.Select(static answer => answer[0]));
    }

    [Fact(Timeout = Limit)]
    public async Task Whoever_waits_or_comes_fails_at_once_when_the_caller_of_the_running_one_has_left()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var turn = new PageantTurn();
        using var first = new HeldExchange(token);
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(token);
        int others = 0;
        byte[] Other()
        {
            Interlocked.Increment(ref others);
            return [2];
        }

        Task<byte[]> holding = turn.RunAsync(first.Run, leaving.Token);
        await first.Begun;
        Task<byte[]> waiting = turn.RunAsync(Other, token);
        Task<byte[]> alsoWaiting = turn.RunAsync(Other, token);
        Assert.False(waiting.IsCompleted);

        await leaving.CancelAsync();

        foreach (Task<byte[]> refused in new[] { waiting, alsoWaiting, turn.RunAsync(Other, token) })
        {
            RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                refused.WaitAsync(TimeSpan.FromSeconds(5), token)
            );
            Assert.Equal("Pageant still waits for its user.", error.Message);
            Assert.True(error.IsTransient);
        }

        // All that while the thread is still with Pageant.
        Assert.False(holding.IsCompleted);
        Assert.Equal(0, others);

        first.Release();
        Assert.Equal(HeldExchange.Answer, await holding);
        Assert.Equal([2], await turn.RunAsync(Other, token));
    }

    // The one that leaves holds nothing, so nobody else is to notice.
    [Fact(Timeout = Limit)]
    public async Task One_that_leaves_while_it_waits_is_passed_over()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var turn = new PageantTurn();
        using var first = new HeldExchange(token);
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(token);
        bool isLeaverAsked = false;
        Task<byte[]> holding = turn.RunAsync(first.Run, token);
        await first.Begun;
        Task<byte[]> leaver = turn.RunAsync(
            () =>
            {
                isLeaverAsked = true;
                return [];
            },
            leaving.Token
        );
        Task<byte[]> last = turn.RunAsync(static () => [3], token);

        await leaving.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaver);
        Assert.False(holding.IsCompleted);
        Assert.False(last.IsCompleted);
        first.Release();
        Assert.Equal(HeldExchange.Answer, await holding);
        Assert.Equal([3], await last);
        Assert.False(isLeaverAsked);
    }

    [Fact(Timeout = Limit)]
    public async Task An_exchange_that_fails_gives_its_turn_back()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var turn = new PageantTurn();
        var failure = new InvalidOperationException("Nothing was sent.");

        Assert.Same(
            failure,
            await Assert.ThrowsAsync<InvalidOperationException>(() => turn.RunAsync(() => throw failure, token))
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            turn.RunAsync(static () => [1], new CancellationToken(canceled: true))
        );
        Assert.Equal([2], await turn.RunAsync(static () => [2], token));
    }

    // Callers leave at any moment, also at the one when their turn comes. The turn is neither lost nor given to two.
    [Fact(Timeout = Limit)]
    public async Task The_turn_survives_callers_that_leave_at_any_moment()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var turn = new PageantTurn();
        int running = 0;
        int most = 0;
        byte[] Exchange()
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            Thread.SpinWait(200);
            Interlocked.Decrement(ref running);
            return [1];
        }

        async Task CallAsync(int seed)
        {
            var random = new Random(seed);
            for (int i = 0; i < 100; i++)
            {
                using var leaving = CancellationTokenSource.CreateLinkedTokenSource(token);
                Task<byte[]> call = turn.RunAsync(Exchange, leaving.Token);
                await Task.Run(() => Thread.SpinWait(random.Next(20_000)), token);
                await leaving.CancelAsync();
                try
                {
                    await call;
                }
                catch (Exception error) when (error is OperationCanceledException or RemoteConnectionException) { }
            }
        }

        await Task.WhenAll(Enumerable.Range(0, 8).Select(seed => Task.Run(() => CallAsync(seed), token)));

        Assert.Equal(1, most);
        Assert.Equal([2], await turn.RunAsync(static () => [2], token));
    }

    private static int CountThreads()
    {
        using var process = Process.GetCurrentProcess();
        return process.Threads.Count;
    }
}

// An exchange that lasts until the test lets it go, as one does while Pageant asks its user.
internal sealed class HeldExchange(CancellationToken cancellationToken) : IDisposable
{
    private readonly ManualResetEventSlim _release = new();
    private readonly TaskCompletionSource _begun = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static byte[] Answer { get; } = FakePageant.WithLength([12, 1]);

    public Task Begun => _begun.Task;

    public bool IsReleased => _release.IsSet;

    public byte[] Run()
    {
        Hold();
        return Answer;
    }

    public void Hold()
    {
        _begun.TrySetResult();
        _release.Wait(cancellationToken);
    }

    public void Release() => _release.Set();

    // Its thread may still be about to leave the wait, and without a timer the event holds nothing but memory.
    public void Dispose() => _release.Set();
}
