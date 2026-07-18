namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

/// <summary>An owned HCURSOR built from premultiplied BGRA with a hotspot. FX-08.</summary>
public sealed class CustomCursor : IDisposable
{
    private IntPtr _handle;

    private CustomCursor(IntPtr handle) => _handle = handle;

    /// <summary>Native HCURSOR; IntPtr.Zero after Dispose.</summary>
    public IntPtr Handle => _handle;

    public static CustomCursor FromBgra(ReadOnlySpan<byte> bgraPremultiplied, int width, int height, int hotspotX, int hotspotY)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Cursor dimensions must be positive.");
        if (bgraPremultiplied.Length < width * height * 4)
            throw new ArgumentException("Pixel buffer too small for the given dimensions.", nameof(bgraPremultiplied));
        IntPtr h = HIconFactory.CreateHCursor(bgraPremultiplied.ToArray(), width, height, hotspotX, hotspotY);
        if (h == IntPtr.Zero)
            throw new InvalidOperationException("CreateIconIndirect failed to build the cursor.");
        return new CustomCursor(h);
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            NativeMethods.DestroyCursor(_handle);
            _handle = IntPtr.Zero;
        }
        GC.SuppressFinalize(this);
    }

    ~CustomCursor() => Dispose();
}
