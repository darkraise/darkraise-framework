namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A passive raster image display primitive — the framework's <c>&lt;img&gt;</c>. It draws a single
/// <see cref="Graphics.ImageSource"/> scaled and positioned by <see cref="SizeMode"/> (the CSS
/// <c>object-fit</c> axis), leaving interaction (zoom, pan, alpha inspection) to the separate
/// <see cref="ImageView"/> inspector.
///
/// <para><b>Pixel format.</b> The pixels come straight from <see cref="Graphics.ImageSource"/>, which owns
/// the premultiplied-BGRA8 decode and the one GPU-resident bitmap; this control never touches raw pixels.
/// Because the source retains its bitmap across frames and survives device loss, painting is just a blit —
/// no per-frame upload.</para>
///
/// <para><b>Ownership.</b> A source assigned to <see cref="Source"/> is CALLER-owned: the control never
/// disposes it, so the same <see cref="Graphics.ImageSource"/> can be shared by several controls. A source
/// the control creates for you via <see cref="SourcePath"/> is CONTROL-owned: the control disposes it when
/// it is replaced and on teardown. See each member for the exact contract.</para>
/// </summary>
public class Image : Control
{
    private ImageSource? _source;
    private bool _ownsSource;
    private string? _sourcePath;
    private ImageSizeMode _sizeMode = ImageSizeMode.Fit;

    // Monotonic "which load is the current intent" token, bumped by every source-setting operation
    // (Source/SourcePath/TryLoadClipboard and each LoadUrlAsync start). A LoadUrlAsync captures it before
    // fetching and re-checks it after; if it moved on, a newer load superseded this one. UI-thread-affine:
    // read and written only on the UI thread, so it needs no interlocking.
    private int _loadGeneration;

    // Test seam: overrides the clipboard fetch so the CF_DIB conversion path is exercisable headlessly
    // (synthesised DIB bytes) without touching the real Windows clipboard. Null in production.
    internal Func<int, ImageSource?>? ClipboardSourceOverride { get; set; }

    // Test seam: overrides the URL fetch+decode so the marshal/supersede logic is testable with an
    // injected source provider — no test ever hits the real network. Null in production.
    internal Func<Uri, int, CancellationToken, Task<ImageSource?>>? UrlSourceOverride { get; set; }

    /// <summary>Creates an empty image display; assign <see cref="Source"/> or <see cref="SourcePath"/> to show pixels.</summary>
    public Image()
    {
        // Opt into the box model so ComputeBoxStyle's per-mode ClipContent is honoured by the renderer.
        UsesBoxModel = true;
    }

    /// <summary>
    /// The image to display, or <see langword="null"/> to display nothing. A source set through this
    /// property is <b>caller-owned</b>: the control draws it but never disposes it, so one
    /// <see cref="Graphics.ImageSource"/> may be shared across multiple controls and is freed by whoever
    /// created it. Assigning here frees any source the control had previously created via
    /// <see cref="SourcePath"/> (that one was control-owned) and clears <see cref="SourcePath"/>.
    /// </summary>
    public ImageSource? Source
    {
        get => _source;
        set => SetSource(value, owned: false, path: null);
    }

    /// <summary>
    /// Convenience: a file path the control decodes into a <b>control-owned</b> <see cref="Graphics.ImageSource"/>
    /// (via <see cref="Graphics.ImageSource.FromFile(string, int)"/> capped at <see cref="MaxDecodeDimension"/>).
    /// Because the control created it, the control disposes it when this is replaced and on teardown — set
    /// <see cref="MaxDecodeDimension"/> first if you need a non-default cap. A missing or undecodable file
    /// leaves <see cref="Source"/> <see langword="null"/> (nothing is drawn). Returns the last path assigned,
    /// or <see langword="null"/> if the source was set directly through <see cref="Source"/>.
    /// </summary>
    public string? SourcePath
    {
        get => _sourcePath;
        set => SetSource(value is null ? null : ImageSource.FromFile(value, MaxDecodeDimension), owned: true, path: value);
    }

