using System.Net;
using System.Net.NetworkInformation;
using Darkraise.Net.Watching;

namespace Darkraise.Tests.Net.Watching;

public sealed class PingWatcherTests
{
    private const string Target = "127.0.0.1";

    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(3);

    private static readonly PingProbe Answer = new(IPStatus.Success, IPAddress.Loopback, 1);

    [Fact]
    public async Task Dispose_returns_after_the_loop_has_ended()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new PingWatcher(
            new PingWatcherOptions { IntervalMs = 1 },
            async (_, token) =>
            {
                entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException) { }

                await Task.Delay(200, CancellationToken.None);
                throw new OperationCanceledException(token);
            }
        );
        await watcher.StartAsync(Target);
        await entered.Task.WaitAsync(Guard);
        var task = watcher.WatchTask!;

        watcher.Dispose();

        Assert.True(task.IsCompleted);
        Assert.True(task.Status is TaskStatus.RanToCompletion or TaskStatus.Canceled, $"The watch task ended {task.Status}.");
        Assert.False(watcher.IsRunning);
        watcher.Dispose();
    }

    [Fact]
    public async Task A_stopped_watcher_starts_again()
    {
        var watcher = new PingWatcher(new PingWatcherOptions { IntervalMs = 1 }, Instant);

        await watcher.StartAsync(Target);
        await UntilAsync(() => watcher.CurrentResult.PacketsReceived > 0);
        var first = watcher.CurrentResult;
        await watcher.StopAsync();

        await watcher.StartAsync(Target);
        Assert.NotSame(first, watcher.CurrentResult);
        await UntilAsync(() => watcher.CurrentResult.PacketsReceived > 0);

        watcher.Dispose();
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = watcher.StartAsync(Target);
        });
    }

    [Theory]
    [InlineData("one-ping", "StartAsync")]
    [InlineData("one-ping", "StopAsync")]
    [InlineData("one-ping", "Dispose")]
    [InlineData("cancelled", "StartAsync")]
    [InlineData("cancelled", "StopAsync")]
    [InlineData("cancelled", "Dispose")]
    public async Task The_token_source_of_a_finished_run_is_disposed(string finish, string follow)
    {
        using var caller = new CancellationTokenSource();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new PingWatcher(
            new PingWatcherOptions { IntervalMs = 1, ContinuousMode = finish != "one-ping" },
            async (_, _) =>
            {
                await release.Task;
                return Answer;
            }
        );
        try
        {
            await watcher.StartAsync(Target, caller.Token);
            var source = watcher.RunTokenSource!;
            var task = watcher.WatchTask!;

            release.SetResult();
            if (finish == "cancelled")
                await caller.CancelAsync();
            await IgnoringCancellationAsync(task).WaitAsync(Guard);

            switch (follow)
            {
                case "StartAsync":
                    await watcher.StartAsync(Target);
                    break;
                case "StopAsync":
                    await watcher.StopAsync();
                    break;
                default:
                    watcher.Dispose();
                    break;
            }

            Assert.True(IsDisposed(source));
        }
        finally
        {
            watcher.Dispose();
        }
    }

    [Theory]
    [InlineData("Dispose")]
    [InlineData("StopAsync")]
    public async Task A_failed_loop_is_not_rethrown_by_Dispose_or_StopAsync(string row)
    {
        var watcher = new PingWatcher(new PingWatcherOptions { IntervalMs = 1 }, Instant);
        try
        {
            await watcher.StartAsync(new PingTarget());
            var source = watcher.RunTokenSource!;
            var task = watcher.WatchTask!;
            Assert.IsType<InvalidOperationException>(await Record.ExceptionAsync(() => task.WaitAsync(Guard)));

            if (row == "Dispose")
            {
                watcher.Dispose();
                return;
            }

            await watcher.StopAsync();

            Assert.True(IsDisposed(source));
        }
        finally
        {
            watcher.Dispose();
        }
    }

    [Fact]
    public async Task Dispose_does_not_throw_when_a_cancellation_callback_throws()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new PingWatcher(
            new PingWatcherOptions { IntervalMs = 1, TimeoutMs = 50 },
            async (_, token) =>
            {
                token.Register(() => throw new InvalidOperationException("callback"));
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return Answer;
            }
        );
        await watcher.StartAsync(Target);
        await entered.Task.WaitAsync(Guard);
        var task = watcher.WatchTask!;

        await Task.Run(watcher.Dispose).WaitAsync(Guard);

        await IgnoringCancellationAsync(task).WaitAsync(Guard);
    }

    [Fact]
    public async Task Dispose_is_bounded_when_the_ping_ignores_cancellation()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<PingProbe>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new PingWatcher(
            new PingWatcherOptions { IntervalMs = 1, TimeoutMs = 50 },
            (_, _) =>
            {
                entered.TrySetResult();
                return pending.Task;
            }
        );
        await watcher.StartAsync(Target);
        await entered.Task.WaitAsync(Guard);
        var source = watcher.RunTokenSource!;
        var task = watcher.WatchTask!;

        await Task.Run(watcher.Dispose).WaitAsync(Guard);

        Assert.False(IsDisposed(source));

        pending.SetResult(Answer);
        await IgnoringCancellationAsync(task).WaitAsync(Guard);
        await UntilAsync(() => IsDisposed(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_ping_that_cannot_be_sent_counts_as_lost_and_the_watcher_goes_on(bool refusedByThePlatform)
    {
        Exception failure = refusedByThePlatform
            ? new PlatformNotSupportedException("No ping here.")
            : new PingException("The network is down.");
        var clock = new ManualClock();
        using var watcher = new PingWatcher(new PingWatcherOptions { IntervalMs = 1000 }, (_, _) => throw failure, clock);

        await watcher.StartAsync(Target);
        for (var sent = 1; sent <= 2; sent++)
        {
            await UntilAsync(() => clock.Armed == 1);
            Assert.Equal((sent, 0), (watcher.CurrentResult.PacketsSent, watcher.CurrentResult.PacketsReceived));
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.True(watcher.IsRunning);
    }

    [Fact]
    public async Task The_pings_go_without_a_payload_once_the_system_has_refused_it()
    {
        var sent = new List<int?>();
        using var watcher = new PingWatcher(
            new PingWatcherOptions { IntervalMs = 1, BufferSize = 5 },
            (_, data, _) =>
            {
                lock (sent)
                    sent.Add(data?.Length);
                return data is null ? Task.FromResult(Answer) : throw new PlatformNotSupportedException("No payload of yours.");
            }
        );

        await watcher.StartAsync(Target);
        await UntilAsync(() => watcher.CurrentResult.PacketsReceived >= 2);
        await watcher.StopAsync();

        Assert.Equal(5, sent[0]);
        Assert.All(sent.Skip(1), length => Assert.Null(length));
        Assert.Equal(sent.Count - 1, watcher.CurrentResult.PacketsSent);
    }

    private static Task<PingProbe> Instant(string destination, CancellationToken cancellationToken) => Task.FromResult(Answer);

    private static bool IsDisposed(CancellationTokenSource source)
    {
        try
        {
            _ = source.Token;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    private static async Task IgnoringCancellationAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException) { }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + (long)Guard.TotalMilliseconds;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "The condition did not hold within three seconds.");
            await Task.Delay(5);
        }
    }
}
