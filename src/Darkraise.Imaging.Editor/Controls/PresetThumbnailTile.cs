using Darkraise.Imaging.Documents;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Controls;

/// <summary>
/// One preset as a picture: its thumbnail fitted into the top <see cref="EditorMetrics.PresetTileImageH"/>
/// pixels and its name under it. A click (or Enter or Space) raises <see cref="Control.Click"/>; a
/// right-click raises <see cref="RightClicked"/> for the owner's menu. Until a thumbnail arrives the
/// picture area is the sunken surface, so a slow render reads as loading rather than as missing.
/// </summary>
internal sealed class PresetThumbnailTile : Control
{
    private string _caption = "";
    private ThumbnailBitmap? _thumbnail;
    private byte[]? _premultiplied;

    public PresetThumbnailTile()
    {
        Focusable = true;
        Cursor = CursorType.Hand;
        Height = EditorMetrics.PresetTileImageH + EditorMetrics.PresetCaptionH;
    }

    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    /// <summary>Raised on a right-button release that lands on the tile.</summary>
    public event Action? RightClicked;

    public string Caption
    {
        get => _caption;
        set
        {
            if (_caption == value)
                return;
            _caption = value;
            Invalidate();
        }
    }

    /// <summary>The picture, straight alpha as every <see cref="ThumbnailBitmap"/> is, or null while it renders.</summary>
    public ThumbnailBitmap? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (ReferenceEquals(_thumbnail, value))
                return;
            _thumbnail = value;
            // A fresh array per picture: DrawImageData may cache its upload against the array reference. A picture
            // with no width or height has nothing to fit, and PaintTile would divide by it.
            _premultiplied = value is { HasContent: true, Width: > 0, Height: > 0 } picture
                ? Premultiply(picture.Bgra.Span)
                : null;
            Invalidate();
        }
    }

    internal bool HasPictureForTest => _premultiplied is not null;

    internal void ClickForTest() => OnClick();

    internal void RightClickForTest() => OnMouseUp(MouseButton.Right, 0, 0);

    internal void RightReleaseOutsideForTest() => MouseUpForTest(MouseButton.Right, 0, 0, landedOutside: true);

    internal void EnterForTest() => OnMouseEnter();

    internal void LeaveForTest() => OnMouseLeave();

    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Right && !ReleaseLandedOutside)
            RightClicked?.Invoke();
    }

    // The framework declares OnPaintContent protected internal, which an override may only narrow to
    // protected across an assembly boundary (CS0507), so it forwards to an internal twin a test can drive.
    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => PaintTile(ctx, contentArea);

    /// <summary>Raised as the tile paints, which is how its owner learns that it is on screen.</summary>
    internal event Action? Painting;

    internal void PaintTile(IDrawingContext ctx, Rectangle area)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        Painting?.Invoke();
        var tokens = Tokens;
        float imageH = EditorMetrics.PresetTileImageH;
        ctx.FillRoundedRect(area.X, area.Y, area.Width, imageH, tokens.RadiusSm, tokens.SurfaceSunken);
        if (_thumbnail is { } picture && _premultiplied is { } pixels)
        {
            float scale = Math.Min(area.Width / (float)picture.Width, imageH / picture.Height);
            float w = picture.Width * scale,
                h = picture.Height * scale;
            ctx.DrawImageData(
                pixels,
                picture.Width,
                picture.Height,
                area.X + (area.Width - w) / 2f,
                area.Y + (imageH - h) / 2f,
                w,
                h
            );
        }
        var outline =
            IsFocusVisible ? tokens.BorderFocus
            : IsHovered ? tokens.BorderHover
            : tokens.BorderSubtle;
        ctx.DrawRoundedRect(area.X, area.Y, area.Width, imageH, tokens.RadiusSm, outline, IsFocusVisible ? 2f : 1f);
        ThemeRenderer.DrawText(
            ctx,
            _caption,
            IsHovered ? tokens.Foreground : tokens.ForegroundMuted,
            area.X,
            area.Y + imageH,
            area.Width,
            EditorMetrics.PresetCaptionH,
            tokens.FontSizeSm,
            tokens.FontWeightNormal,
            hAlign: 1,
            vAlign: 1,
            trim: true
        );
    }

    /// <summary>Straight to premultiplied BGRA, which <see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/> requires.</summary>
    internal static byte[] Premultiply(ReadOnlySpan<byte> straight)
    {
        var premultiplied = new byte[straight.Length];
        for (int i = 0; i + 3 < straight.Length; i += 4)
        {
            byte a = straight[i + 3];
            premultiplied[i] = (byte)(straight[i] * a / 255);
            premultiplied[i + 1] = (byte)(straight[i + 1] * a / 255);
            premultiplied[i + 2] = (byte)(straight[i + 2] * a / 255);
            premultiplied[i + 3] = a;
        }
        return premultiplied;
    }
}
