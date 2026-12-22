using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Web;
using Darkraise.Win32UI.Graphics;
using Color = Darkraise.Win32UI.Graphics.Color;
using GradientStop = Darkraise.Layout.Painting.GradientStop;

namespace Darkraise.Win32UI.Controls.Web;

internal sealed partial class DisplayListPainter
{
    // Repeated gradient images past this many in one item are not drawn: no page needs that many draws a frame.
    private const int MaxTiles = 16384;

    private static readonly Color BrokenFrame = new(192, 192, 192);

    // Uploads keyed by frame version, so the backend's cache (by array) sees one array per frame.
    private readonly Dictionary<long, (byte[] Pixels, long LastUsed)> _pixels = [];
    private readonly Dictionary<(long Version, int Across, int Down), (byte[] Pixels, long LastUsed)> _sheets = [];
    private readonly Dictionary<string, (GradientRaster Raster, long LastUsed)> _gradients = new(StringComparer.Ordinal);

    private void PaintImage(IDrawingContext context, ImageItem image, WebImageStore? images)
    {
        if (images is null)
            return;
        switch (images.StateOf(image))
        {
            case WebImageState.Shown when image.IsBackground:
                if (images.FrameOf(image) is { Width: > 0, Height: > 0 } tile)
                    PaintTiles(context, image, tile);
                break;
            case WebImageState.Shown when images.FrameOf(image) is { } frame && frame.Width > 0 && frame.Height > 0:
                byte[] pixels = PixelsOf(frame);
                uint state = context.SaveState();
                DisplayRect clip = Snap(image.Clip);
                context.SetClip(clip.X, clip.Y, clip.Width, clip.Height, aliased: false);
                DisplayRect to = Snap(image.Destination);
                context.DrawImageData(
                    pixels,
                    frame.Width,
                    frame.Height,
                    to.X,
                    to.Y,
                    to.Width,
                    to.Height,
                    image.Interpolation == ImageInterpolation.NearestNeighbor
                        ? BitmapInterpolation.NearestNeighbor
                        : BitmapInterpolation.Linear
                );
                context.RestoreState(state);
                break;
            case WebImageState.Broken when !image.IsBackground:
                PaintBroken(context, image);
                break;
        }
    }

    private byte[] PixelsOf(WebImageFrame frame)
    {
        int row = frame.Width * 4;
        if (
            frame.Stride == row
            && MemoryMarshal.TryGetArray(frame.Pixels, out ArraySegment<byte> segment)
            && segment.Offset == 0
            && segment.Array!.Length == row * frame.Height
        )
            return segment.Array;
        if (_pixels.TryGetValue(frame.Version, out (byte[] Pixels, long LastUsed) held))
        {
            _pixels[frame.Version] = (held.Pixels, _frame);
            return held.Pixels;
        }
        byte[] packed = new byte[row * frame.Height];
        ReadOnlySpan<byte> source = frame.Pixels.Span;
        for (int y = 0; y < frame.Height; y++)
            source.Slice(y * frame.Stride, row).CopyTo(packed.AsSpan(y * row, row));
        _pixels[frame.Version] = (packed, _frame);
        return packed;
    }

    // Chrome's broken image: the broken-image icon at the content box's corner with the alt text after it, or, without
    // alt text, the icon in a 1-px silver frame inside the box, padded by 1 px.
    private void PaintBroken(IDrawingContext context, ImageItem image)
    {
        DisplayRect box = Snap(image.Clip);
        if (box.IsEmpty)
            return;
        uint state = context.SaveState();
        context.SetClip(box.X, box.Y, box.Width, box.Height, aliased: false);
        bool framed = string.IsNullOrEmpty(image.AltText);
        if (framed)
            context.DrawRectangle(box.X, box.Y, box.Width, box.Height, BrokenFrame, 1);
        float x = box.X + (framed ? 2 : 0);
        float y = box.Y + (framed ? 2 : 0);
        context.FillRectangle(x + 1, y + 1, 14, 14, Color.White);
        context.DrawRectangle(x + 1, y + 1, 14, 14, new Color(150, 150, 150), 1);
        context.FillEllipse(x + 9, y + 4, 3, 3, new Color(230, 170, 30));
        using (IPathBuilder hill = context.CreatePath())
        {
            hill.MoveTo(x + 3, y + 13);
            hill.LineTo(x + 7, y + 7);
            hill.LineTo(x + 10, y + 11);
            hill.LineTo(x + 11.5f, y + 9.5f);
            hill.LineTo(x + 13, y + 13);
            hill.CloseFigure();
            context.FillPath(hill, new Color(73, 143, 72));
        }
        if (image.AltText is { Length: > 0 } alt)
        {
            float[] offsets = new float[alt.Length + 1];
            _measurer.MeasureRun(image.AltFont, alt, offsets, out _);
            float[] advances = new float[alt.Length];
            for (int i = 0; i < alt.Length; i++)
                advances[i] = offsets[i + 1] - offsets[i];
            DrawGlyphs(context, alt, image.AltFont, x + 16, image.AltBaseline, advances, ToColor(image.AltColor), []);
        }
        context.RestoreState(state);
    }

