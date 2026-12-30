using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Pdf.Writing;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Web;

namespace Darkraise.Documents.Rendering;

/// <summary>What a page is drawn on: a picture, or a page of a PDF file.</summary>
internal abstract class PageSurface
{
    private readonly Dictionary<(long Version, bool IsTile, ImageSampling Sampling), ImagePaint> _paints = [];

    internal abstract void Save();

    internal abstract void Restore();

    internal abstract void Transform(Matrix3x2D matrix);

    internal abstract void Clip(GraphicsPath path, FillRule rule = FillRule.NonZero);

    internal abstract void Fill(GraphicsPath path, Paint paint, FillRule rule = FillRule.NonZero);

    internal abstract void Stroke(GraphicsPath path, Stroke stroke, Paint paint);

    internal abstract void DrawImage(WebImageFrame frame, string? location, RectD place, ImageSampling sampling);

    /// <summary>Draws text; with no paint it is only there to be found, where that means something.</summary>
    internal abstract void DrawText(string text, ShapedTextMeasurer.PlacedRun run, PointD origin, Paint? paint);

    /// <summary>Whether the surface takes the file of a picture as it is, so that nobody has to decode it.</summary>
    internal virtual bool HasFile(string location) => false;

    /// <summary>Draws a picture <see cref="HasFile"/> is true for.</summary>
    internal virtual void DrawFile(string location, RectD place) => throw new NotSupportedException();

    /// <summary>Begins what is drawn together, then with this opacity and blend.</summary>
    internal abstract void BeginGroup(double opacity, PaintBlend blend);

    internal abstract void EndGroup();

    /// <summary>A frame as a paint whose pixels are one unit wide, once, or again and again.</summary>
    internal ImagePaint PaintOf(WebImageFrame frame, bool isTile, ImageSampling sampling)
    {
        (long, bool, ImageSampling) key = (frame.Version, isTile, sampling);
        if (_paints.TryGetValue(key, out ImagePaint? paint))
            return paint;
        using PixelBuffer pixels = PixelsOf(frame);
        TileMode mode = isTile ? TileMode.Repeat : TileMode.None;
        return _paints[key] = new ImagePaint(pixels, mode, mode, sampling);
    }

    internal static PixelBuffer PixelsOf(WebImageFrame frame) =>
        PixelBuffer.Wrap(MemoryMarshal.AsMemory(frame.Pixels), frame.Width, frame.Height, SvgDocument.PixelFormat, frame.Stride);
}

/// <summary>Draws on a picture.</summary>
internal sealed class CanvasSurface(Canvas canvas, CancellationToken cancellationToken) : PageSurface
{
    internal override void Save() => canvas.Save();

    internal override void Restore() => canvas.Restore();

    internal override void Transform(Matrix3x2D matrix) => canvas.Transform(matrix);

    internal override void Clip(GraphicsPath path, FillRule rule) => canvas.Clip(path, rule);

    internal override void Fill(GraphicsPath path, Paint paint, FillRule rule) => canvas.Fill(path, paint, rule);

    internal override void Stroke(GraphicsPath path, Stroke stroke, Paint paint) => canvas.Stroke(path, stroke, paint);

    internal override void DrawImage(WebImageFrame frame, string? location, RectD place, ImageSampling sampling) =>
        canvas.Fill(
            GraphicsPath.Rectangle(place),
            PaintOf(frame, isTile: false, sampling)
                .WithMatrix(new Matrix3x2D(place.Width / frame.Width, 0, 0, place.Height / frame.Height, place.X, place.Y))
        );

    internal override void DrawText(string text, ShapedTextMeasurer.PlacedRun run, PointD origin, Paint? paint)
    {
        if (paint is not null)
            run.Font.Painter.Draw(canvas, run.Run, origin with { X = origin.X + run.X }, run.Size, paint, cancellationToken);
    }

    internal override void BeginGroup(double opacity, PaintBlend blend)
    {
        canvas.Save();
        canvas.Opacity = opacity;
        canvas.Blend = blend;
        canvas.BeginGroup();
    }

