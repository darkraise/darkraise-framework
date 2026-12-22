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

    internal WindowSceneHost(Window window, bool unattended)
        : this(window, () => Native.RedrawWindow(window.Handle, 0, 0, Native.RDW_UPDATENOW))
    {
        ResizeClientArea();
        if (unattended)
            ParkPointer();
        else
            MoveOffThePointer();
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

    // A scroll re-reads the real cursor (InputRouter.RefreshHoverAtCursor): a pointer inside the client area puts
    // hover states into the frames, whichever window is on top there.
    public string? Interference() =>
        PointerInClient() ? "the pointer was over the window; keep it off the runner's window while it runs" : null;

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

    // Nobody uses an unattended desktop, whose screen may have no edge that clears the pointer: the pointer moves.
    private void ParkPointer()
    {
        int x = Native.GetSystemMetrics(Native.SM_CXSCREEN) - 1;
        int y = Native.GetSystemMetrics(Native.SM_CYSCREEN) - 1;
        if (Native.GetWindowRect(_window.Handle, out var outer) && PointerPlacement.Contains(outer, x, y))
            (x, y) = (0, 0);
        Native.SetCursorPos(x, y);
    }

    // An attended run never moves the pointer: it moves its window off it, when the screen has room for that.
    private void MoveOffThePointer()
    {
        if (!Native.GetCursorPos(out var pointer) || !Native.GetWindowRect(_window.Handle, out var outer))
            return;
        int screenWidth = Native.GetSystemMetrics(Native.SM_CXSCREEN);
        int screenHeight = Native.GetSystemMetrics(Native.SM_CYSCREEN);
        if (PointerPlacement.AwayFrom(outer, screenWidth, screenHeight, pointer.X, pointer.Y) is not { } corner)
            return;
        Native.SetWindowPos(
            _window.Handle,
            0,
            corner.X,
            corner.Y,
            0,
            0,
            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE
        );
    }

    private bool PointerInClient()
    {
        if (!Native.GetCursorPos(out var pointer) || !Native.GetClientRect(_window.Handle, out var client))
            return false;
        var origin = new Native.POINT();
        if (!Native.ClientToScreen(_window.Handle, ref origin))
            return false;
        var screen = new Native.RECT
        {
            Left = origin.X,
            Top = origin.Y,
            Right = origin.X + client.Right,
            Bottom = origin.Y + client.Bottom,
        };
        return PointerPlacement.Contains(screen, pointer.X, pointer.Y);
    }
}

internal static class PointerPlacement
{
    internal static bool Contains(Native.RECT rect, int x, int y) =>
        x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;

    // A top-left corner at a screen edge that keeps the window off the pointer, the side away from it first; null
    // when the pointer is outside the window already or no edge clears it.
    internal static (int X, int Y)? AwayFrom(Native.RECT window, int screenWidth, int screenHeight, int x, int y)
    {
        if (!Contains(window, x, y))
            return null;
        int width = window.Right - window.Left;
        int height = window.Bottom - window.Top;
        int right = screenWidth - width;
        int bottom = screenHeight - height;
        (int X, int Y)[] candidates =
        [
            (x < screenWidth / 2 ? right : 0, window.Top),
            (x < screenWidth / 2 ? 0 : right, window.Top),
            (window.Left, y < screenHeight / 2 ? bottom : 0),
            (window.Left, y < screenHeight / 2 ? 0 : bottom),
        ];
        foreach (var (left, top) in candidates)
        {
            var moved = new Native.RECT
            {
                Left = left,
                Top = top,
                Right = left + width,
                Bottom = top + height,
            };
            if (!Contains(moved, x, y))
                return (left, top);
        }
        return null;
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
