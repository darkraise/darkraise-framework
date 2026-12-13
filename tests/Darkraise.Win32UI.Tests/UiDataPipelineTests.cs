namespace Darkraise.Win32UI.Tests;

using System.Threading.Channels;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Core;

[Collection("ThemeManager")]
public class UiDataPipelineTests
{
    internal sealed class Pump : IUIDispatcher
    {
        internal readonly Channel<Action> Queue = Channel.CreateUnbounded<Action>();
        private int _owner;

        public bool CheckAccess() => Environment.CurrentManagedThreadId == Volatile.Read(ref _owner);

        public void BeginInvoke(Action action) => Queue.Writer.TryWrite(action);

        public void Invoke(Action action) => throw new NotSupportedException();

        public Task InvokeAsync(Func<Task> action) => throw new NotSupportedException();

        public void Run(Action apply)
        {
            Volatile.Write(ref _owner, Environment.CurrentManagedThreadId);
            try
            {
                apply();
            }
            finally
            {
                Volatile.Write(ref _owner, 0);
            }
        }
    }

    internal static async IAsyncEnumerable<int> Numbers(int count, Action? read = null)
    {
        await Task.CompletedTask;
        for (int i = 0; i < count; i++)
        {
            read?.Invoke();
            yield return i;
        }
    }

    [Fact]
    public async Task SlowConsumerBoundsReadsAndParallelResultsStayOrdered()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ui = new Pump();
        int reads = 0,
            active = 0;
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pages = new List<ReadOnlyMemory<int>>();
        async ValueTask<int> Transform(int input, CancellationToken token)
        {
            Assert.False(ui.CheckAccess());
            Assert.InRange(Interlocked.Increment(ref active), 1, 2);
            if (input == 0)
                await releaseFirst.Task.WaitAsync(token);
            if (input == 1)
                releaseFirst.SetResult();
            Interlocked.Decrement(ref active);
            return input * 2;
        }

        var task = ui.ProcessBatchesAsync(
            Numbers(11, () => Interlocked.Increment(ref reads)),
            Transform,
            page =>
            {
                Assert.True(ui.CheckAccess());
                pages.Add(page);
            },
            4,
            2,
            timeout.Token
        );
        foreach (int expected in new[] { 4, 8, 11 })
        {
            var apply = await ui.Queue.Reader.ReadAsync(timeout.Token);
            Assert.Equal(expected, Volatile.Read(ref reads));
            Assert.False(ui.Queue.Reader.TryPeek(out _));
            ui.Run(apply);
        }
        await task.WaitAsync(timeout.Token);
        Assert.Equal([4, 4, 3], pages.Select(p => p.Length));
        Assert.Equal(Enumerable.Range(0, 11).Select(i => 2 * i), pages.SelectMany(p => p.ToArray()));
    }

    [Fact]
    public async Task CancellationReleasesQueuedWorkWithoutPumpingOrLateUpdates()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ui = new Pump();
        int updates = 0;
        var task = ui.ProcessBatchesAsync(Numbers(500), Identity, _ => updates++, 8, 1, stop.Token);
        var pending = await ui.Queue.Reader.ReadAsync(stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(5)));
        ui.Run(pending);
        Assert.Equal(0, updates);
    }

    [Fact]
    public async Task SynchronousSourceRunsOffDispatcherAndRunningUpdateFinishesBeforeCancellation()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ui = new Pump();
        Task? work = null;
        int reads = 0;
        ui.Run(() =>
        {
            var source = Numbers(
                10,
                () =>
                {
                    Assert.False(ui.CheckAccess());
                    reads++;
                }
            );
            work = ui.ProcessBatchesAsync(
                source,
                Identity,
                page =>
                {
                    Assert.Equal(2, page.Length);
                    stop.Cancel();
                    Assert.False(work!.IsCompleted);
                },
                2,
                1,
                stop.Token
            );
        });
        ui.Run(await ui.Queue.Reader.ReadAsync(stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work!);
        Assert.Equal(2, reads);
        Assert.False(ui.Queue.Reader.TryPeek(out _));
    }

    private static ValueTask<int> Identity(int value, CancellationToken token) => ValueTask.FromResult(value);

    [Fact]
    public async Task ErrorsStopProductionAndReachTheCaller()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ui = new Pump();
        await Assert.ThrowsAsync<FormatException>(() =>
            ui.ProcessBatchesAsync<int, int>(
                Numbers(100),
                (_, _) => throw new FormatException(),
                _ => Assert.Fail(),
                10,
                2,
                timeout.Token
            )
        );
        Assert.False(ui.Queue.Reader.TryPeek(out _));
        var task = ui.ProcessBatchesAsync(
            Numbers(100),
            Identity,
            _ => throw new InvalidOperationException("apply"),
            10,
            1,
            timeout.Token
        );
        ui.Run(await ui.Queue.Reader.ReadAsync(timeout.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => task);
        Assert.False(ui.Queue.Reader.TryPeek(out _));
    }
}