    internal override void EndGroup()
    {
        canvas.EndGroup();
        canvas.Restore();
    }
}

/// <summary>Draws on a page of a PDF file. Text stays text, and a JPEG file keeps its bytes.</summary>
/// <param name="page">The page.</param>
/// <param name="pictures">The pictures the file holds already.</param>
/// <param name="cancellationToken">Stops the drawing of colour glyphs.</param>
internal sealed class PdfSurface(PdfPageWriter page, PdfPictures pictures, CancellationToken cancellationToken) : PageSurface
{
    // Colour glyphs become pictures of this many pixels to an em.
    private const int GlyphPixels = 160;
    private const int MostGlyphPixels = 4096;

    // How much of a line of hidden text is over the baseline.
    private const double Ascent = 0.8;

    internal override void Save() => page.Save();

    internal override void Restore() => page.Restore();

    internal override void Transform(Matrix3x2D matrix) => page.Transform(matrix);

    internal override void Clip(GraphicsPath path, FillRule rule) => page.Clip(path, rule);

    internal override void Fill(GraphicsPath path, Paint paint, FillRule rule) => page.Fill(path, paint, rule);

    internal override void Stroke(GraphicsPath path, Stroke stroke, Paint paint) => page.Stroke(path, stroke, paint);

    internal override void DrawImage(WebImageFrame frame, string? location, RectD place, ImageSampling sampling) =>
        page.DrawPicture(pictures.PictureOf(frame, location), place);

    internal override bool HasFile(string location) => pictures.JpegAt(location) is not null;

    internal override void DrawFile(string location, RectD place) => page.DrawPicture(pictures.JpegAt(location)!, place);

    internal override void DrawText(string text, ShapedTextMeasurer.PlacedRun run, PointD origin, Paint? paint)
    {
        var start = origin with { X = origin.X + run.X };
        if (paint is null)
        {
            Hide(text, run, start);
            return;
        }

        if (HasPictures(run) || run.Run.Font.Face.Format == FontFormat.NoOutlines)
        {
            DrawColorGlyphs(text, run, start, paint);
            return;
        }

        GlyphStyle style = run.Font.Style;
        if (style is { Slant: 0, Embolden: 0 })
        {
            page.DrawText(text, run.Run, start, run.Size, paint);
            return;
        }

        // A slant leans over from the baseline, and a pen around the letters makes them bold.
        page.Save();
        page.Transform(new Matrix3x2D(1, -style.Slant, 0, 1, start.X, start.Y));
        page.DrawText(text, run.Run, default, run.Size, paint);
        if (style.Embolden > 0)
            page.Stroke(OutlineOf(run), new Stroke(style.Embolden * run.Size) { Join = LineJoin.Round }, paint);
        page.Restore();
    }

    internal override void BeginGroup(double opacity, PaintBlend blend)
    {
        page.Save();
        page.Opacity = opacity;
        page.Blend = blend;
        page.BeginGroup();
    }

    internal override void EndGroup()
    {
        page.EndGroup();
        page.Restore();
    }

    private static bool HasPictures(ShapedTextMeasurer.PlacedRun run)
    {
        foreach (ShapedGlyph glyph in run.Run.Glyphs.Span)
            if (run.Font.Painter.IsPicture(glyph.GlyphId))
                return true;
        return false;
    }

    private GraphicsPath OutlineOf(ShapedTextMeasurer.PlacedRun run)
    {
        var path = new PathBuilder();
        double scale = run.Size / run.Font.UnitsPerEm,
            x = 0;
        foreach (ShapedGlyph glyph in run.Run.Glyphs.Span)
        {
            path.AddPath(
                run.Font.Plain.GetOutline(glyph.GlyphId, cancellationToken),
                new Matrix3x2D(run.Size, 0, 0, run.Size, x + glyph.XOffset * scale, -glyph.YOffset * scale)
            );
            x += glyph.XAdvance * scale;
        }

        return path.ToPath();
    }

