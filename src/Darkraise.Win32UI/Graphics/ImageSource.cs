namespace Darkraise.Win32UI.Graphics;

using System.Reflection;
using AutomationClipboard = Darkraise.Win32UI.Automation.Input.Clipboard;

/// <summary>
/// The single decode + GPU-residency owner for raster images: one <see cref="ImageSource"/> holds the
/// decoded pixels of one image and the one retained GPU bitmap they are uploaded to, shared by every
/// control that displays it (<c>Image</c>, <c>Avatar</c>, and later <c>ImageView</c>).
///
/// <para><b>Pixel format contract — PREMULTIPLIED BGRA8.</b> Every buffer this type holds and every
/// upload it performs is top-down, tightly packed (stride = width * 4) BGRA with premultiplied alpha —
/// the framework-wide image contract shared with <see cref="RetainedBitmap.CopyFromMemory"/> and the
/// Direct2D render targets. Straight (non-premultiplied) alpha anywhere in this pipeline produces
/// visible fringing; the factories guarantee the conversion so callers never premultiply
/// themselves.</para>
///
/// <para><b>Ownership.</b> The source owns its CPU pixel shadow and the <see cref="RetainedBitmap"/> it
/// lazily creates; disposing the source disposes the bitmap. Callers must never dispose the bitmap
/// returned by <see cref="GetBitmap"/> directly. Whoever creates an <see cref="ImageSource"/> owns it —
/// a control that is handed a source must not dispose it.</para>
///
/// <para><b>Device loss.</b> The framework keeps no CPU copy of a retained bitmap, so this type keeps
/// its own decoded shadow, subscribes to <see cref="RetainedBitmap.ContentLost"/> and re-uploads the
/// whole surface whenever the device is recreated. Consumers just draw; recovery is automatic.</para>
///
/// <para><b>Threading.</b> The static factories are safe on any thread (decode is CPU-only), which is
/// why <see cref="FromUrlAsync(Uri, CancellationToken)"/> can fetch and decode entirely off the UI
/// thread. GPU residency is UI-thread-affine: <see cref="GetBitmap"/> must be called from paint code
/// on the UI thread, and once a bitmap exists <see cref="Dispose"/> is UI-thread-affine too (it
/// releases a Direct2D resource).</para>
///
/// <para><b>Drawing.</b> Always draw through
/// <see cref="IDrawingContext.DrawRetainedBitmap"/> with the bitmap from <see cref="GetBitmap"/> —
/// never through <see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/>, whose one-entry reference-keyed cache
/// re-uploads every image every frame as soon as two images are alive. The exception is a context that refuses
/// retained bitmaps (the offscreen captures), where <c>Image</c> and <c>Avatar</c> draw one frame's upload.</para>
/// </summary>
public sealed class ImageSource : IDisposable
{
    // Bounds what a hostile or mistaken URL can allocate: GetByteArrayAsync buffers the whole body
    // BEFORE maxDim can act on the decoded pixels. 64 MB comfortably exceeds any real image that fits
    // the device-texture limits while capping the damage.
    private const long MaxUrlResponseBytes = 64 * 1024 * 1024;

    private static readonly Lazy<HttpClient> _httpClient = new(() =>
        new HttpClient { MaxResponseContentBufferSize = MaxUrlResponseBytes }
    );

    private byte[]? _shadow;
    private RetainedBitmap? _bitmap;
    private bool _disposed;

    private ImageSource(byte[] shadow, int width, int height)
    {
        _shadow = shadow;
        Width = width;
        Height = height;
    }

    /// <summary>Decoded pixel width — after any <c>maxDim</c> downscale, so also the retained bitmap's width.</summary>
    public int Width { get; }

    /// <summary>Decoded pixel height — after any <c>maxDim</c> downscale, so also the retained bitmap's height.</summary>
    public int Height { get; }

    internal byte[]? ShadowForTest => _shadow;

