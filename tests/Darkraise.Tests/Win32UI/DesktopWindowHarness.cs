namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

/// <summary>
/// Offscreen control-rendering + pixel-assertion helpers for D2D render tests (FX-05; reused by
/// FX-01). Renders through <see cref="ControlRasterizer"/> — a real Direct2D software DC render
/// target bound to an in-process DIB section, the same HWND-free offscreen path
/// <see cref="D2DOffscreenHarness"/> uses for raw draw-call tests. No HWND is ever created (
/// <c>NativeWindow.CreateHandle</c> is never reached), so this stays clear of the suite's TEST-HWND
/// guard (<c>HwndGuardTests.cs</c>) and is safe to run in the parallel suite.
/// </summary>
internal static class DesktopWindowHarness
{
    /// <summary>
    /// Construct, optionally configure, and paint a <typeparamref name="TControl"/> at
    /// <paramref name="size"/> x <paramref name="size"/>, returning premultiplied BGRA8 pixels
    /// (row-major, top-down, stride = size*4), or null if the offscreen render target could not be
    /// created (e.g. a host without Direct2D). Requires <c>ThemeManager</c> initialized.
    /// </summary>
    internal static byte[]? RenderControl<TControl>(int size, Action<TControl>? configure = null)
        where TControl : Control, new()
    {
        // ControlRasterizer.Render does not self-initialize D2D (unlike D2DOffscreenHarness.Render) —
        // it throws "Direct2D not initialized" if this is the first D2D-touching call in the process.
        D2DFactoryManager.Initialize();

        var control = new TControl();
        configure?.Invoke(control);
        return ControlRasterizer.Render(control, size)?.Bgra;
    }

    /// <summary>Assert the BGR channels at (x, y) in a premultiplied-BGRA8 buffer with the given stride.</summary>
    internal static void AssertPixel(byte[] bgra, int stride, int x, int y, byte b, byte g, byte r)
    {
        int i = (y * stride + x) * 4;
        Assert.Equal(b, bgra[i]);
        Assert.Equal(g, bgra[i + 1]);
        Assert.Equal(r, bgra[i + 2]);
    }

    /// <summary>True when the row at <paramref name="y"/> between [x0, x1) contains both a pure-black and a pure-white pixel.</summary>
    internal static bool HasBothBlackAndWhiteAlongRow(byte[] bgra, int stride, int y, int x0, int x1)
    {
        bool black = false,
            white = false;
        for (int x = x0; x < x1; x++)
        {
            int i = (y * stride + x) * 4;
            if (bgra[i] == 0 && bgra[i + 1] == 0 && bgra[i + 2] == 0)
                black = true;
            if (bgra[i] == 255 && bgra[i + 1] == 255 && bgra[i + 2] == 255)
                white = true;
        }
        return black && white;
    }

    internal static bool PixelEqual(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);
}