    /// <summary>
    /// How the image is scaled and positioned within the control's content box — the CSS <c>object-fit</c>
    /// axis (see <see cref="ImageSizeMode"/> for each value's effect). <see cref="ImageSizeMode.Fit"/> by
    /// default: scale to fit inside the box, letterboxing the shorter axis. The overflowing modes
    /// (<see cref="ImageSizeMode.FitWidth"/>, <see cref="ImageSizeMode.FitHeight"/>,
    /// <see cref="ImageSizeMode.None"/>) are clipped to the box automatically.
    /// </summary>
    public ImageSizeMode SizeMode
    {
        get => _sizeMode;
        set
        {
            if (_sizeMode == value)
                return;
            _sizeMode = value;
            // The overflow set drives ClipContent, so the cached box style must rebuild; snap it (no fade).
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    /// <summary>
    /// Sampling quality for the blit — the independent axis to <see cref="SizeMode"/>'s geometry. Defaults
    /// to <see cref="BitmapInterpolation.Linear"/> (smooth), the right choice for a photographic display
    /// image; set <see cref="BitmapInterpolation.NearestNeighbor"/> for crisp pixel-art or icon scaling.
    /// </summary>
    public BitmapInterpolation Interpolation { get; set; } = BitmapInterpolation.Linear;

    /// <summary>
    /// Longest-side pixel cap applied when the control decodes a <see cref="SourcePath"/> (never upscales;
    /// bounds VRAM for huge files). Defaults to <see cref="Graphics.ImageSource.DefaultMaxDimension"/>. Set
    /// this before assigning <see cref="SourcePath"/>; it does not affect a source supplied through
    /// <see cref="Source"/>, which was decoded by its own factory.
    /// </summary>
    public int MaxDecodeDimension { get; set; } = ImageSource.DefaultMaxDimension;

    /// <summary>
    /// Loads the image currently on the Windows clipboard (a screenshot or copied bitmap) into a
    /// <b>control-owned</b> <see cref="Graphics.ImageSource"/> and displays it. Synchronous — the clipboard
    /// read and CF_DIB conversion are cheap and in-process. The created source is capped at
    /// <see cref="MaxDecodeDimension"/> and, being control-owned, is disposed when it is replaced and on
    /// teardown, exactly like <see cref="SourcePath"/>. Returns <see langword="true"/> when an image was
    /// loaded; returns <see langword="false"/> and <b>leaves the current image unchanged</b> when the
    /// clipboard holds no image (or its data cannot be converted).
    /// </summary>
    public bool TryLoadClipboard()
    {
        ImageSource? source = ClipboardSourceOverride is not null
            ? ClipboardSourceOverride(MaxDecodeDimension)
            : ImageSource.FromClipboard(MaxDecodeDimension);
        if (source is null)
            return false;
        SetSource(source, owned: true, path: null);
        return true;
    }

    /// <summary>
    /// <b>Opt-in network I/O</b> (gate D13): downloads an image over HTTP(S) and, on success, displays it
    /// as a <b>control-owned</b> <see cref="Graphics.ImageSource"/> capped at <see cref="MaxDecodeDimension"/>.
    /// The fetch and decode run entirely off the UI thread; only the swap into this control (and its
    /// invalidate) is marshalled back onto the UI thread, because GPU residency is UI-thread-affine. Like
    /// <see cref="SourcePath"/>, the created source is disposed when it is replaced and on teardown.
    ///
    /// <para><b>Never throws for runtime failures.</b> A bad URL, network error, non-success status,
    /// oversized body, decode failure or non-image resource returns <see langword="false"/>; nothing is
    /// thrown into the message loop. (A null <paramref name="url"/> is a caller bug and still throws.)</para>
    ///
    /// <para><b>Cancellation and supersession drop the result silently.</b> If
    /// <paramref name="cancellationToken"/> is cancelled, or a newer load — another <c>LoadUrlAsync</c>,
    /// <see cref="TryLoadClipboard"/>, or an assignment to <see cref="Source"/>/<see cref="SourcePath"/> —
    /// started after this call, the decoded source is dropped and disposed rather than clobbering the newer
    /// image, and this returns <see langword="false"/>. A slow fetch can therefore never overwrite a more
    /// recent image, even without a wired-up token.</para>
    /// </summary>
    /// <returns><see langword="true"/> if this load's image was assigned; otherwise <see langword="false"/>.</returns>
    public async Task<bool> LoadUrlAsync(Uri url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        int generation = ++_loadGeneration; // this load's identity, re-checked before the swap

        ImageSource? decoded;
        try
        {
            decoded = UrlSourceOverride is not null
                ? await UrlSourceOverride(url, MaxDecodeDimension, cancellationToken).ConfigureAwait(false)
                : await ImageSource.FromUrlAsync(url, MaxDecodeDimension, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // FromUrlAsync returns null for expected failures but rethrows on cancellation, and a seam could
            // throw anything. Either way this load simply fails: nothing escapes into the message loop.
            return false;
        }

        if (decoded is null)
            return false;

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        MarshalToUi(() =>
        {
            try
            {
                // Re-check on the UI thread: a newer load (which bumped _loadGeneration) or a cancellation
                // between fetch-start and now makes this result stale — drop and dispose it, never assign.
                if (generation != _loadGeneration || cancellationToken.IsCancellationRequested)
                {
                    decoded.Dispose();
                    tcs.SetResult(false);
                    return;
                }
                SetSource(decoded, owned: true, path: null);
                tcs.SetResult(true);
            }
            catch
            {
                decoded.Dispose();
                tcs.SetResult(false);
            }
        });
        return await tcs.Task.ConfigureAwait(false);
    }

    // Runs the swap on the UI thread: inline when already there or when no message loop is pumping
    // (headless tests/harnesses), otherwise posted via BeginInvoke — the codebase's cross-thread idiom
    // (RetainedBitmap.RecreateNative et al.).
    private static void MarshalToUi(Action action)
    {
        if (!Core.MessageLoop.IsRunning || Core.MessageLoop.CheckAccess())
            action();
        else
            Core.MessageLoop.BeginInvoke(action);
    }

    private void SetSource(ImageSource? source, bool owned, string? path)
    {
        // Any explicit source-setting operation is newer intent than an in-flight URL fetch — advance the
        // generation so a slower LoadUrlAsync that captured an earlier value drops its result on completion.
        _loadGeneration++;
        if (ReferenceEquals(_source, source))
        {
            _sourcePath = path;
            return;
        }
        // Free only a source THIS control created; a caller-owned one may still be in use elsewhere.
        if (_ownsSource)
            _source?.Dispose();
        _source = source;
        _ownsSource = owned && source is not null;
        _sourcePath = path;
        RequestHostLayout(); // the natural-size measure depends on the source dimensions
        Invalidate();
    }

    /// <summary>Clip the content box only for the modes whose destination can exceed it; the others never overflow.</summary>
    protected override BoxStyle ComputeBoxStyle() =>
        new() { ClipContent = _sizeMode is ImageSizeMode.FitWidth or ImageSizeMode.FitHeight or ImageSizeMode.None };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_source is null)
            return;

        var (dest, src) = ImageFit.Compute(_sizeMode, _source.Width, _source.Height, contentArea.Width, contentArea.Height);
        if (dest.Width <= 0 || dest.Height <= 0)
            return;

        RetainedBitmap? bitmap;
        try
        {
            bitmap = _source.GetBitmap(ctx);
            // A source already resident on a live window still hands back its cached bitmap here, which an
            // offscreen capture context cannot draw.
            if (!ctx.CanDrawRetainedBitmap(bitmap))
                bitmap = null;
        }
        catch (NotSupportedException)
        {
            bitmap = null;
        }
        catch
        {
            // GetBitmap can throw (a non-bitmap backend, a surface over the device's max bitmap size, or a
            // native upload failure). A throw here would escape into the message loop's paint handler, so
            // swallow it and skip this frame's draw rather than tearing down the whole paint.
            return;
        }

        if (bitmap is null)
        {
            // The offscreen capture contexts refuse retained bitmaps by design; draw this frame from the CPU pixels.
            try
            {
                _source.DrawUnretained(
                    ctx,
                    dest.X + contentArea.X,
                    dest.Y + contentArea.Y,
                    dest.Width,
                    dest.Height,
                    src.X,
                    src.Y,
                    src.Width,
                    src.Height,
                    Interpolation
                );
            }
            catch
            {
                // Same guard as above: a throw must not escape into the paint handler.
            }
            return;
        }

        // ImageFit returns box-local coordinates; offset by the content box's own origin before drawing.
        ctx.DrawRetainedBitmap(
            bitmap,
            dest.X + contentArea.X,
            dest.Y + contentArea.Y,
            dest.Width,
            dest.Height,
            src.X,
            src.Y,
            src.Width,
            src.Height,
            Interpolation
        );
    }

    public override Size MeasureOverride(Size available)
    {
        bool hasSource = _source is not null;
        int imageWidth = _source?.Width ?? 0;
        int imageHeight = _source?.Height ?? 0;

        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);
        var insets = InflateByBoxInsets(Size.Empty);
        if (HasExplicitWidth)
        {
            int contentWidth = Math.Max(0, AuthoredWidth - insets.Width);
            return new Size(
                AuthoredWidth,
                hasSource ? (int)MathF.Round(contentWidth * imageHeight / (float)imageWidth) + insets.Height : 0
            );
        }
        if (HasExplicitHeight)
        {
            int contentHeight = Math.Max(0, AuthoredHeight - insets.Height);
            return new Size(
                hasSource ? (int)MathF.Round(contentHeight * imageWidth / (float)imageHeight) + insets.Width : 0,
                AuthoredHeight
            );
        }
        if (!hasSource)
            return new Size(0, 0);
        return new Size(
            Math.Min(imageWidth + insets.Width, available.Width),
            Math.Min(imageHeight + insets.Height, available.Height)
        );
    }

    protected override void OnDisposing()
    {
        // Free only a source the control created (via SourcePath); a caller-supplied Source is not ours.
        if (_ownsSource)
            _source?.Dispose();
        _source = null;
        _ownsSource = false;
        base.OnDisposing();
    }
}
