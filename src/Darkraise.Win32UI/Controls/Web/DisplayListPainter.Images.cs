using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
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
    // Repeated images past this many in one item are not drawn: no page needs that many draws a frame.
    private const int MaxTiles = 16384;

    private static readonly Color BrokenFrame = new(192, 192, 192);

    // Uploads keyed by frame version, so the backend's cache (by array) sees one array per frame.
    private readonly Dictionary<long, (byte[] Pixels, long LastUsed)> _pixels = [];
    private readonly Dictionary<(long Version, int Across, int Down), (byte[] Pixels, long LastUsed)> _sheets = [];
    private readonly Dictionary<string, (GradientRaster Raster, long LastUsed)> _gradients = new(StringComparer.Ordinal);

    // The version of the frame each array was last drawn with, and the context that drew it. The image store rents its
    // arrays, so a later picture can lie in an array whose earlier one the backend still holds.
    private readonly ConditionalWeakTable<byte[], StrongBox<long>> _drawn = [];
    private readonly WeakReference<IDrawingContext?> _context = new(null);

    private void ForgetOtherContext(IDrawingContext context)
    {
        if (_context.TryGetTarget(out IDrawingContext? last) && ReferenceEquals(last, context))
            return;
        _drawn.Clear();
        _context.SetTarget(context);
    }

    private void DrawFrame(IDrawingContext context, WebImageFrame frame, DisplayRect to, BitmapInterpolation interpolation)
    {
        if (frame.Width > MaxBitmapSide || frame.Height > MaxBitmapSide)
        {
            DrawInPieces(context, frame, to, interpolation);
            return;
        }
        byte[] pixels = PixelsOf(frame);
        if (!_drawn.TryGetValue(pixels, out StrongBox<long>? version) || version.Value != frame.Version)
        {
            context.RefreshImageData(pixels, frame.Width, frame.Height, 0, 0, frame.Width, frame.Height);
            _drawn.AddOrUpdate(pixels, new StrongBox<long>(frame.Version));
        }
        context.DrawImageData(pixels, frame.Width, frame.Height, to.X, to.Y, to.Width, to.Height, interpolation);
    }

    // How long a device pixel is along each axis, the open groups' own scale counted.
    private (float X, float Y) DevicePixel =>
        (
            1 / (_scale * new Vector2(_transform.M11, _transform.M12).Length()),
            1 / (_scale * new Vector2(_transform.M21, _transform.M22).Length())
        );

    private const int PieceSide = 4096;

    private readonly Dictionary<(long Version, int X, int Y), (byte[] Pixels, long LastUsed)> _pieces = [];

    // A picture longer than a bitmap may be, in pieces that meet on device pixels. In a group that is scaled, or moved by a
    // fraction, they meet inside pixels: an aliased clip gives each of these to one piece, and a sixteenth of a pixel beyond
    // the edge keeps rounding from giving one to neither. In a turned group each piece reaches a pixel into the next.
    private void DrawInPieces(IDrawingContext context, WebImageFrame frame, DisplayRect to, BitmapInterpolation interpolation)
    {
        float across = to.Width / frame.Width;
        float down = to.Height / frame.Height;
        (float pixelX, float pixelY) = DevicePixel;
        int aroundX = PixelsAround(across / pixelX);
        int aroundY = PixelsAround(down / pixelY);
        bool turned = IsTurned;
        bool whole = KeepsPixels;
        float beyond =
            turned ? 1
            : whole ? 0
            : 1 / 16f;
        float Edge(float at) => whole ? Snap(at) : at;
        for (int top = 0; top < frame.Height; top += PieceSide)
        for (int left = 0; left < frame.Width; left += PieceSide)
        {
            int right = Math.Min(frame.Width, left + PieceSide);
            int bottom = Math.Min(frame.Height, top + PieceSide);
            float startX = Edge(to.X + left * across);
            float startY = Edge(to.Y + top * down);
            float endX = Edge(to.X + right * across);
            float endY = Edge(to.Y + bottom * down);
            var shown = new DisplayRect(startX, startY, endX - startX, endY - startY);
            if (shown.IsEmpty || !Visible(shown))
                continue;
            // No clip cuts the picture's own edges, which its bitmaps draw smooth.
            startX -= left > 0 ? 0 : 2 * pixelX;
            startY -= top > 0 ? 0 : 2 * pixelY;
            endX += (right < frame.Width ? beyond : 2) * pixelX;
            endY += (bottom < frame.Height ? beyond : 2) * pixelY;
            int x = Math.Max(0, left - aroundX);
            int y = Math.Max(0, top - aroundY);
            int width = Math.Min(frame.Width, right + aroundX) - x;
            int height = Math.Min(frame.Height, bottom + aroundY) - y;
            uint state = context.SaveState();
            if (turned)
                ClipTo(context, new DisplayRect(startX, startY, endX - startX, endY - startY), default);
            else
                context.SetClip(startX, startY, endX - startX, endY - startY, aliased: true);
            context.DrawImageData(
                PieceOf(frame, (frame.Version, left - aroundX, top - aroundY), x, y, width, height),
                width,
                height,
                to.X + x * across,
                to.Y + y * down,
                width * across,
                height * down,
                interpolation
            );
            context.RestoreState(state);
        }
    }

    // The pixels a piece holds past its edges: smoothing reads them, and the smooth edge of the piece's own bitmap has to lie
    // outside its clip, which can stand a device pixel from where the piece ends.
    private static int PixelsAround(float scale) => Math.Max(2, (int)MathF.Ceiling(Math.Min(1.5f / scale, 256) + 0.49f));

    // The key tells pieces of one place apart that hold more or fewer pixels around it.
    private byte[] PieceOf(WebImageFrame frame, (long, int, int) key, int x, int y, int width, int height)
    {
        byte[] pixels = _pieces.TryGetValue(key, out (byte[] Pixels, long LastUsed) held)
            ? held.Pixels
            : Packed(frame, x, y, width, height);
        _pieces[key] = (pixels, _frame);
        return pixels;
    }

    private static byte[] Packed(WebImageFrame frame, int x, int y, int width, int height)
    {
        byte[] packed = new byte[width * height * 4];
        ReadOnlySpan<byte> source = frame.Pixels.Span;
        for (int row = 0; row < height; row++)
            source.Slice((y + row) * frame.Stride + x * 4, width * 4).CopyTo(packed.AsSpan(row * width * 4));
        return packed;
    }

    private static BitmapInterpolation SamplingOf(ImageItem image) =>
        image.Interpolation == ImageInterpolation.NearestNeighbor
            ? BitmapInterpolation.NearestNeighbor
            : BitmapInterpolation.Linear;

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
                uint state = context.SaveState();
                ClipTo(context, Snap(image.Clip), image.ClipRadii);
                DrawFrame(context, frame, Snap(image.Destination), SamplingOf(image));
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
        byte[] packed = Packed(frame, 0, 0, frame.Width, frame.Height);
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
        ClipTo(context, box, default);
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

    // The part of an area that can show: in a transformed group the part within the box around what the group shows of the
    // page, with a device pixel more on each side for what snapping moves.
    private DisplayRect Seen(DisplayRect area)
    {
        DisplayRect shown = _cull;
        if (!_culling)
        {
            if (!Matrix3x2.Invert(_transform, out Matrix3x2 back))
                return area;
            float pixel = 1 / _scale;
            shown = Grown(BoundsUnder(back, Grown(_cull, pixel)), pixel);
        }
        float left = Math.Max(area.X, shown.X);
        float top = Math.Max(area.Y, shown.Y);
        return new DisplayRect(
            left,
            top,
            Math.Max(0, Math.Min(area.Right, shown.Right) - left),
            Math.Max(0, Math.Min(area.Bottom, shown.Bottom) - top)
        );
    }

    // A background layer's images. Where more than one shows, a small one that repeats is drawn as a sheet of copies, so that a
    // pattern of a few pixels covers a page in few draws, unless the sheet would be longer than a bitmap may be. One that
    // covers its box alone ends in its own colours and not in those of a copy beside it.
    private void PaintTiles(IDrawingContext context, ImageItem image, WebImageFrame frame)
    {
        DisplayRect first = PlaceOfFirst(image.Destination);
        DisplayRect box = Snap(image.Clip);
        if (first.IsEmpty || box.IsEmpty)
            return;
        bool joinsX = image.RepeatX && image.SpacingX <= 0;
        bool joinsY = image.RepeatY && image.SpacingY <= 0;
        (int across, int down) = (1, 1);
        if (Images().Skip(1).Any())
        {
            (across, down) = KeepsPixels
                ? (joinsX ? Copies(frame.Width) : 1, joinsY ? Copies(frame.Height) : 1)
                : CopiesOver(box, first, frame.Width, frame.Height, joinsX, joinsY);
            if (frame.Width * across > MaxBitmapSide || frame.Height * down > MaxBitmapSide)
                (across, down) = (1, 1);
        }
        first = SheetFrom(box, first, across, down);
        byte[]? sheet = across * down > 1 ? SheetOf(frame, across, down) : null;
        BitmapInterpolation interpolation = SamplingOf(image);
        uint state = context.SaveState();
        ClipTo(context, box, image.ClipRadii);
        foreach (DisplayRect at in Images())
            if (sheet is null)
                DrawFrame(context, frame, at, interpolation);
            else
                context.DrawImageData(
                    sheet,
                    frame.Width * across,
                    frame.Height * down,
                    at.X,
                    at.Y,
                    at.Width,
                    at.Height,
                    interpolation
                );
        context.RestoreState(state);

        IEnumerable<DisplayRect> Images() => Repeated(first, box, image.RepeatX, image.RepeatY, image.SpacingX, image.SpacingY);
    }

    // Where the images of a layer that can show in a box are drawn: the first one, and those that repeat it.
    private IEnumerable<DisplayRect> Repeated(
        DisplayRect first,
        DisplayRect box,
        bool repeatX,
        bool repeatY,
        float spacingX,
        float spacingY
    )
    {
        DisplayRect area = Seen(box);
        // An image that ends where the area starts, but for what rounding adds, does not reach it.
        float slack = 0.25f / _scale;
        // Only the images that can reach the visible area are enumerated, and the count stops both loops, so a tiny tile
        // over a huge box costs at most MaxTiles draws and checks.
        int visited = 0;
        foreach ((float left, float right) in Steps(first.X, first.Width, spacingX, repeatX, area.X, area.Right))
        foreach ((float top, float bottom) in Steps(first.Y, first.Height, spacingY, repeatY, area.Y, area.Bottom))
        {
            if (++visited > MaxTiles)
                yield break;
            var at = new DisplayRect(left, top, right - left, bottom - top);
            if (
                !at.IsEmpty
                && left < area.Right - slack
                && right > area.X + slack
                && top < area.Bottom - slack
                && bottom > area.Y + slack
                && Visible(at)
            )
                yield return at;
        }
    }

    // In a group that does not keep device pixels the first image still starts on one of the page's, as in Chrome, and the
    // others are exactly as far from it as they say.
    private DisplayRect PlaceOfFirst(DisplayRect tile) => KeepsPixels ? tile : tile with { X = Snap(tile.X), Y = Snap(tile.Y) };

    // Where a layer's images start and end on one axis: the one at `start`, or all that reach [from, to). Neighbours share an
    // edge, on a device pixel where the page's are the screen's, and the distance between them keeps its fraction of a pixel,
    // so that a pattern does not drift.
    private IEnumerable<(float Start, float End)> Steps(float start, float size, float spacing, bool repeat, float from, float to)
    {
        if (!repeat)
        {
            float only = Snap(start);
            yield return (only, Snap(only + size));
            yield break;
        }
        float step = Math.Max(1 / _scale, size) + spacing;
        float first = StartBefore(from, start, step);
        bool snaps = KeepsPixels;
        for (int i = 0; i <= MaxTiles && first + i * step < to; i++)
            yield return (Edge(first + i * step), Edge(first + (i + 1) * step - spacing));

        float Edge(float at) => snaps ? Snap(at) : at;
    }

    // The start of the last image at or before a place, one of them starting at `start`.
    private static float StartBefore(float place, float start, float step) =>
        start - MathF.Ceiling((start - place) / step) * step;

    private const int SheetSide = 256;

    private static int Copies(int side) => Math.Max(1, SheetSide / side);

    private byte[] SheetOf(WebImageFrame frame, int across, int down)
    {
        (long, int, int) key = (frame.Version, across, down);
        byte[] sheet = _sheets.TryGetValue(key, out (byte[] Pixels, long LastUsed) held)
            ? held.Pixels
            : Sheet(frame.Pixels.Span, frame.Stride, frame.Width, frame.Height, across, down);
        _sheets[key] = (sheet, _frame);
        return sheet;
    }

    // Copies of a picture side by side and one below the other.
    private static byte[] Sheet(ReadOnlySpan<byte> source, int stride, int width, int height, int across, int down)
    {
        int row = width * 4;
        byte[] sheet = new byte[row * across * height * down];
        for (int y = 0; y < height * down; y++)
        for (int copy = 0; copy < across; copy++)
            source.Slice(y % height * stride, row).CopyTo(sheet.AsSpan((y * across + copy) * row, row));
        return sheet;
    }

    // A sheet that covers a box is at most this long, and so no larger than the largest raster of a gradient.
    private const int CoverSide = 2048;

    // Images that repeat meet inside device pixels in a group that is scaled, turned or moved by a fraction, and the page would
    // show between their smooth edges. The copies that cover the box in one sheet, as far as they fit, wherever in an image it
    // starts.
    private static (int Across, int Down) CopiesOver(
        DisplayRect box,
        DisplayRect tile,
        int width,
        int height,
        bool joinsX,
        bool joinsY
    )
    {
        int room = (int)(GradientRasterizer.MaxPixels / ((long)width * height));
        int across = joinsX ? Count(box.Width / tile.Width, Math.Min(CoverSide / width, room)) : 1;
        int down = joinsY ? Count(box.Height / tile.Height, Math.Min(CoverSide / height, room / across)) : 1;
        return (across, down);

        static int Count(float images, int fitting) => (int)Math.Clamp(MathF.Ceiling(images) + 1, 1, Math.Max(1, fitting));
    }

    // Where the first sheet of copies lies: it starts with the image at the box's edge, or as many as it holds could miss some.
    private static DisplayRect SheetFrom(DisplayRect box, DisplayRect tile, int across, int down) =>
        new(
            across > 1 ? StartBefore(box.X, tile.X, tile.Width) : tile.X,
            down > 1 ? StartBefore(box.Y, tile.Y, tile.Height) : tile.Y,
            tile.Width * across,
            tile.Height * down
        );

    // A gradient layer, rasterized in core at the device size it is drawn at. A linear gradient is a strip along its line,
    // stretched across each image and cut to it. In a turned group every cut would be a geometry layer, so images that repeat
    // there come as a sheet, as those of the other gradients do where they meet inside device pixels.
    private void PaintGradient(IDrawingContext context, GradientItem item)
    {
        DisplayRect tile = PlaceOfFirst(item.Tile);
        DisplayRect box = Snap(item.Bounds);
        if (tile.IsEmpty || box.IsEmpty)
            return;
        DisplayGradient gradient = item.Gradient;
        bool strip = gradient.Kind == GradientKind.Linear;
        float dx = gradient.EndX - gradient.StartX;
        float dy = gradient.EndY - gradient.StartY;
        float line = MathF.Sqrt(dx * dx + dy * dy);
        if (strip && !(line > 0.001f))
        {
            Fill(context, box, item.Radii, ToColor(gradient.ColorAt(1)));
            return;
        }
        bool joinsX = item.RepeatX && item.SpacingX <= 0;
        bool joinsY = item.RepeatY && item.SpacingY <= 0;
        DisplayRect first = tile;
        bool meetsInPixels = !KeepsPixels && Images().Skip(1).Any();
        bool cutsHard = meetsInPixels && strip && !IsTurned;
        GradientRaster raster;
        // How much longer than its line a strip is at each end: its own smooth edges have to lie outside a hard cut.
        float around = 0;
        if (strip && (cutsHard || !meetsInPixels))
        {
            // As fine as the open groups show it, so that a hard stop stays one.
            int length = Pixels(line * Vector2.TransformNormal(new Vector2(dx, dy) / line, _transform).Length());
            (float pixelX, float pixelY) = DevicePixel;
            float texels = MathF.Ceiling(2 * Math.Max(pixelX, pixelY) * length / line);
            int extra = cutsHard ? (int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(texels, 1, 256)) : 0;
            raster = RasterOf(gradient, length, 0, extra: extra);
            around = extra * line / length;
        }
        else
        {
            strip = false;
            int width = Pixels(tile.Width);
            int height = Pixels(tile.Height);
            (int across, int down) = meetsInPixels ? CopiesOver(box, tile, width, height, joinsX, joinsY) : (1, 1);
            first = SheetFrom(box, tile, across, down);
            raster = RasterOf(gradient, width, height, across, down);
        }
        uint state = context.SaveState();
        ClipTo(context, box, item.Radii);
        float diagonal = MathF.Sqrt(tile.Width * tile.Width + tile.Height * tile.Height);
        Matrix3x2 along =
            Matrix3x2.CreateRotation(MathF.Atan2(dy, dx)) * Matrix3x2.CreateTranslation(gradient.StartX, gradient.StartY);
        foreach (DisplayRect at in Images())
        {
            // A single image that ends inside a pixel covers it in part, as in Chrome.
            DisplayRect shown = at with
            {
                Width = item.RepeatX ? at.Width : Math.Min(at.Width, tile.Width),
                Height = item.RepeatY ? at.Height : Math.Min(at.Height, tile.Height),
            };
            if (!strip)
            {
                context.DrawImageData(
                    raster.Pixels,
                    raster.Width,
                    raster.Height,
                    shown.X,
                    shown.Y,
                    shown.Width,
                    shown.Height,
                    BitmapInterpolation.Linear
                );
                continue;
            }
            uint tileState = context.SaveState();
            if (cutsHard)
                ClipToImage(context, shown, box, joinsX, joinsY);
            else
                ClipTo(context, shown, default);
            context.MultiplyTransform(
                along
                    * Matrix3x2.CreateScale(at.Width / tile.Width, at.Height / tile.Height)
                    * Matrix3x2.CreateTranslation(at.X, at.Y)
            );
            context.DrawImageData(
                raster.Pixels,
                raster.Width,
                1,
                -around,
                -diagonal,
                line + 2 * around,
                2 * diagonal,
                BitmapInterpolation.Linear
            );
            context.RestoreState(tileState);
        }
        context.RestoreState(state);

        IEnumerable<DisplayRect> Images() => Repeated(first, box, item.RepeatX, item.RepeatY, item.SpacingX, item.SpacingY);
    }

    // Cuts out one of the images that meet inside device pixels. A hard clip gives each of these to one image, and a sixteenth
    // of a pixel beyond the edge keeps rounding from giving one to neither. An edge that joins no other image stays smooth, and
    // the box's own clip draws its edges.
    private void ClipToImage(IDrawingContext context, DisplayRect at, DisplayRect box, bool joinsX, bool joinsY)
    {
        (float pixelX, float pixelY) = DevicePixel;
        var all = new DisplayRect(box.X - 2 * pixelX, box.Y - 2 * pixelY, box.Width + 4 * pixelX, box.Height + 4 * pixelY);
        float left = at.X > box.X + pixelX / 4 ? at.X : all.X;
        float right = at.Right < box.Right - pixelX / 4 ? at.Right : all.Right;
        float top = at.Y > box.Y + pixelY / 4 ? at.Y : all.Y;
        float bottom = at.Bottom < box.Bottom - pixelY / 4 ? at.Bottom : all.Bottom;
        if (!joinsX || !joinsY)
            Clip(joinsX ? all.X : left, joinsY ? all.Y : top, joinsX ? all.Right : right, joinsY ? all.Bottom : bottom, false);
        Clip(
            joinsX ? left : all.X,
            joinsY ? top : all.Y,
            joinsX ? right + pixelX / 16 : all.Right,
            joinsY ? bottom + pixelY / 16 : all.Bottom,
            true
        );

        void Clip(float x, float y, float x2, float y2, bool isHard) => context.SetClip(x, y, x2 - x, y2 - y, aliased: isHard);
    }

    // Direct3D 11's largest texture, Direct2D's limit on hardware: a longer bitmap is refused and nothing is drawn.
    private const int MaxBitmapSide = 16384;

    // What rounding leaves above a whole number of pixels takes no further one.
    private int Pixels(float cssLength) =>
        Math.Max(1, (int)MathF.Ceiling(Math.Min(cssLength * _scale, MaxBitmapSide) - 1 / 128f));

    // A linear gradient's strip has the height 0, which tells it from an image one pixel high, and pixels more of its end
    // colours at each end.
    private GradientRaster RasterOf(DisplayGradient gradient, int width, int height, int across = 1, int down = 1, int extra = 0)
    {
        string key = KeyOf(gradient, width, height, across, down, extra);
        if (_gradients.TryGetValue(key, out (GradientRaster Raster, long LastUsed) held))
        {
            _gradients[key] = (held.Raster, _frame);
            return held.Raster;
        }
        GradientRaster raster =
            height == 0
                ? GradientRasterizer.RasterizeStrip(gradient, width)
                : GradientRasterizer.Rasterize(gradient, width, height);
        if (across * down > 1)
            raster = new GradientRaster(
                raster.Width * across,
                raster.Height * down,
                Sheet(raster.Pixels, raster.Width * 4, raster.Width, raster.Height, across, down)
            );
        if (extra > 0)
            raster = Longer(raster, extra);
        _gradients[key] = (raster, _frame);
        return raster;
    }

    private static GradientRaster Longer(GradientRaster strip, int extra)
    {
        var texels = new int[strip.Width + 2 * extra];
        MemoryMarshal.Cast<byte, int>(strip.Pixels).CopyTo(texels.AsSpan(extra));
        texels.AsSpan(0, extra).Fill(texels[extra]);
        texels.AsSpan(extra + strip.Width).Fill(texels[extra + strip.Width - 1]);
        return new GradientRaster(texels.Length, 1, MemoryMarshal.AsBytes(texels.AsSpan()).ToArray());
    }

    private static string KeyOf(DisplayGradient g, int width, int height, int across, int down, int extra)
    {
        var key = new StringBuilder();
        IFormatProvider invariant = CultureInfo.InvariantCulture;
        key.Append(invariant, $"{g.Kind}|{g.IsRepeating}|{width}x{height}|{across}x{down}+{extra}|");
        key.Append(invariant, $"{g.Width}|{g.Height}|{g.StartX}|{g.StartY}|");
        key.Append(invariant, $"{g.EndX}|{g.EndY}|{g.CenterX}|{g.CenterY}|{g.RadiusX}|{g.RadiusY}|{g.StartAngle}");
        foreach (GradientStop stop in g.Stops)
            key.Append(invariant, $"|{stop.Offset}:{stop.Color.R},{stop.Color.G},{stop.Color.B},{stop.Color.A}");
        return key.ToString();
    }
}
