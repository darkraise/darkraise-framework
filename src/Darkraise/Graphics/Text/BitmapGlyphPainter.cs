using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Bitmaps;

namespace Darkraise.Graphics.Text;

// Draws the pictures a font holds of its glyphs, resized to the text.
internal sealed class BitmapGlyphPainter
{
    // What the kept pictures may hold together; past it they are read afresh.
    private const long MaxKeptPixels = 1 << 21;

    // Fonts hold pictures of up to about 200 pixels; one of this size is an attack.
    private static readonly DecodeLimits Limits = new() { MaxPixels = 1 << 20, MaxFrames = 1 };

    // One codec, so that a font cannot reach the others.
    private static readonly CodecRegistry Codecs = new CodecRegistryBuilder().Add(new PngCodec()).Build();

    private static readonly PixelFormat Premultiplied = new(
        ColorModel.Rgb,
        SampleType.UInt8,
        AlphaMode.Premultiplied,
        ChannelOrder.Bgr
    );

    private readonly Dictionary<(int Strike, ushort GlyphId), Picture> _pictures = [];
    private readonly FontInstance _font;
    private readonly BitmapStrikes _strikes;
    private long _keptPixels;

    private BitmapGlyphPainter(FontInstance font, BitmapStrikes strikes)
    {
        _font = font;
        _strikes = strikes;
    }

    internal static BitmapGlyphPainter? For(FontInstance font)
    {
        BitmapStrikes? strikes =
            font.Face.Data.ColorBitmaps ?? (font.Face.Format == FontFormat.NoOutlines ? font.Face.Data.Bitmaps : null);
        return strikes is null ? null : new BitmapGlyphPainter(font, strikes);
    }

    internal bool Has(ushort glyphId) => _strikes.Find(glyphId, 1) >= 0;

    // False for a glyph without a picture. The matrix takes ems, with y pointing down, to the canvas's coordinates.
    internal bool TryDraw(Canvas canvas, ushort glyphId, Matrix3x2D matrix, Paint text, CancellationToken cancellationToken)
    {
        Matrix3x2D whole = canvas.Matrix * matrix;
        double size = Math.Sqrt(Math.Abs((whole.M11 * whole.M22) - (whole.M12 * whole.M21)));
        int strike = _strikes.Find(glyphId, size);
        if (strike < 0)
            return false;

        if (Get(strike, glyphId, cancellationToken) is not { } picture)
            return false;
        if (picture.Area.Width <= 0 || picture.Area.Height <= 0)
            return true;
        Canvas.CanvasMark mark = canvas.Mark();
        try
        {
            canvas.Save();
            canvas.Transform(matrix);
            if (picture.IsCoverage)
                DrawCoverage(canvas, picture, text.WithMatrix(Matrices.TryInvert(matrix, out Matrix3x2D back) ? back : default));
            else
                canvas.Fill(GraphicsPath.Rectangle(picture.Area), picture.Paint);
            canvas.Restore();
        }
        catch
        {
            canvas.GoBackTo(mark);
            throw;
        }

        return true;
    }

    // The text's paint, as far as the picture covers it.
    private static void DrawCoverage(Canvas canvas, Picture picture, Paint text)
    {
        GraphicsPath area = GraphicsPath.Rectangle(picture.Area);
        canvas.ClipToPixels(Box.Of(picture.Area, canvas.Matrix));
        canvas.BeginGroup();
        canvas.FillClip(text);
        canvas.BeginGroup();
        canvas.Fill(area, picture.Paint);
        canvas.EndGroup(PorterDuff.DestinationIn);
        canvas.EndGroup();
    }

    private Picture? Get(int strike, ushort glyphId, CancellationToken cancellationToken)
    {
        if (_pictures.TryGetValue((strike, glyphId), out Picture? kept))
            return kept;

        if (_strikes.Get(strike, glyphId) is not { } glyph)
            return null;
        double x = (double)glyph.Left / Math.Max(glyph.PpemX, 1),
            y = -(double)glyph.Top / glyph.PpemY;
        if (_strikes.IsFromOutline && _font.GetOutline(glyphId, new NoSink(), cancellationToken) is { } outline)
        {
            x += (double)_font.GetLeftSideBearing(glyphId) / _font.Face.UnitsPerEm;
            y -= (double)outline.YMin / _font.Face.UnitsPerEm;
        }

        var area = new RectD(x, y, (double)glyph.Width / Math.Max(glyph.PpemX, 1), (double)glyph.Height / glyph.PpemY);
        ImagePaint? image = glyph.Width == 0 || glyph.Height == 0 ? null : CreatePaint(glyph, cancellationToken);
        // A PNG file's own size, which need not be the one the strike gives.
        long pixels = image is null ? 0 : (long)image.Width * image.Height;
        var picture = new Picture(
            image is null
                ? new SolidPaint(default(ColorRgba))
                : image.WithMatrix(new Matrix3x2D(area.Width / image.Width, 0, 0, area.Height / image.Height, area.X, area.Y)),
            area,
            glyph.Kind == BitmapGlyphKind.Coverage
        );
        if (_keptPixels + pixels > MaxKeptPixels)
        {
            _pictures.Clear();
            _keptPixels = 0;
        }

        _keptPixels += pixels;
        _pictures.Add((strike, glyphId), picture);
        return picture;
    }

    private static ImagePaint CreatePaint(BitmapGlyph glyph, CancellationToken cancellationToken)
    {
        using PixelBuffer image = Read(glyph, cancellationToken);
        return new ImagePaint(image, TileMode.Clamp, TileMode.Clamp);
    }

    private static PixelBuffer Read(BitmapGlyph glyph, CancellationToken cancellationToken)
    {
        if (glyph.Kind == BitmapGlyphKind.Png)
        {
            using IByteSource source = ByteSource.FromMemory(glyph.Data);
            try
            {
                return Codecs.DecodeToBuffer(source, limits: Limits, cancellationToken: cancellationToken);
            }
            catch (UnsupportedFormatException error)
            {
                throw new MalformedFileException($"The picture of a glyph cannot be read: {error.Message}", error);
            }
        }

        PixelBuffer image = PixelBuffer.Allocate(glyph.Width, glyph.Height, Premultiplied);
        ReadOnlySpan<byte> data = glyph.Data.Span;
        for (int y = 0; y < glyph.Height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            if (glyph.Kind == BitmapGlyphKind.Bgra)
            {
                data.Slice(y * glyph.Width * 4, glyph.Width * 4).CopyTo(row);
                continue;
            }

            Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(row);
            for (int x = 0; x < glyph.Width; x++)
                pixels[x] = data[(y * glyph.Width) + x] * 0x01010101u;
        }

        return image;
    }

    private sealed class NoSink : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y) { }

        public void LineTo(float x, float y) { }

        public void QuadraticTo(float controlX, float controlY, float x, float y) { }

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) { }

        public void Close() { }
    }

    private sealed record Picture(Paint Paint, RectD Area, bool IsCoverage);
}
