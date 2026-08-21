namespace Darkraise.Win32UI.Graphics;

/// <summary>Sampling mode for retained bitmap blits (FX-01).</summary>
public enum BitmapInterpolation
{
    NearestNeighbor,
    Linear,
}

/// <summary>
/// Opaque, UI-thread-affine GPU bitmap handle created via <see cref="IDrawingContext.CreateRetainedBitmap"/>
/// and owned by the window's render-target manager. Create-once, valid across frames — no CPU shadow
/// copy. Survives device loss (content re-supplied via <see cref="ContentLost"/>; recreation lands in a
/// later FX-01 part). FX-01 part 1.
/// </summary>
public sealed class RetainedBitmap : IDisposable
{
    private IntPtr _nativeBitmap;
    private int _deviceGeneration;
    private bool _disposed;

    internal RetainedBitmap(
        IntPtr nativeBitmap,
        int width,
        int height,
        int deviceGeneration,
        Direct2D.D2DRenderTargetManager owner
    )
    {
        _nativeBitmap = nativeBitmap;
        Width = width;
        Height = height;
        _deviceGeneration = deviceGeneration;
        Owner = owner;
    }

    /// <summary>
    /// The manager that allocated this bitmap. Identity is the MANAGER, not the render target: device-loss
    /// recreation re-allocates against a fresh target while keeping the manager, so keying on the target
    /// would make every bitmap foreign to its own owner after a GPU reset.
    /// </summary>
    internal Direct2D.D2DRenderTargetManager Owner { get; }

    public int Width { get; }
    public int Height { get; }
    public bool IsContentLost { get; internal set; }
    public long UploadedByteCount { get; internal set; }
    public event Action? ContentLost;

    internal IntPtr NativeBitmap => _nativeBitmap;
    internal int DeviceGeneration => _deviceGeneration;

    /// <summary>
    /// Swap in a newly-recreated native bitmap after device loss (FX-01 part 5). The manager's recreate
    /// walk (<c>D2DRenderTargetManager.RecreateBitmaps</c>) already skips disposed handles before ever
    /// allocating a replacement bitmap for them — this guard is a second line of defense so a disposed
    /// handle can never be resurrected even if a future caller reaches this method directly.
    /// </summary>
    internal void RecreateNative(IntPtr newBitmap, int generation)
    {
        if (_disposed)
        {
            Direct2D.ComHelper.ReleaseRaw(newBitmap); // caller already allocated it — don't leak it
            return;
        }

        Direct2D.ComHelper.ReleaseRaw(_nativeBitmap); // release the stale native bitmap before replacing it
        _nativeBitmap = newBitmap;
        _deviceGeneration = generation;
        IsContentLost = true;

        // Matches the codebase's established cross-thread marshalling idiom (Binding.OnSourceChanged et
        // al.): raise inline when already on the UI thread (or no message loop is pumping, e.g. headless
        // tests/harnesses), otherwise hop via BeginInvoke so subscribers are never touched off-thread.
        if (!Core.MessageLoop.IsRunning || Core.MessageLoop.CheckAccess())
            ContentLost?.Invoke();
        else
            Core.MessageLoop.BeginInvoke(() => ContentLost?.Invoke());
    }

    /// <summary>Dimension guard shared by CreateRetainedBitmap. Pure; unit-testable without D2D.</summary>
    internal static void ValidateDimensions(int width, int height, int maxBitmapSize)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "RetainedBitmap dimensions must be positive.");
        if (width > maxBitmapSize || height > maxBitmapSize)
            throw new ArgumentOutOfRangeException(nameof(width), $"Dimension exceeds device maximum {maxBitmapSize}.");
    }

    /// <summary>
    /// Upload a pixel rectangle into the existing native bitmap via <c>ID2D1Bitmap::CopyFromMemory</c> —
    /// no reallocation, just a region update. This is the whole point of a retained bitmap: a caller
    /// (e.g. darkfoto's CanvasControl) re-uploads only the dirty rect each frame instead of the whole
    /// image. Accumulates <see cref="UploadedByteCount"/> by the region's byte size; a full-rect copy
    /// clears <see cref="IsContentLost"/> since it re-supplies the whole surface (D28). FX-01 part 2.
    /// </summary>
    /// <param name="bgraPremultiplied">Premultiplied BGRA8 source pixels covering the region.</param>
    /// <param name="strideBytes">Bytes per row in <paramref name="bgraPremultiplied"/>.</param>
    /// <param name="dstX">Region left, in bitmap pixels.</param>
    /// <param name="dstY">Region top, in bitmap pixels.</param>
    /// <param name="width">Region width, in pixels.</param>
    /// <param name="height">Region height, in pixels.</param>
    public void CopyFromMemory(ReadOnlySpan<byte> bgraPremultiplied, int strideBytes, int dstX, int dstY, int width, int height)
    {
        // Matches the codebase's established cross-thread guard idiom (Direct2DDrawingContext.CreateRetainedBitmap
        // et al.): only enforce while a message loop is actually pumping, so headless/offscreen test
        // harnesses (no MessageLoop.Run() ever called) are unaffected.
        if (Core.MessageLoop.IsRunning && !Core.MessageLoop.CheckAccess())
            throw new InvalidOperationException("CopyFromMemory must be called from the UI thread.");
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (dstX < 0 || dstY < 0 || dstX + width > Width || dstY + height > Height)
            throw new ArgumentOutOfRangeException(nameof(dstX), "Destination rect exceeds bitmap bounds.");
        if (strideBytes < width * 4 || bgraPremultiplied.Length < strideBytes * height)
            throw new ArgumentOutOfRangeException(nameof(strideBytes), "Stride/buffer too small for the region.");

        var dst = new Direct2D.D2D1_RECT_U((uint)dstX, (uint)dstY, (uint)(dstX + width), (uint)(dstY + height));
        int hr = Direct2D.D2D1Interfaces.Bitmap_CopyFromMemory(_nativeBitmap, dst, bgraPremultiplied, (uint)strideBytes);
        if (hr < 0)
            throw new DrawingBackendException(hr, "ID2D1Bitmap::CopyFromMemory failed.");

        UploadedByteCount += (long)width * height * 4;
        if (dstX == 0 && dstY == 0 && width == Width && height == Height)
            IsContentLost = false; // a full-rect upload re-supplies the whole surface (D28)
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_nativeBitmap != IntPtr.Zero)
        {
            Direct2D.ComHelper.ReleaseRaw(_nativeBitmap);
            _nativeBitmap = IntPtr.Zero;
        }
        GC.SuppressFinalize(this);
    }
}
