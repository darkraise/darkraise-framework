using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Scenes;

internal sealed class WindowSceneHost : ISceneHost
{
    private const int ResizeAttempts = 3;

    private readonly Window _window;
    private readonly StepFrames _frames = new();
    private readonly bool _trace = Environment.GetEnvironmentVariable("DR_CARDS_TRACE") == "1";
    private int _afterStep;
    private Control? _root;
    private FrameTimings? _raised;

    internal WindowSceneHost(Window window)
    {
        _window = window;
        ResizeClientArea();
        ParkPointer();
        window.FrameTimed += Observe;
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

    private void Observe(FrameTimings frame)
    {
        _raised = frame;
        _frames.Observe(frame);
    }

    internal void BeginStep(int index)
    {
        _frames.Begin(index);
        _afterStep = 0;
    }

    internal void AfterStep() => _afterStep = _frames.Count;

    public FrameTimings? Paint()
    {
        int before = _frames.Count;
        var handle = _window.Handle;
        Native.RECT rect = default;
        bool dirty = _trace && Native.GetUpdateRect(handle, out rect, false);
        _raised = null;
        bool redraw = Native.RedrawWindow(handle, 0, 0, Native.RDW_UPDATENOW);
        _frames.End();
        if (_trace)
        {
            Console.Error.WriteLine(
                $"step={_frames.Index} stepEvents={_afterStep} preRedraw={before} total={_frames.Count} first={_frames.FirstNumber} last={_raised?.FrameNumber} dirty={dirty} rect={rect.Left},{rect.Top},{rect.Right},{rect.Bottom} redraw={redraw} visible={Native.IsWindowVisible(handle)} minimized={Native.IsIconic(handle)}"
            );
        }
        return _raised;
    }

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
}

internal static partial class Native
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetUpdateRect(nint hwnd, out RECT rect, [MarshalAs(UnmanagedType.Bool)] bool erase);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(nint hwnd);
}
