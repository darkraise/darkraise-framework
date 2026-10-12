namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="AsyncContent"/>'s contract: the load runs off the UI thread, the build runs on it, the
/// placeholder is replaced exactly once, and a disposed host never lets a late load touch its tree.
/// The UI-thread hop is replaced with an inline marshal so each test settles deterministically.
/// </summary>
[Collection("ThemeManager")]
public class AsyncContentTests : IDisposable
{
    private readonly List<Action> _pending = [];

    public AsyncContentTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        // Queue the callbacks instead of running them on the worker, so a test controls exactly when the
        // "UI thread" gets to see them — the real host would have them arrive via the message pump.
        AsyncContent.MarshalForTest = action =>
        {
            lock (_pending)
                _pending.Add(action);
        };
    }

    public void Dispose()
    {
        AsyncContent.MarshalForTest = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>Runs every callback queued so far.</summary>
    private void Drain()
    {
        Action[] batch;
        lock (_pending)
        {
            batch = [.. _pending];
            _pending.Clear();
        }
        foreach (var action in batch)
            action();
    }

    /// <summary>
    /// Drains until <paramref name="host"/> has actually settled. Waiting for "some callback ran" instead
    /// would be flaky: a load left in flight by an earlier test in this class lands in whichever queue is
    /// installed when it finishes, so the first callback drained here is not necessarily this host's.
    /// </summary>
    private bool Settle(AsyncContent host, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            Drain();
            if (host.IsLoaded)
                return true;
            Thread.Sleep(5);
        }
        return false;
    }

    /// <summary>Keeps draining for a fixed window — for the tests asserting a swap never happens, which have
    /// no settled state to wait on.</summary>
    private void DrainFor(TimeSpan window)
    {
        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            Drain();
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void Load_RunsOffTheCallingThread()
    {
        int callerThread = Environment.CurrentManagedThreadId;
        int loadThread = callerThread;

        var host = AsyncContent.For(
            load: _ =>
            {
                loadThread = Environment.CurrentManagedThreadId;
                return 42;
            },
            build: value => new Label { Text = value.ToString(CultureInfo.InvariantCulture) }
        );

        Assert.True(Settle(host));
        Assert.NotEqual(callerThread, loadThread);
        Assert.True(host.IsLoaded);
    }

    [Fact]
    public void Build_RunsOnTheMarshaledThread_AndReplacesThePlaceholder()
    {
        var host = AsyncContent.For(load: _ => "loaded", build: text => new Label { Text = text });

        // Before the load lands the host shows only the placeholder.
        Assert.Single(host.Children);
        Assert.False(host.IsLoaded);
        Assert.Empty(host.Children.OfType<Label>());

        Assert.True(Settle(host));

        var label = Assert.IsType<Label>(Assert.Single(host.Children));
        Assert.Equal("loaded", label.Text);
        Assert.True(host.IsLoaded);
    }

    [Fact]
    public void Build_RunsOnTheMarshaledThread_NotTheWorker()
    {
        int loadThread = -1;
        int buildThread = -1;

        var host = AsyncContent.For(
            load: _ =>
            {
                loadThread = Environment.CurrentManagedThreadId;
                return 1;
            },
            build: _ =>
            {
                buildThread = Environment.CurrentManagedThreadId;
                return new Label();
            }
        );

        Assert.True(Settle(host));

        // The marshal hook runs callbacks on the draining thread — this one — standing in for the UI thread.
        Assert.Equal(Environment.CurrentManagedThreadId, buildThread);
        Assert.NotEqual(loadThread, buildThread);
    }

    [Fact]
    public void Placeholder_IsDisposedOnSwap()
    {
        // The placeholder is removed, not detached: a Spinner left registered with the frame scheduler
        // repaints the window every frame forever, which is the exact freeze this control exists to avoid.
        var placeholder = new Panel();
        var host = AsyncContent.For(load: _ => 1, build: _ => new Label { Text = "done" }, placeholder: placeholder);

        Assert.True(Settle(host));

        Assert.DoesNotContain(placeholder, host.Children);
        Assert.True(placeholder.IsDisposed);
    }

    [Fact]
    public void DisposedHost_NeverSwapsInContent()
    {
        var gate = new ManualResetEventSlim(false);
        var host = AsyncContent.For(
            load: _ =>
            {
                gate.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
                return 1;
            },
            build: _ => new Label { Text = "too late" }
        );

        host.Dispose();
        gate.Set();

        // The callback does arrive — the point is that it declines to touch a disposed host — so drain long
        // enough for it to have landed rather than waiting on a settled state that must never come.
        DrainFor(TimeSpan.FromMilliseconds(500));
        Assert.False(host.IsLoaded);
        Assert.Empty(host.Children.OfType<Label>());
    }

    [Fact]
    public void Dispose_CancelsTheLoadToken()
    {
        var observed = new ManualResetEventSlim(false);
        bool cancelled = false;

        var host = AsyncContent.For(
            load: ct =>
            {
                cancelled = ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
                observed.Set();
                return 1;
            },
            build: _ => new Label()
        );

        host.Dispose();

        Assert.True(observed.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(cancelled);
    }

    [Fact]
    public void FailedLoad_ShowsTheErrorContent_InsteadOfThrowing()
    {
        var host = AsyncContent.For<int>(
            load: _ => throw new InvalidOperationException("registry unreachable"),
            build: _ => new Label { Text = "never" },
            onError: ex => new Label { Text = $"failed: {ex.Message}" }
        );

        Assert.True(Settle(host));

        var label = Assert.IsType<Label>(Assert.Single(host.Children));
        Assert.Equal("failed: registry unreachable", label.Text);
        Assert.True(host.IsLoaded);
    }

    [Fact]
    public void FailedBuild_FallsBackToTheDefaultErrorContent()
    {
        var host = AsyncContent.For<int>(load: _ => 1, build: _ => throw new InvalidOperationException("bad build"));

        Assert.True(Settle(host));

        var label = Assert.IsType<Label>(Assert.Single(host.Children));
        Assert.Equal("bad build", label.Text);
        Assert.Equal(ThemeColor.Muted, label.TextColor);
    }

    [Fact]
    public void Settled_FiresOnceAfterTheSwap()
    {
        int settled = 0;
        var host = AsyncContent.For(load: _ => 1, build: _ => new Label { Text = "x" });
        host.Settled += () => settled++;

        Assert.True(Settle(host));

        Assert.Equal(1, settled);
        Assert.True(host.IsLoaded);
    }
}
