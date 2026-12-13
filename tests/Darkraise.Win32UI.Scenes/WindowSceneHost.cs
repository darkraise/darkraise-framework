using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Scenes;

internal sealed class WindowSceneHost : ISceneHost
{
    private const int ResizeAttempts = 3;
    private const bool RequireDuringRedraw = true;

    private readonly Window _window;
    private readonly StepFrames _frames = new();
    private readonly Func<bool> _redraw;
    private Control? _root;

    internal WindowSceneHost(Window window)
        : this(window, () => Native.RedrawWindow(window.Handle, 0, 0, Native.RDW_UPDATENOW))
    {
        ResizeClientArea();
        ParkPointer();
    }

    // Allow a handle-less host to exercise the real event subscription and step boundary.
    internal WindowSceneHost(Window window, Func<bool> redraw)
    {
        _window = window;
        _redraw = redraw;
        window.FrameTimed += _frames.Observe;
    }

    public (int Width, int Height) LogicalClientSize
    {
        get
        {
            var (width, height) = ClientPixels;
            return ((int)Math.Round(width / _window.DpiScale), (int)Math.Round(height / _window.DpiScale));
        }
    }

    internal (int Width, int Height) ClientPixels =>
        Native.GetClientRect(_window.Handle, out var client) ? (client.Right - client.Left, client.Bottom - client.Top) : (0, 0);

    public void Mount(Control root)
    {
        _window.Add(root);
        _root = root;
    }

    public void Unmount()
    {
        if (_root is not { } root)
            return;
        _root = null;
        _window.Remove(root);
    }

    public void Advance(TimeSpan duration) => AnimationClock.Advance(_window, duration);

    public void BeginStep(int index) => _frames.Begin(index);

    public FrameTimings? Paint() => _frames.CompleteRedraw(_redraw, RequireDuringRedraw);

    private void ResizeClientArea()
    {
        int targetWidth = (int)Math.Round(SceneRunner.ClientWidth * _window.DpiScale);
        int targetHeight = (int)Math.Round(SceneRunner.ClientHeight * _window.DpiScale);
        for (int attempt = 0; attempt < ResizeAttempts; attempt++)
        {
            var (width, height) = ClientPixels;
            if (width == targetWidth && height == targetHeight)
                return;
            if (!Native.GetWindowRect(_window.Handle, out var outer))
                return;
            Native.SetWindowPos(
                _window.Handle,
                0,
                0,
                0,
                outer.Right - outer.Left + targetWidth - width,
                outer.Bottom - outer.Top + targetHeight - height,
                Native.SWP_NOMOVE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE
            );
        }
    }

    // A pointer over the window would put hover states into the frames.
    private void ParkPointer()
    {
        int x = Native.GetSystemMetrics(Native.SM_CXSCREEN) - 1;
        int y = Native.GetSystemMetrics(Native.SM_CYSCREEN) - 1;
        if (
            Native.GetWindowRect(_window.Handle, out var outer)
            && x >= outer.Left
            && x < outer.Right
            && y >= outer.Top
            && y < outer.Bottom
        )
        {
            (x, y) = (0, 0);
        }

        Native.SetCursorPos(x, y);
    }
}

internal sealed class StepFrames
{
    private bool _active;
    private FrameTimings? _first;
    internal int Index { get; private set; }
    internal int Count { get; private set; }
    internal long? FirstNumber => _first?.FrameNumber;

    internal void Begin(int index)
    {
        Index = index;
        Count = 0;
        _first = null;
        _active = true;
    }

    internal void Observe(FrameTimings frame)
    {
        if (_active && ++Count == 1)
            _first = frame;
    }

    internal FrameTimings? End()
    {
        _active = false;
        return Count == 1 ? _first : null;
    }

    internal FrameTimings? CompleteRedraw(Func<bool> redraw, bool requireDuringRedraw)
    {
        int before = Count;
        bool success;
        FrameTimings? sample;
        try
        {
            success = redraw();
        }
        finally
        {
            sample = End();
        }
        return success && (!requireDuringRedraw || before == 0) ? sample : null;
    }
}