    // The letters are seen in the picture and found in hidden text.
    private void DrawColorGlyphs(string text, ShapedTextMeasurer.PlacedRun run, PointD start, Paint paint)
    {
        double width = WidthOf(run) + run.Size,
            height = 2 * run.Size,
            scale = Math.Min(GlyphPixels / (double)run.Size, MostGlyphPixels / width);
        var place = new RectD(start.X - run.Size / 2, start.Y - 1.4 * run.Size, width, height);
        using PixelBuffer pixels = PixelBuffer.Allocate(
            Math.Max(1, (int)Math.Ceiling(width * scale)),
            Math.Max(1, (int)Math.Ceiling(height * scale)),
            SvgDocument.PixelFormat
        );
        var canvas = new Canvas(pixels, cancellationToken: cancellationToken);
        canvas.Transform(new Matrix3x2D(pixels.Width / width, 0, 0, pixels.Height / height, 0, 0));
        run.Font.Painter.Draw(
            canvas,
            run.Run,
            new PointD(start.X - place.X, start.Y - place.Y),
            run.Size,
            paint,
            cancellationToken
        );
        page.DrawPicture(pictures.Add(pixels), place);
        Hide(text, run, start);
    }

    private void Hide(string text, ShapedTextMeasurer.PlacedRun run, PointD start)
    {
        if (run.Run.Font.Face.Format != FontFormat.NoOutlines)
        {
            page.DrawText(text, run.Run, start, run.Size, paint: null);
            return;
        }

        // A font of pictures alone cannot be in the file.
        double width = WidthOf(run);
        if (width > 0 && run.Size > 0 && run.Run.Length > 0)
            page.AddHiddenText(
                text.Substring(run.Run.Start, run.Run.Length),
                new RectD(start.X, start.Y - run.Size * Ascent, width, run.Size)
            );
    }

    private static double WidthOf(ShapedTextMeasurer.PlacedRun run)
    {
        double advance = 0;
        foreach (ShapedGlyph glyph in run.Run.Glyphs.Span)
            advance += glyph.XAdvance;
        return advance * run.Size / run.Font.UnitsPerEm;
    }
}

/// <summary>The pictures of a PDF file by where they are from, so that each is in the file once.</summary>
/// <param name="writer">The file's writer.</param>
/// <param name="jpegOf">The bytes at a location when they are a JPEG file that is shown as it is stored; else null.</param>
internal sealed class PdfPictures(PdfWriter writer, Func<string, byte[]?>? jpegOf)
{
    private const int LongAddress = 1024;

    private readonly Dictionary<(string? Location, long Version, int Width, int Height), PdfPicture> _known = [];
    private readonly Dictionary<string, PdfPicture?> _jpegs = new(StringComparer.Ordinal);

    internal PdfPicture PictureOf(WebImageFrame frame, string? location)
    {
        // An address may hold the picture itself.
        if (location is { Length: > LongAddress })
            location = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(location)));
        // A picture that is read again for a later page has another version, and the same pixels.
        (string?, long, int, int) key = (location, location is null ? frame.Version : 0, frame.Width, frame.Height);
        if (_known.TryGetValue(key, out PdfPicture? picture))
            return picture;
        using PixelBuffer pixels = PageSurface.PixelsOf(frame);
        return _known[key] = writer.AddPicture(pixels);
    }

    internal PdfPicture Add(PixelBuffer pixels) => writer.AddPicture(pixels);

    internal PdfPicture? JpegAt(string location)
    {
        if (location.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return null;
        if (_jpegs.TryGetValue(location, out PdfPicture? picture))
            return picture;
        if (jpegOf?.Invoke(location) is { } jpeg)
            try
            {
                picture = writer.AddJpeg(jpeg);
            }
            catch (Exception e) when (e is FileFormatException or ArgumentException) { }

        return _jpegs[location] = picture;
    }
}