    /// <summary>
    /// A copy of the decoded pixels in this type's pixel format contract (premultiplied BGRA8,
    /// top-down, stride = <see cref="Width"/> * 4), for callers that re-encode or inspect the image.
    /// </summary>
    public byte[] CopyPixels()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return (byte[])_shadow!.Clone();
    }

    /// <summary>
    /// Default longest-side cap applied by every factory that does not take an explicit <c>maxDim</c>.
    /// Bounds VRAM for arbitrarily large sources. Note this exceeds the 2048-texel limit of
    /// feature-level-9.1 devices — see <see cref="GetBitmap"/>.
    /// </summary>
    public const int DefaultMaxDimension = 4096;

    /// <summary>
    /// Decodes an image file (PNG/JPEG/BMP/GIF — whatever GDI+ has a codec for), downscaling to fit
    /// <paramref name="maxDim"/> on the longest side (never upscaling). Returns null if the file is
    /// missing, unreadable or not a decodable image, or if <paramref name="maxDim"/> is not positive.
    /// </summary>
    public static ImageSource? FromFile(string path, int maxDim = DefaultMaxDimension)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Wrap(ImageDecoder.Decode(path, maxDim));
    }

    /// <summary>
    /// Decodes an in-memory image buffer (a container format such as PNG/JPEG/BMP/GIF, not raw
    /// pixels), downscaling to fit <paramref name="maxDim"/> on the longest side (never upscaling).
    /// Returns null if the bytes are not a decodable image or <paramref name="maxDim"/> is not positive.
    /// </summary>
    public static ImageSource? FromBytes(ReadOnlySpan<byte> data, int maxDim = DefaultMaxDimension) =>
        Wrap(ImageDecoder.Decode(data, maxDim));

    /// <summary>
    /// Reads <paramref name="stream"/> to its end from the current position and decodes the bytes as an
    /// image. The stream needs neither a length nor seeking, is not disposed, and is left positioned at
    /// its end. Returns null if the stream cannot be read or does not contain a decodable image.
    /// </summary>
    public static ImageSource? FromStream(Stream stream, int maxDim = DefaultMaxDimension)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return FromBytes(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), maxDim);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Decodes an embedded manifest resource from the CALLER-SUPPLIED assembly via
    /// <see cref="Assembly.GetManifestResourceStream(string)"/> — no scanning or reflective discovery,
    /// so the lookup is NativeAOT/trimming-safe. <paramref name="name"/> is the fully qualified
    /// manifest resource name. Returns null if the resource does not exist or is not a decodable image.
    /// </summary>
    public static ImageSource? FromResource(Assembly assembly, string name, int maxDim = DefaultMaxDimension)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(name);
        using Stream? stream = assembly.GetManifestResourceStream(name);
        return stream is null ? null : FromStream(stream, maxDim);
    }

    /// <summary>
    /// Decodes the image currently on the Windows clipboard (CF_DIB; Windows synthesises it from
    /// CF_BITMAP automatically). Straight-alpha clipboard pixels are premultiplied during conversion.
    /// Returns null when the clipboard holds no image or the data cannot be converted.
    /// </summary>
    public static ImageSource? FromClipboard(int maxDim = DefaultMaxDimension)
    {
        if (maxDim <= 0 || !AutomationClipboard.ContainsImage())
            return null;
        byte[]? dib = AutomationClipboard.GetImageBytes();
        return dib is null ? null : FromDib(dib, maxDim);
    }

    /// <summary>Conversion core of <see cref="FromClipboard"/>, split out so it is testable without touching the real clipboard.</summary>
    internal static ImageSource? FromDib(ReadOnlySpan<byte> dib, int maxDim)
    {
        if (maxDim <= 0)
            return null;
        var converted = DibConverter.Convert(dib);
        if (converted is null)
            return null;
        var (bgra, width, height) = converted.Value;
        if (width <= maxDim && height <= maxDim)
            return new ImageSource(bgra, width, height);
        return Wrap(ImageDecoder.Resample(bgra, width, height, maxDim));
    }

    /// <summary>
    /// Downloads an image over HTTP(S) and decodes it with the default 4096-pixel dimension cap. See
    /// <see cref="FromUrlAsync(Uri, int, CancellationToken)"/> for the full semantics.
    /// </summary>
    public static Task<ImageSource?> FromUrlAsync(Uri url, CancellationToken cancellationToken = default) =>
        FromUrlAsync(url, DefaultMaxDimension, cancellationToken);

    /// <summary>
    /// Downloads an image over HTTP(S) and decodes it — fetch and decode both run off the calling
    /// thread, so this is safe to await from the UI thread; nothing GPU-side is touched until the
    /// returned source is first painted. Returns null on any network or decode failure (a non-success
    /// status code, a timeout, a response body over 64 MB, undecodable bytes). Cancellation via
    /// <paramref name="cancellationToken"/> propagates as <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task<ImageSource?> FromUrlAsync(Uri url, int maxDim, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        try
        {
            byte[] data = await _httpClient.Value.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
            return FromBytes(data, maxDim);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Returns the retained GPU bitmap for this image, creating it from <paramref name="context"/> via
    /// <see cref="IDrawingContext.CreateRetainedBitmap"/> and uploading the pixels on first call;
    /// subsequent calls return the same resident bitmap with zero uploads. If device loss invalidated
    /// the bitmap's content and the re-upload has not run yet, this restores it before returning, so
    /// paint code never draws a blank surface. Call from paint code on the UI thread; the bitmap
    /// remains owned by this source — draw it via <see cref="IDrawingContext.DrawRetainedBitmap"/>,
    /// never dispose it. The source stays bound to the render device it first painted on; draw it
    /// through the window it was created for.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The source has been disposed.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
    /// <exception cref="NotSupportedException">The drawing backend does not support retained bitmaps.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The decoded size exceeds the device's maximum bitmap size (<c>GetMaximumBitmapSize()</c>). Note
    /// the default <c>maxDim</c> of 4096 exceeds the 2048-texel limit of feature-level-9.1 devices —
    /// callers targeting such hardware must pass a smaller <c>maxDim</c> to the factory.
    /// </exception>
    /// <exception cref="DrawingBackendException">The native pixel upload failed.</exception>
    public RetainedBitmap GetBitmap(IDrawingContext context)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);

        if (_bitmap is null)
        {
            _bitmap = context.CreateRetainedBitmap(Width, Height);
            _bitmap.ContentLost += OnContentLost;
            try
            {
                Upload();
            }
            catch
            {
                // Roll the bitmap back entirely: a created-but-never-uploaded bitmap has
                // IsContentLost == false, so keeping it would wedge the source into silently
                // handing out a blank surface forever with no retry path.
                _bitmap.ContentLost -= OnContentLost;
                _bitmap.Dispose();
                _bitmap = null;
                throw;
            }
        }
        else if (_bitmap.IsContentLost)
        {
            Upload();
        }

        return _bitmap;
    }

    /// <summary>
    /// Draws the source rectangle into the destination for this frame only, from the decoded pixels. For a context
    /// that refuses retained bitmaps (<see cref="IDrawingContext.CreateRetainedBitmap"/> throws
    /// <see cref="NotSupportedException"/>), such as the offscreen capture paths.
    /// </summary>
    internal void DrawUnretained(
        IDrawingContext context,
        float dx,
        float dy,
        float dw,
        float dh,
        float sx,
        float sy,
        float sw,
        float sh,
        BitmapInterpolation interpolation
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        if (_shadow is not { } shadow || sw <= 0 || sh <= 0)
            return;

        // DrawImageData has no source rectangle: scale the whole image so the source rectangle lands on the
        // destination, and clip to the destination.
        float scaleX = dw / sw;
        float scaleY = dh / sh;
        uint state = context.SaveState();
        try
        {
            context.SetClip(dx, dy, dw, dh);
            context.DrawImageData(
                shadow,
                Width,
                Height,
                dx - sx * scaleX,
                dy - sy * scaleY,
                Width * scaleX,
                Height * scaleY,
                interpolation
            );
        }
        finally
        {
            context.RestoreState(state);
        }
    }

    private void OnContentLost()
    {
        // The handler can still run after Dispose (it may already be queued on the message loop when
        // the source is disposed), so it must re-check state rather than assume liveness.
        if (_disposed || _bitmap is null || !_bitmap.IsContentLost)
            return;
        try
        {
            Upload();
        }
        catch
        {
            // ContentLost is raised inline from the manager's recreate walk — an escaping exception
            // would abort recreation for every remaining bitmap in the process. Swallow and leave
            // IsContentLost set so the lazy GetBitmap check retries on the next paint.
        }
    }

    private void Upload() => _bitmap!.CopyFromMemory(_shadow, Width * 4, 0, 0, Width, Height);

    /// <summary>
    /// Releases the CPU shadow and the owned retained bitmap (unsubscribing its
    /// <see cref="RetainedBitmap.ContentLost"/> first). Idempotent. UI-thread-affine once a bitmap
    /// exists, i.e. once the source has been painted.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_bitmap is not null)
        {
            _bitmap.ContentLost -= OnContentLost;
            _bitmap.Dispose();
            _bitmap = null;
        }
        _shadow = null;
    }

    private static ImageSource? Wrap((byte[] Bgra, int Width, int Height)? decoded) =>
        decoded is null ? null : new ImageSource(decoded.Value.Bgra, decoded.Value.Width, decoded.Value.Height);
}