    // The part of an area that can show.
    private DisplayRect Seen(DisplayRect area)
    {
        if (!_culling)
            return area;
        float left = Math.Max(area.X, _cull.X);
        float top = Math.Max(area.Y, _cull.Y);
        return new DisplayRect(
            left,
            top,
            Math.Max(0, Math.Min(area.Right, _cull.Right) - left),
            Math.Max(0, Math.Min(area.Bottom, _cull.Bottom) - top)
        );
    }

    // A background layer's images, each on whole device pixels. A small image that repeats is drawn as a sheet of copies, so
    // that a pattern of a few pixels covers a page in few draws.
    private void PaintTiles(IDrawingContext context, ImageItem image, WebImageFrame frame)
    {
        DisplayRect tile = image.Destination;
        float left = Snap(tile.X);
        float top = Snap(tile.Y);
        float width = image.RepeatX ? Math.Max(1 / _scale, Snap(tile.Width)) : Snap(tile.Right) - left;
        float height = image.RepeatY ? Math.Max(1 / _scale, Snap(tile.Height)) : Snap(tile.Bottom) - top;
        if (!(width > 0) || !(height > 0))
            return;
        int across = image.RepeatX && image.SpacingX <= 0 ? Copies(frame.Width) : 1;
        int down = image.RepeatY && image.SpacingY <= 0 ? Copies(frame.Height) : 1;
        byte[] pixels = across * down > 1 ? SheetOf(frame, across, down) : PixelsOf(frame);
        width *= across;
        height *= down;
        BitmapInterpolation interpolation =
            image.Interpolation == ImageInterpolation.NearestNeighbor
                ? BitmapInterpolation.NearestNeighbor
                : BitmapInterpolation.Linear;
        uint state = context.SaveState();
        ClipTo(context, Snap(image.Clip), image.ClipRadii);
        DisplayRect area = Seen(image.Clip);
        int visited = 0;
        foreach (float x in Steps(left, width, image.SpacingX, image.RepeatX, area.X, area.Right))
        foreach (float y in Steps(top, height, image.SpacingY, image.RepeatY, area.Y, area.Bottom))
        {
            if (++visited > MaxTiles)
                goto Done;
            if (Visible(new DisplayRect(x, y, width, height)))
                context.DrawImageData(pixels, frame.Width * across, frame.Height * down, x, y, width, height, interpolation);
        }
        Done:
        context.RestoreState(state);
    }

    private const int SheetSide = 256;

    private static int Copies(int side) => Math.Max(1, SheetSide / side);

    private byte[] SheetOf(WebImageFrame frame, int across, int down)
    {
        (long, int, int) key = (frame.Version, across, down);
        if (_sheets.TryGetValue(key, out (byte[] Pixels, long LastUsed) held))
        {
            _sheets[key] = (held.Pixels, _frame);
            return held.Pixels;
        }
        int row = frame.Width * 4;
        byte[] sheet = new byte[row * across * frame.Height * down];
        ReadOnlySpan<byte> source = frame.Pixels.Span;
        for (int y = 0; y < frame.Height * down; y++)
        for (int copy = 0; copy < across; copy++)
            source.Slice(y % frame.Height * frame.Stride, row).CopyTo(sheet.AsSpan((y * across + copy) * row, row));
        _sheets[key] = (sheet, _frame);
        return sheet;
    }

