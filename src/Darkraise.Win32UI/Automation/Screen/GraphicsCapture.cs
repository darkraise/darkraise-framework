using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>Window captures through Windows Graphics Capture, which Windows 10 has since version 1903.</summary>
internal sealed class GraphicsCaptureSystem : ICaptureSystem
{
    const int MostReads = 3;

    public CaptureKey TopLevel(nint window)
    {
        var topLevel = NativeMethods.GetAncestor(window, NativeConstants.GA_ROOT);
        var thread = NativeMethods.GetWindowThreadProcessId(topLevel, out var process);
        return thread == 0 ? default : new CaptureKey(topLevel, process, thread);
    }

    public bool IsShown(nint window) => NativeMethods.IsWindowVisible(window) && !NativeMethods.IsIconic(window);

    public bool IsScaled(nint window) => new WindowHandle(window).IsDpiScaled;

    public WindowBounds BoundsOf(nint window, nint inside)
    {
        var frame = CaptureNative.ExtendedFrameBounds(window) ?? default;
        for (var read = 1; ; read++)
        {
            var client = new WindowHandle(inside).ClientRectInScreen;
            var outer = new WindowHandle(window).Rect;
            var style = new WindowHandle(window).Style;
            var bounds = new WindowBounds(frame, client, (frame.Left - outer.Left, frame.Top - outer.Top, style));
            // Had the window moved between two of these calls, the picture would be cut out as far beside its place.
            frame = CaptureNative.ExtendedFrameBounds(window) ?? default;
            if (frame == bounds.Frame || read == MostReads)
                return bounds;
        }
    }

    public ICaptureItem CreateItem(nint window) => new GraphicsCaptureItem(window);
}

/// <summary>A window's <c>GraphicsCaptureItem</c>.</summary>
internal sealed class GraphicsCaptureItem(nint window) : ICaptureItem
{
    readonly nint _item = GraphicsCaptureInterop.CreateItem(window);

    public ICaptureFrames Open(int width, int height) =>
        new GraphicsCaptureFrames(_item, new SIZE { Width = width, Height = height });

    public void Dispose() => Marshal.Release(_item);
}

/// <summary>A <c>GraphicsCaptureSession</c> with its frame pool, without mouse pointer and border.</summary>
internal sealed class GraphicsCaptureFrames : ICaptureFrames
{
    // One is held for the next look, so Windows can fill one while the thread takes the other.
    const int Buffers = 3;

    readonly CaptureDevice _device = CaptureDevice.Acquire();
    readonly SIZE _room;
    nint _pool;
    nint _session;
    nint _newest;
    SIZE _newestSize;

    public GraphicsCaptureFrames(nint item, SIZE room)
    {
        _room = room;
        try
        {
            _pool = GraphicsCaptureInterop.CreateFramePool(_device.WinRtDevice, Buffers, room);
            _session = GraphicsCaptureInterop.CreateSession(_pool, item);
            GraphicsCaptureInterop.HideCursor(_session);
            GraphicsCaptureInterop.HideBorder(_session);
            GraphicsCaptureInterop.Start(_session);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int Width => _newestSize.Width;

    public int Height => _newestSize.Height;

    public bool IsWhole => _newestSize.Width <= _room.Width && _newestSize.Height <= _room.Height;

    public bool Take()
    {
        while (GraphicsCaptureInterop.TryGetNextFrame(_pool) is var frame && frame != 0)
        {
            GraphicsCaptureInterop.Close(ref _newest);
            _newest = frame;
            _newestSize = GraphicsCaptureInterop.GetContentSize(frame);
        }
        return _newest != 0;
    }

    public ImageData Copy(ClientCrop crop)
    {
        var texture = GraphicsCaptureInterop.GetTexture(_newest);
        try
        {
            return _device.Read(texture, crop);
        }
        finally
        {
            Marshal.Release(texture);
        }
    }

    // The session first, so that no frame comes after the last one was taken: a pool closed with a frame in it leaves its
    // pictures in this process's memory.
    public void Dispose()
    {
        GraphicsCaptureInterop.Close(ref _newest);
        GraphicsCaptureInterop.Close(ref _session);
        CloseUntakenFrames();
        GraphicsCaptureInterop.Close(ref _pool);
        _device.Release();
    }

    void CloseUntakenFrames()
    {
        try
        {
            while (_pool != 0 && GraphicsCaptureInterop.TryGetNextFrame(_pool) is var frame && frame != 0)
                GraphicsCaptureInterop.Close(ref frame);
        }
        catch (CaptureFailedException)
        {
            // The driver took the device away, and the frames with it.
        }
    }
}
