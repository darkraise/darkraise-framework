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

    internal RetainedBitmap(IntPtr nativeBitmap, int width, int height, int deviceGeneration)
    {
        _nativeBitmap = nativeBitmap;
        Width = width;
        Height = height;
        _deviceGeneration = deviceGeneration;
    }

    public int Width { get; }
    public int Height { get; }
    public bool IsContentLost { get; internal set; }
    public long UploadedByteCount { get; internal set; }
    public event Action? ContentLost;

    internal IntPtr NativeBitmap => _nativeBitmap;
    internal int DeviceGeneration => _deviceGeneration;

    /// <summary>Swap in a newly-recreated native bitmap after device loss (FX-01, later part).</summary>
    internal void RecreateNative(IntPtr newBitmap, int generation)
    {
        _nativeBitmap = newBitmap;
        _deviceGeneration = generation;
        IsContentLost = true;
        ContentLost?.Invoke(); // UI thread — the manager raises this during recreation.
    }

    /// <summary>Dimension guard shared by CreateRetainedBitmap. Pure; unit-testable without D2D.</summary>
    internal static void ValidateDimensions(int width, int height, int maxBitmapSize)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "RetainedBitmap dimensions must be positive.");
        if (width > maxBitmapSize || height > maxBitmapSize)
            throw new ArgumentOutOfRangeException(nameof(width), $"Dimension exceeds device maximum {maxBitmapSize}.");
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
