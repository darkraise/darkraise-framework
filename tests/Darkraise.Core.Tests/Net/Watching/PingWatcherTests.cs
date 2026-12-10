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
