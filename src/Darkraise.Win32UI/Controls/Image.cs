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

    /// <summary>Creates an empty image display; assign <see cref="Source"/> or <see cref="SourcePath"/> to show pixels.</summary>
    public Image()
    {
        // Opt into the box model so ComputeBoxStyle's per-mode ClipContent (and any border/radius the
        // consumer sets) is honoured by the renderer.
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

    private void SetSource(ImageSource? source, bool owned, string? path)
    {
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

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        if (_source is null)
            return;

        var (dest, src) = ImageFit.Compute(_sizeMode, _source.Width, _source.Height, area.Width, area.Height);
        if (dest.Width <= 0 || dest.Height <= 0)
            return;

        RetainedBitmap bitmap;
        try
        {
            bitmap = _source.GetBitmap(ctx);
        }
        catch
        {
            // GetBitmap can throw (a non-bitmap backend, a surface over the device's max bitmap size, or a
            // native upload failure). A throw here would escape into the message loop's paint handler, so
            // swallow it and skip this frame's draw rather than tearing down the whole paint.
            return;
        }

        // ImageFit returns box-local coordinates; offset by the content box's own origin before drawing.
        ctx.DrawRetainedBitmap(
            bitmap,
            dest.X + area.X,
            dest.Y + area.Y,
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
            return new Size(Width, Height);
        if (HasExplicitWidth)
            return new Size(Width, hasSource ? (int)MathF.Round(Width * imageHeight / (float)imageWidth) : 0);
        if (HasExplicitHeight)
            return new Size(hasSource ? (int)MathF.Round(Height * imageWidth / (float)imageHeight) : 0, Height);
        if (!hasSource)
            return new Size(0, 0);
        return new Size(Math.Min(imageWidth, available.Width), Math.Min(imageHeight, available.Height));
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
