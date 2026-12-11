using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Scenes;

internal sealed class WindowSceneHost : ISceneHost
{
    private const int ResizeAttempts = 3;

    private readonly Window _window;
    private Control? _root;
    private FrameTimings? _raised;

    internal WindowSceneHost(Window window)
    {
        _window = window;
        ResizeClientArea();
        ParkPointer();
        window.FrameTimed += timings => _raised = timings;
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

    public FrameTimings? Paint()
    {
        _raised = null;
        Native.RedrawWindow(_window.Handle, 0, 0, Native.RDW_UPDATENOW);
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
