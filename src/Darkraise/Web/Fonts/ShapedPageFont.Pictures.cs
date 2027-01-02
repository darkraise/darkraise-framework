using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;

namespace Darkraise.Web.Fonts;

internal sealed partial class ShapedPageFont
{
    // The side of a colour glyph's picture; a larger one is drawn smaller and stretched.
    private const int MostGlyphPixels = 1024 * 1024;

    // A font can say that a glyph reaches anywhere.
    private const double FarthestInk = 4;

    private static readonly TimeSpan PictureTime = TimeSpan.FromMilliseconds(250);

    private static readonly Box UsualInk = new(-0.5, -1.4, 1.5, 0.6);

    private Box? _pictureInk;

    private readonly record struct Box(double Left, double Top, double Right, double Bottom)
    {
        internal static Box Nothing =>
            new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

        internal Box Turned => new(Top, -Right, Bottom, -Left);

        internal Box With(Box other, double scale, double x, double y) =>
            new(
                Math.Min(Left, x + other.Left * scale),
                Math.Min(Top, y + other.Top * scale),
                Math.Max(Right, x + other.Right * scale),
                Math.Max(Bottom, y + other.Bottom * scale)
            );
    }

    public override bool IsPicture(ushort glyph)
    {
        try
        {
            return !_font.Damaged.Contains(glyph) && _font.Painter.IsPicture(glyph);
        }
        catch (FileFormatException)
        {
            _font.Damaged.Add(glyph);
            return false;
        }
    }

    public override PageTextPicture? DrawGlyph(ushort glyph, float scale, DisplayColor color)
    {
        PageGlyph[] alone = [new(glyph, 0, 0)];
        return Draw(
            alone,
            InkOf(alone),
            0,
            scale,
            MostGlyphPixels,
            new SolidPaint(new System.Numerics.Vector4(color.R, color.G, color.B, 1))
        );
    }

    public override PageTextPicture? DrawShadow(IReadOnlyList<PageGlyph> glyphs, float scale, DisplayColor color, float deviation)
    {
        ArgumentNullException.ThrowIfNull(glyphs);
        if (color.IsTransparent)
            return null;
        deviation = float.IsFinite(deviation) ? Math.Max(0, deviation) : 0;
        // Three deviations hold all of the blur that an 8-bit alpha shows.
        if (
            Draw(
                glyphs,
                InkOf(glyphs),
                3 * deviation,
                scale,
                ShadowRasterizer.MaxPixels,
                new SolidPaint(new System.Numerics.Vector4(0, 0, 0, 1))
            )
            is not { } shape
        )
            return null;
        float[] alpha = new float[shape.Width * shape.Height];
        for (int i = 0; i < alpha.Length; i++)
            alpha[i] = shape.Pixels[4 * i + 3] / 255f;
        alpha = ShadowRasterizer.Blur(alpha, shape.Width, shape.Height, deviation * shape.Width / shape.Bounds.Width);
        Array.Clear(shape.Pixels);
        bool shows = false;
        for (int i = 0; i < alpha.Length; i++)
            shows |= ShadowRaster.Write(shape.Pixels, 4 * i, color, alpha[i]);
        return shows ? shape : null;
    }

    private Box InkOf(IReadOnlyList<PageGlyph> glyphs)
    {
        Box ink = Box.Nothing;
        foreach (PageGlyph glyph in glyphs)
            if (IsPicture(glyph.Glyph))
                Add(glyph, _pictureInk ??= PictureInk());
            else if (OutlineOf(glyph.Glyph) is { IsEmpty: false } outline)
            {
                RectD box = outline.GetControlBounds();
                Add(glyph, new Box(box.X, box.Y, box.X + box.Width, box.Y + box.Height));
            }
        return ink;

        void Add(PageGlyph glyph, Box box) => ink = ink.With(glyph.IsUpright ? box.Turned : box, Size, glyph.X, glyph.Y);
    }

    // What a picture covers is known once it is drawn: about the room that the font says its glyphs take.
    private Box PictureInk()
    {
        var (left, bottom, right, top) = (
            _font.Shaping.Face.Bounds.XMin / _font.UnitsPerEm,
            _font.Shaping.Face.Bounds.YMin / _font.UnitsPerEm,
            _font.Shaping.Face.Bounds.XMax / _font.UnitsPerEm,
            _font.Shaping.Face.Bounds.YMax / _font.UnitsPerEm
        );
        return UsualInk.With(
            new Box(
                Math.Max(left, -FarthestInk),
                Math.Max(-top, -FarthestInk),
                Math.Min(right, FarthestInk),
                Math.Min(-bottom, FarthestInk)
            ),
            1,
            0,
            0
        );
    }

    private PageTextPicture? Draw(
        IReadOnlyList<PageGlyph> glyphs,
        Box ink,
        double margin,
        double scale,
        int mostPixels,
        Paint paint
    )
    {
        double across = ink.Right - ink.Left + 2 * margin,
            down = ink.Bottom - ink.Top + 2 * margin;
        if (!(across > 0 && down > 0 && scale > 0) || !double.IsFinite(across * down * scale * scale))
            return null;
        // A pixel on each side for the edges that lie between two.
        scale = Math.Min(scale, Math.Sqrt(mostPixels / (across * down)));
        scale = Math.Min(scale, (ShadowRasterizer.MaxSide - 2) / Math.Max(across, down));
        // The origin is where pixels meet, so that a host can put it on one of its own.
        double left = Math.Floor((ink.Left - margin) * scale),
            top = Math.Floor((ink.Top - margin) * scale);
        int width = (int)(Math.Ceiling((ink.Right + margin) * scale) - left) + 1,
            height = (int)(Math.Ceiling((ink.Bottom + margin) * scale) - top) + 1;
        byte[] bytes = new byte[4 * width * height];
        using var late = new CancellationTokenSource(PictureTime);
        using (PixelBuffer pixels = PixelBuffer.Wrap(bytes, width, height, SvgDocument.PixelFormat, 4 * width))
        {
            var canvas = new Canvas(pixels, cancellationToken: late.Token);
            var page = new Matrix3x2D(scale, 0, 0, scale, -left, -top);
            foreach (PageGlyph glyph in glyphs)
                try
                {
                    if (_font.Damaged.Contains(glyph.Glyph))
                        continue;
                    canvas.Matrix = glyph.IsUpright ? page * new Matrix3x2D(0, 1, -1, 0, glyph.X, glyph.Y) : page;
                    _font.Painter.Draw(
                        canvas,
                        [new PlacedGlyph(glyph.Glyph, glyph.IsUpright ? default : new PointD(glyph.X, glyph.Y))],
                        Size,
                        paint,
                        late.Token
                    );
                }
                catch (FileFormatException)
                {
                    _font.Damaged.Add(glyph.Glyph);
                }
                catch (OperationCanceledException)
                {
                    if (glyphs.Count == 1)
                        _font.Damaged.Add(glyph.Glyph);
                    break;
                }
        }
        var bounds = new DisplayRect(
            (float)(left / scale),
            (float)(top / scale),
            (float)(width / scale),
            (float)(height / scale)
        );
        return new PageTextPicture(bounds, width, height, bytes);
    }
}
