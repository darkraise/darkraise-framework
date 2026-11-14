using Xunit;
using Xunit.v3;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorUiThreadTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task ACallbackException_FaultsTheRun()
    {
        var boom = new InvalidOperationException("callback");
        var ui = new EditorUiThread("callback", EditorUiThread.DefaultWatchdog);
        var run = ui.RunAsync(() => Body());

        async Task Body()
        {
            await Task.Run(() => ui.Context.Post(_ => throw boom, null));
            await Task.Delay(50);
        }

        var aggregate = await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.Same(boom, Assert.Single(aggregate.InnerExceptions));
    }

    [Fact]
    public async Task ACallbackDrainedAfterTheBody_StillFaultsTheRun()
    {
        var boom = new InvalidOperationException("drained");
        var ui = new EditorUiThread("drained", EditorUiThread.DefaultWatchdog);
        var run = ui.RunAsync(() =>
        {
            ui.Context.Post(_ => throw boom, null);
            return null;
        });

        var aggregate = await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.Same(boom, Assert.Single(aggregate.InnerExceptions));
    }

    [Fact]
    public async Task ABodyExceptionAndACallbackException_AreBothReported_BodyFirst()
    {
        var body = new ArgumentException("body");
        var callback = new InvalidOperationException("callback");
        var ui = new EditorUiThread("both", EditorUiThread.DefaultWatchdog);
        var run = ui.RunAsync(() =>
        {
            ui.Context.Post(_ => throw callback, null);
            throw body;
        });

        var aggregate = await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.Equal(new Exception[] { body, callback }, aggregate.InnerExceptions);
    }

    [Fact]
    public async Task APostAfterExit_IsDroppedAndCounted_AndSendThrows()
    {
        var ui = new EditorUiThread("exit", EditorUiThread.DefaultWatchdog);
        await ui.RunAsync(() => null);
        var ran = false;

        ui.Context.Post(_ => ran = true, null);
        await Task.Delay(50);

        Assert.False(ran);
        Assert.Equal(1, ui.Context.DroppedPosts);
        Assert.Throws<InvalidOperationException>(() => ui.Context.Send(_ => { }, null));
    }

    [Fact]
    public async Task TheWatchdog_NamesAnIdleTest_AndClosesTheContext()
    {
        var never = new TaskCompletionSource();
        var ui = new EditorUiThread("watched-test", Short);
        var run = ui.RunAsync(() => never.Task);

        var timeout = await Assert.ThrowsAsync<EditorUiTimeoutException>(() => run);
        Assert.Contains("watched-test", timeout.Message);
        Assert.Contains("idle", timeout.Message);

        var ran = false;
        never.SetResult();
        ui.Context.Post(_ => ran = true, null);
        await Task.Delay(100);
        Assert.False(ran);
        Assert.True(ui.Context.DroppedPosts >= 1);
        Assert.Throws<InvalidOperationException>(() => ui.Context.Send(_ => { }, null));
    }

    [Fact]
    public async Task TheWatchdog_SaysWhenTheThreadIsInsideACallback()
    {
        var release = new ManualResetEventSlim();
        var ui = new EditorUiThread("blocked-test", Short);
        var run = ui.RunAsync(() =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return null;
        });

        var timeout = await Assert.ThrowsAsync<EditorUiTimeoutException>(() => run);
        release.Set();
        Assert.Contains("blocked-test", timeout.Message);
        Assert.Contains("inside a callback", timeout.Message);
    }

    [Fact]
    public async Task TheWatchdog_SaysWhenTheThreadIsDraining()
    {
        var release = new ManualResetEventSlim();
        var ui = new EditorUiThread("late-test", Short);
        var run = ui.RunAsync(() =>
        {
            ui.Context.Post(_ => release.Wait(TimeSpan.FromSeconds(10)), null);
            return null;
        });

        var timeout = await Assert.ThrowsAsync<EditorUiTimeoutException>(() => run);
        release.Set();
        Assert.Contains("late-test", timeout.Message);
        Assert.Contains("draining", timeout.Message);
    }

    [Fact]
    public async Task TheWatchdog_KeepsARecordedCallbackException_AfterTheTimeout()
    {
        var boom = new InvalidOperationException("before the hang");
        var never = new TaskCompletionSource();
        var ui = new EditorUiThread("hang-after-throw", Short);
        var run = ui.RunAsync(() =>
        {
            ui.Context.Post(_ => throw boom, null);
            return never.Task;
        });

        var aggregate = await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.IsType<EditorUiTimeoutException>(aggregate.InnerExceptions[0]);
        Assert.Same(boom, aggregate.InnerExceptions[1]);
    }

    [Fact]
    public void TheTimeout_IsReportedToXunitAsATimeout() =>
        Assert.IsAssignableFrom<ITestTimeoutException>(new EditorUiTimeoutException("x", "idle", TimeSpan.FromSeconds(1)));
}