    // A gradient layer: each image of it inside the item's area, rasterized in core at the drawn device size (a linear
    // gradient as a strip along its line, stretched across the image) and drawn through the context.
    private void PaintGradient(IDrawingContext context, GradientItem item)
    {
        DisplayRect tile = item.Tile;
        DisplayGradient gradient = item.Gradient;
        if (tile.IsEmpty || item.Bounds.IsEmpty)
            return;
        bool linear = gradient.Kind == GradientKind.Linear;
        float dx = gradient.EndX - gradient.StartX;
        float dy = gradient.EndY - gradient.StartY;
        float line = MathF.Sqrt(dx * dx + dy * dy);
        if (linear && !(line > 0.001f))
        {
            Fill(context, Snap(item.Bounds), item.Radii, ToColor(gradient.ColorAt(1)));
            return;
        }
        int width = linear ? Pixels(line) : Pixels(tile.Width);
        int height = linear ? 1 : Pixels(tile.Height);
        GradientRaster raster = RasterOf(gradient, width, height);
        uint state = context.SaveState();
        ClipTo(context, Snap(item.Bounds), item.Radii);
        float diagonal = MathF.Sqrt(tile.Width * tile.Width + tile.Height * tile.Height);
        Matrix3x2 along = Matrix3x2.CreateRotation(MathF.Atan2(dy, dx));
        // Only the images that can reach the visible area are enumerated, and the count stops both loops, so a tiny tile
        // over a huge box costs at most MaxTiles draws and checks.
        DisplayRect area = Seen(item.Bounds);
        int visited = 0;
        foreach (float tx in Steps(tile.X, tile.Width, item.SpacingX, item.RepeatX, area.X, area.Right))
        foreach (float ty in Steps(tile.Y, tile.Height, item.SpacingY, item.RepeatY, area.Y, area.Bottom))
        {
            if (++visited > MaxTiles)
                goto Done;
            var at = new DisplayRect(tx, ty, tile.Width, tile.Height);
            if (!Visible(at))
                continue;
            if (!linear)
            {
                context.DrawImageData(
                    raster.Pixels,
                    raster.Width,
                    raster.Height,
                    tx,
                    ty,
                    tile.Width,
                    tile.Height,
                    BitmapInterpolation.Linear
                );
                continue;
            }
            uint tileState = context.SaveState();
            context.SetClip(tx, ty, tile.Width, tile.Height, aliased: false);
            context.MultiplyTransform(along * Matrix3x2.CreateTranslation(tx + gradient.StartX, ty + gradient.StartY));
            context.DrawImageData(raster.Pixels, raster.Width, 1, 0, -diagonal, line, 2 * diagonal, BitmapInterpolation.Linear);
            context.RestoreState(tileState);
        }
        Done:
        context.RestoreState(state);
    }

    // Direct3D 11's largest texture, Direct2D's limit on hardware: a longer bitmap is refused and nothing is drawn.
    private const int MaxBitmapSide = 16384;

    private int Pixels(float cssLength) => Math.Max(1, (int)MathF.Ceiling(Math.Min(cssLength * _scale, MaxBitmapSide)));

    // Where each image of a layer starts on one axis: once, or repeated across [from, to) with the spacing between.
    private static IEnumerable<float> Steps(float start, float size, float spacing, bool repeat, float from, float to)
    {
        float step = size + Math.Max(0, spacing);
        if (!repeat || !(step > 0))
        {
            yield return start;
            yield break;
        }
        float first = start - MathF.Ceiling((start - from) / step) * step;
        for (int i = 0; i <= MaxTiles && first + i * step < to; i++)
            yield return first + i * step;
    }

    private GradientRaster RasterOf(DisplayGradient gradient, int width, int height)
    {
        string key = KeyOf(gradient, width, height);
        if (_gradients.TryGetValue(key, out (GradientRaster Raster, long LastUsed) held))
        {
            _gradients[key] = (held.Raster, _frame);
            return held.Raster;
        }
        GradientRaster raster =
            gradient.Kind == GradientKind.Linear
                ? GradientRasterizer.RasterizeStrip(gradient, width)
                : GradientRasterizer.Rasterize(gradient, width, height);
        _gradients[key] = (raster, _frame);
        return raster;
    }

    private static string KeyOf(DisplayGradient g, int width, int height)
    {
        var key = new StringBuilder();
        IFormatProvider invariant = CultureInfo.InvariantCulture;
        key.Append(invariant, $"{g.Kind}|{g.IsRepeating}|{width}x{height}|{g.Width}|{g.Height}|{g.StartX}|{g.StartY}|");
        key.Append(invariant, $"{g.EndX}|{g.EndY}|{g.CenterX}|{g.CenterY}|{g.RadiusX}|{g.RadiusY}|{g.StartAngle}");
        foreach (GradientStop stop in g.Stops)
            key.Append(invariant, $"|{stop.Offset}:{stop.Color.R},{stop.Color.G},{stop.Color.B},{stop.Color.A}");
        return key.ToString();
    }
}
