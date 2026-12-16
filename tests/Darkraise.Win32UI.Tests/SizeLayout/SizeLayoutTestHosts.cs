namespace Darkraise.Win32UI.Tests.SizeLayout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A non-visual host that lays its children out against fixed client bounds and counts its passes,
/// as <c>ContainerControlTests.FakeHost</c> does. It does not call the base <see cref="ContainerControl.PerformLayout"/>,
/// so it stands for the Win32UI overrides that skip base. Its <see cref="Control.OwnerWindow"/> is a never-shown
/// <see cref="Window"/>, so it counts as attached.
/// </summary>
internal sealed class CountingHost : Panel
{
    public CountingHost(Window? owner = null)
    {
        IsVisualNode = false;
        OwnerWindow = owner ?? new Window();
    }

    public Rectangle ClientBounds { get; set; } = new(0, 0, 400, 600);

    public int LayoutCount { get; private set; }

    /// <summary>Runs inside each pass, after the count, before the arrange.</summary>
    public Action? OnPass { get; set; }

    public override void PerformLayout()
    {
        LayoutCount++;
        OnPass?.Invoke();
        if (Layout is not null)
            Layout.Arrange(Children, ClientBounds, Padding);
    }
}

/// <summary>
/// A non-visual host that keeps the base <see cref="ContainerControl.PerformLayout"/>. It derives from
/// <see cref="ContainerControl"/> itself, because <see cref="Panel.PerformLayout"/> overrides the base without calling it.
/// </summary>
internal sealed class BaseLayoutHost : ContainerControl
{
    public BaseLayoutHost(Window? owner = null)
    {
        IsVisualNode = false;
        OwnerWindow = owner ?? new Window();
    }
}

/// <summary>
/// Counts the layout passes of each frame a never-shown window times through <c>TimeFrameForTest</c>, after the
/// pending host layout flushes a paint would run.
/// </summary>
internal sealed class PassCounter : IDisposable
{
    private readonly Window _window;
    private FrameTimings? _last;

    public PassCounter(Window window)
    {
        _window = window;
        _window.FrameTimed += Observe;
    }

    private void Observe(FrameTimings timings) => _last = timings;

    /// <summary>
    /// The flushes a painted frame sees: the window's paint-entry flush, then the posted flush for any other recorded
    /// host, so the passes either would add count in this frame. Under no test scheduler the set is empty.
    /// </summary>
    private void Flush()
    {
        _window.FlushPendingLayoutBeforePaint();
        PendingHostLayout.Flush();
    }

    /// <summary>Times one frame and returns its layout passes.</summary>
    public int Take()
    {
        Flush();
        _last = null;
        _window.TimeFrameForTest(false);
        return _last?.LayoutPasses ?? throw new InvalidOperationException("TimeFrameForTest raised no FrameTimed.");
    }

    public FrameTimings TakeTimings()
    {
        Flush();
        _last = null;
        _window.TimeFrameForTest(false);
        return _last ?? throw new InvalidOperationException("TimeFrameForTest raised no FrameTimed.");
    }

    public void Dispose() => _window.FrameTimed -= Observe;
}
