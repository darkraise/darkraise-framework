using System.Net.NetworkInformation;
using Darkraise.Net;
using Darkraise.Net.Watching;
using Darkraise.Tests.Net.Routing;

namespace Darkraise.Tests.Net;

// Each ping is one that the test answers; none goes out.
public sealed class PingerTests
{
    private const string Host = "192.0.2.9";

    private static readonly PingProbe Lost = new(IPStatus.TimedOut, null, 0);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_answer_is_the_average_of_the_attempts(bool blocking)
    {
        var sent = 0;
        using var pinger = Answering(() => Reply(10 * ++sent));

        Assert.Equal(20, await PingAsync(pinger, blocking, 3));
        Assert.Equal(3, sent);
    }

    [Theory]
    [InlineData(false, "lost")]
    [InlineData(true, "lost")]
    [InlineData(false, "failed")]
    [InlineData(true, "failed")]
    public async Task The_first_attempt_that_gets_no_answer_ends_the_ping(bool blocking, string outcome)
    {
        var sent = 0;
        using var pinger = Answering(() =>
            ++sent == 1 ? Reply(10)
            : outcome == "lost" ? Lost
            : throw new PingException("The network is down.")
        );

        Assert.Equal(NetConstants.PingFailedValue, await PingAsync(pinger, blocking, 4));
        Assert.Equal(2, sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_call_that_waits_when_the_pinger_is_disposed_ends(bool blocking)
    {
        var sent = 0;
        var answer = new TaskCompletionSource<PingProbe>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pinger = new Pinger(
            (_, _) => Reply(Interlocked.Increment(ref sent)),
            (_, _, _) =>
            {
                Interlocked.Increment(ref sent);
                return answer.Task;
            }
        );
        var inProgress = pinger.PingAsync(Host, 1);
        var waiting = blocking ? await BlockedAsync(() => pinger.Ping(Host, 1)) : pinger.PingAsync(Host, 1);
        Assert.False(waiting.IsCompleted);

        pinger.Dispose();
        pinger.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => ScriptedRoute.Limited(waiting));
        Assert.False(inProgress.IsCompleted);
        answer.SetResult(Reply(8));
        await ScriptedRoute.Limited(inProgress);
        Assert.Equal(8, await inProgress);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => PingAsync(pinger, blocking, 1));
        Assert.Equal(1, sent);
    }

    // Not "no answer": the host may be alive.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task A_ping_that_the_disposal_breaks_off_says_so(bool blocking, bool wrapped)
    {
        var disposed = new ObjectDisposedException("System.Net.NetworkInformation.Ping");
        Pinger? pinger = null;
        pinger = Answering(() =>
        {
            pinger!.Dispose();
            throw wrapped ? new PingException("broken off", disposed) : disposed;
        });

        await Assert.ThrowsAsync<ObjectDisposedException>(() => PingAsync(pinger, blocking, 3));
    }

    [Fact]
    public async Task A_cancelled_call_throws_while_it_waits_and_gives_no_turn_away()
    {
        var answer = new TaskCompletionSource<PingProbe>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pinger = new Pinger((_, _) => Reply(4), (_, _, _) => answer.Task);
        using var caller = new CancellationTokenSource();
        var inProgress = pinger.PingAsync(Host, 1);
        var waiting = pinger.PingAsync(Host, 1, cancellationToken: caller.Token);

        await caller.CancelAsync();

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScriptedRoute.Limited(waiting));
        Assert.Equal(caller.Token, cancelled.CancellationToken);
        var next = pinger.PingAsync(Host, 1);
        Assert.False(next.IsCompleted);
        answer.SetResult(Reply(8));
        await ScriptedRoute.Limited(Task.WhenAll(inProgress, next));
    }

    private static Pinger Answering(Func<PingProbe> answer) =>
        new(
            (_, _) => answer(),
            async (_, _, _) =>
            {
                await Task.Yield();
                return answer();
            }
        );

    private static Task<int> PingAsync(Pinger pinger, bool blocking, int attempts) =>
        blocking ? Task.Run(() => pinger.Ping(Host, attempts)) : pinger.PingAsync(Host, attempts);

    private static PingProbe Reply(long milliseconds) => new(IPStatus.Success, null, milliseconds);

    // The call on a thread of its own, once that thread waits.
    private static async Task<Task<int>> BlockedAsync(Func<int> call)
    {
        var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                result.SetResult(call());
            }
            catch (Exception exception)
            {
                result.SetException(exception);
            }
        })
        {
            IsBackground = true,
        };
        thread.Start();
        await ScriptedRoute.UntilAsync(() => (thread.ThreadState & ThreadState.WaitSleepJoin) != 0 || result.Task.IsCompleted);
        return result.Task;
    }
}
