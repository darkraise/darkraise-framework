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

    // Keyed by a picture's version or a gradient's raster.
    private readonly Dictionary<(object Source, SheetPart Part), (byte[] Pixels, long LastUsed)> _sheets = [];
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
    private (float X, float Y) DevicePixel
    {
        get
        {
            (float x, float y) = GroupScale;
            return (1 / (_scale * x), 1 / (_scale * y));
        }
    }

    // How many times larger the open groups show each axis.
    private (float X, float Y) GroupScale =>
        (new Vector2(_transform.M11, _transform.M12).Length(), new Vector2(_transform.M21, _transform.M22).Length());

    // How many times finer than the page a raster is made for a group that magnifies it, as WebImageStore counts it for
    // pictures: a power of two, so that an animated scale asks for another one only where it passes the next.
    private static float Finer(float scale) =>
        scale > 1 ? MathF.Pow(2, MathF.Ceiling(MathF.Log2(Math.Min(scale, MaxBitmapSide)) - 0.01f)) : 1;

    private const int PieceSide = 4096;

    private readonly Dictionary<(long Version, int X, int Y), (byte[] Pixels, long LastUsed)> _pieces = [];

    // A picture longer than a bitmap may be, in pieces that hard clips cut where whole device pixels meet. In a turned group each
    // piece reaches a pixel into the next.
    private void DrawInPieces(IDrawingContext context, WebImageFrame frame, DisplayRect to, BitmapInterpolation interpolation)
    {
        float across = to.Width / frame.Width;
        float down = to.Height / frame.Height;
        (float pixelX, float pixelY) = DevicePixel;
        int aroundX = PixelsAround(across / pixelX);
        int aroundY = PixelsAround(down / pixelY);
        bool turned = IsTurned;
        float beyond = turned ? 1 : 0;
        for (int top = 0; top < frame.Height; top += PieceSide)
        for (int left = 0; left < frame.Width; left += PieceSide)
        {
            int right = Math.Min(frame.Width, left + PieceSide);
            int bottom = Math.Min(frame.Height, top + PieceSide);
            // No clip cuts the picture's own edges, which its bitmaps draw smooth.
            float startX = left > 0 ? CutX(to.X + left * across) : to.X - 2 * pixelX;
            float startY = top > 0 ? CutY(to.Y + top * down) : to.Y - 2 * pixelY;
            float endX = right < frame.Width ? CutX(to.X + right * across) + beyond * pixelX : to.Right + 2 * pixelX;
            float endY = bottom < frame.Height ? CutY(to.Y + bottom * down) + beyond * pixelY : to.Bottom + 2 * pixelY;
            var shown = new DisplayRect(startX, startY, endX - startX, endY - startY);
            if (shown.IsEmpty || !Visible(shown))
                continue;
            int x = Math.Max(0, left - aroundX);
            int y = Math.Max(0, top - aroundY);
            int width = Math.Min(frame.Width, right + aroundX) - x;
            int height = Math.Min(frame.Height, bottom + aroundY) - y;
            uint state = context.SaveState();
            if (turned)
                ClipTo(context, shown, default);
            else
                context.SetClip(shown.X, shown.Y, shown.Width, shown.Height, aliased: true);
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

        float CutX(float x) => turned ? x : SnapOnScreenX(x);
        float CutY(float y) => turned ? y : SnapOnScreenY(y);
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
                DisplayRect to = Snap(image.Destination);
                DisplayRect clip = Snap(image.Clip);
                ClipTo(context, image.ClipRadii.IsSquare ? Loosened(clip, to) : clip, image.ClipRadii);
                DrawFrame(context, frame, to, SamplingOf(image));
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
            DrawGlyphs(context, alt, image.AltFont, null, x + 16, image.AltBaseline, advances, ToColor(image.AltColor), []);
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

    // A clip without the sides past which nothing is drawn. In a group that scales, turns or moves by a fraction the edge of
    // what is drawn is smooth: a clip that ends there too would take its part of the same pixels once more.
    private DisplayRect Loosened(DisplayRect clip, DisplayRect drawn)
    {
        if (KeepsPixels)
            return clip;
        (float pixelX, float pixelY) = DevicePixel;
        float left = drawn.X < clip.X - pixelX / 64 ? clip.X : clip.X - 2 * pixelX;
        float top = drawn.Y < clip.Y - pixelY / 64 ? clip.Y : clip.Y - 2 * pixelY;
        float right = drawn.Right > clip.Right + pixelX / 64 ? clip.Right : clip.Right + 2 * pixelX;
        float bottom = drawn.Bottom > clip.Bottom + pixelY / 64 ? clip.Bottom : clip.Bottom + 2 * pixelY;
        return new DisplayRect(left, top, right - left, bottom - top);
    }

    // Where the images of a background layer lie: the box they show in, the first one, and how they repeat from it.
    private readonly record struct Tiling(
        DisplayRect Box,
        DisplayRect First,
        bool RepeatX,
        bool RepeatY,
        float SpacingX,
        float SpacingY
    )
    {
        internal bool JoinsX => RepeatX && SpacingX <= 0;

        internal bool JoinsY => RepeatY && SpacingY <= 0;
    }

    // Images that fill their box but for what their size was cut by are left less than 1/16 of a pixel apart by
    // `background-repeat: space`. In Chrome they meet: here each takes its gap, and none leaves its place.
    private Tiling TilingOf(DisplayRect bounds, DisplayRect tile, bool repeatX, bool repeatY, float spacingX, float spacingY)
    {
        float least = 1 / (16 * _scale);
        if (repeatX && spacingX > 0 && spacingX < least)
            (tile, spacingX) = (tile with { Width = tile.Width + spacingX }, 0);
        if (repeatY && spacingY > 0 && spacingY < least)
            (tile, spacingY) = (tile with { Height = tile.Height + spacingY }, 0);
        return new Tiling(Snap(bounds), PlaceOfFirst(tile), repeatX, repeatY, spacingX, spacingY);
    }

    // A background layer's images. Where more than one shows, those that repeat are drawn as a sheet of copies. One that covers
    // its box alone ends in its own colours and not in those of a copy beside it.
    private void PaintTiles(IDrawingContext context, ImageItem image, WebImageFrame frame)
    {
        Tiling tiling = TilingOf(image.Clip, image.Destination, image.RepeatX, image.RepeatY, image.SpacingX, image.SpacingY);
        if (tiling.First.IsEmpty || tiling.Box.IsEmpty)
            return;
        Sheets sheets = ImagesOf(tiling).Skip(1).Any() ? SheetsOver(tiling, frame.Width, frame.Height) : new Sheets(null, tiling);
        SheetPart copies = sheets.Part.GetValueOrDefault();
        byte[]? sheet = sheets.Part is null
            ? null
            : SheetOf(frame.Version, frame.Pixels.Span, frame.Stride, frame.Width, frame.Height, copies);
        // The picture's own pixels are drawn again once nothing moves.
        if (sheet is not null && _pixels.TryGetValue(frame.Version, out (byte[] Pixels, long LastUsed) held))
            _pixels[frame.Version] = (held.Pixels, _frame);
        BitmapInterpolation interpolation = SamplingOf(image);
        uint state = context.SaveState();
        ClipToBox(context, sheets, image.ClipRadii);
        foreach (DisplayRect at in ImagesOf(sheets.Tiling))
        {
            uint own = sheets.IsCut ? context.SaveState() : 0;
            if (sheets.IsCut)
                ClipAtJoins(context, at, sheets.Tiling);
            DisplayRect to = Reaching(at, sheets);
            if (sheet is null)
                DrawFrame(context, frame, to, interpolation);
            else
                context.DrawImageData(sheet, copies.Width, copies.Height, to.X, to.Y, to.Width, to.Height, interpolation);
            if (sheets.IsCut)
                context.RestoreState(own);
        }
        context.RestoreState(state);
    }

    // Clips to the box of a layer drawn as bitmaps.
    private void ClipToBox(IDrawingContext context, Sheets sheets, BoxRadii radii)
    {
        DisplayRect box = sheets.Tiling.Box;
        if (radii.IsSquare && !KeepsPixels)
        {
            DisplayRect? all = null;
            foreach (DisplayRect at in ImagesOf(sheets.Tiling))
            {
                DisplayRect drawn = Reaching(at, sheets);
                all = all is { } others ? Around(others, drawn) : drawn;
            }
            if (all is { } reached)
                box = Loosened(box, reached);
        }
        ClipTo(context, box, radii);

        static DisplayRect Around(DisplayRect a, DisplayRect b)
        {
            float left = Math.Min(a.X, b.X);
            float top = Math.Min(a.Y, b.Y);
            return new DisplayRect(left, top, Math.Max(a.Right, b.Right) - left, Math.Max(a.Bottom, b.Bottom) - top);
        }
    }

    // Where the images of a layer that can show in its box are drawn: the first one, and those that repeat it.
    private IEnumerable<DisplayRect> ImagesOf(Tiling tiling)
    {
        DisplayRect first = tiling.First;
        DisplayRect area = Seen(tiling.Box);
        (float slackX, float slackY) = Slack;
        // Only the images that can reach the visible area are enumerated, and the count stops both loops, so a tiny tile
        // over a huge box costs at most MaxTiles draws and checks.
        int visited = 0;
        foreach ((float left, float right) in Steps(first.X, first.Width, tiling.SpacingX, tiling.RepeatX, area.X, area.Right))
        foreach ((float top, float bottom) in Steps(first.Y, first.Height, tiling.SpacingY, tiling.RepeatY, area.Y, area.Bottom))
        {
            if (++visited > MaxTiles)
                yield break;
            var at = new DisplayRect(left, top, right - left, bottom - top);
            if (
                !at.IsEmpty
                && left < area.Right - slackX
                && right > area.X + slackX
                && top < area.Bottom - slackY
                && bottom > area.Y + slackY
                && Visible(at)
            )
                yield return at;
        }
    }

    // An image that reaches less far into a box does not count: that is what rounding adds. A quarter of the page's pixel in a
    // group that makes it smaller, where an image alone can be narrower than the screen's.
    private (float X, float Y) Slack
    {
        get
        {
            (float x, float y) = DevicePixel;
            return (Math.Min(x, 1 / _scale) / 4, Math.Min(y, 1 / _scale) / 4);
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
        float step = StepOf(size) + spacing;
        float first = StartBefore(from, start, step);
        bool snaps = KeepsPixels;
        for (int i = 0; i <= MaxTiles && first + i * step < to; i++)
            yield return (Edge(first + i * step), Edge(first + (i + 1) * step - spacing));

        float Edge(float at) => snaps ? Snap(at) : at;
    }

    // Images narrower than a pixel of the page repeat at each.
    private float StepOf(float size) => Math.Max(1 / _scale, size);

    // The start of the last image at or before a place, one of them starting at `start`.
    private static float StartBefore(float place, float start, float step) =>
        start - MathF.Ceiling((start - place) / step) * step;

    // What a sheet holds of an image repeated without end: from which of the image's pixels on, and how many each way.
    private readonly record struct SheetPart(int X, int Y, int Width, int Height);

    private byte[] SheetOf(object source, ReadOnlySpan<byte> pixels, int stride, int width, int height, SheetPart part)
    {
        byte[] sheet = _sheets.TryGetValue((source, part), out (byte[] Pixels, long LastUsed) held)
            ? held.Pixels
            : Sheet(pixels, stride, width, height, part);
        _sheets[(source, part)] = (sheet, _frame);
        return sheet;
    }

    private static byte[] Sheet(ReadOnlySpan<byte> source, int stride, int width, int height, SheetPart part)
    {
        byte[] sheet = new byte[part.Width * part.Height * 4];
        for (int y = 0; y < part.Height; y++)
        {
            ReadOnlySpan<byte> row = source.Slice((part.Y + y) % height * stride, width * 4);
            Span<byte> to = sheet.AsSpan(y * part.Width * 4, part.Width * 4);
            for (int x = 0, from = part.X; x < part.Width; from = 0)
            {
                int run = Math.Min(width - from, part.Width - x);
                row.Slice(from * 4, run * 4).CopyTo(to[(x * 4)..]);
                x += run;
            }
        }
        return sheet;
    }

    // As many copies of a small image are one sheet, so that a pattern of a few pixels covers a page in few draws.
    private const int SheetSide = 256;

    // Sheets that do not cover their box are at most this long, and so no larger than the largest raster of a gradient.
    private const int CopiesSide = 2048;

    // How the images of a layer are drawn: one by one or, with a part, as many at once as a sheet holds, in the places of a
    // tiling of their own. Those that are cut meet inside device pixels. Each is clipped to its place there, and a sheet has
    // AroundX and AroundY texels of the images beside it on each side, so that its smooth edges lie outside the clip.
    private readonly record struct Sheets(SheetPart? Part, Tiling Tiling, bool IsCut = false, int AroundX = 0, int AroundY = 0);

    // The sheets that draw images of which more than one shows in a box. In a group that is scaled, turned or moved by a
    // fraction the images meet inside device pixels, and the page would show between their smooth edges: there one sheet
    // covers the box or, if it would be too large, hard clips part several.
    private Sheets SheetsOver(Tiling tiling, int width, int height)
    {
        (DisplayRect box, DisplayRect tile) = (tiling.Box, tiling.First);
        if (!tiling.JoinsX && !tiling.JoinsY)
            return new Sheets(null, tiling);
        if (KeepsPixels)
            return Of(
                tiling.JoinsX ? Math.Max(1, SheetSide / width) : 1,
                tiling.JoinsY ? Math.Max(1, SheetSide / height) : 1,
                0,
                0
            );
        (int fromX, int texelsX, float startX, float lengthX) = tiling.JoinsX
            ? Cover(box.X, box.Width, tile.X, tile.Width, width)
            : (0, width, tile.X, tile.Width);
        (int fromY, int texelsY, float startY, float lengthY) = tiling.JoinsY
            ? Cover(box.Y, box.Height, tile.Y, tile.Height, height)
            : (0, height, tile.Y, tile.Height);
        if (Fits(texelsX, texelsY))
            return new Sheets(
                new SheetPart(fromX, fromY, texelsX, texelsY),
                tiling with
                {
                    First = new DisplayRect(startX, startY, lengthX, lengthY),
                }
            );
        (float pixelX, float pixelY) = DevicePixel;
        int aroundX = tiling.JoinsX ? PixelsAround(tile.Width / width / pixelX) : 0;
        int aroundY = tiling.JoinsY ? PixelsAround(tile.Height / height / pixelY) : 0;
        int across = tiling.JoinsX ? Count(box.Width / tile.Width, width, aroundX, height + 2 * aroundY) : 1;
        int down = tiling.JoinsY ? Count(box.Height / tile.Height, height, aroundY, width * across + 2 * aroundX) : 1;
        return Of(across, down, aroundX, aroundY);

        // Sheets of so many copies each way with so many texels around them.
        Sheets Of(int copiesX, int copiesY, int besideX, int besideY)
        {
            bool isCut = !KeepsPixels;
            int allX = width * copiesX + 2 * besideX;
            int allY = height * copiesY + 2 * besideY;
            if ((copiesX * copiesY == 1 && !isCut) || !Fits(allX, allY))
                return new Sheets(null, tiling, isCut);
            // It starts with the image at the box's edge, or as many as it holds could miss some.
            var first = new DisplayRect(
                copiesX > 1 ? StartBefore(box.X, tile.X, tile.Width) : tile.X,
                copiesY > 1 ? StartBefore(box.Y, tile.Y, tile.Height) : tile.Y,
                tile.Width * copiesX,
                tile.Height * copiesY
            );
            var part = new SheetPart(Before(besideX, width), Before(besideY, height), allX, allY);
            return new Sheets(part, tiling with { First = first }, isCut, besideX, besideY);
        }

        static bool Fits(int texelsAcross, int texelsDown) =>
            texelsAcross <= MaxBitmapSide
            && texelsDown <= MaxBitmapSide
            && texelsAcross * texelsDown <= GradientRasterizer.MaxPixels;

        // As many copies on one axis as the box needs and a sheet of that many texels on the other one has room for.
        static int Count(float images, int texels, int around, int other)
        {
            int fitting = (Math.Min(CopiesSide, GradientRasterizer.MaxPixels / other) - 2 * around) / texels;
            return (int)Math.Clamp(MathF.Ceiling(images) + 1, 1, Math.Max(1, fitting));
        }

        // The texel of an image that lies a number of them before its first one.
        static int Before(int count, int length) => (length - count % length) % length;
    }

    // Where a sheet is drawn whose copies lie in a place. An image too large for a sheet of its own is drawn a little larger
    // than its place instead: over thousands of texels that shifts none of them by more than two pixels.
    private DisplayRect Reaching(DisplayRect at, Sheets sheets)
    {
        if (!sheets.IsCut)
            return at;
        (float pixelX, float pixelY) = DevicePixel;
        float beyondX = sheets.Tiling.JoinsX ? 2 * pixelX : 0;
        float beyondY = sheets.Tiling.JoinsY ? 2 * pixelY : 0;
        if (sheets.Part is { } part)
        {
            beyondX = sheets.AroundX * at.Width / (part.Width - 2 * sheets.AroundX);
            beyondY = sheets.AroundY * at.Height / (part.Height - 2 * sheets.AroundY);
        }
        return new DisplayRect(at.X - beyondX, at.Y - beyondY, at.Width + 2 * beyondX, at.Height + 2 * beyondY);
    }

    // The texels of repeated images that cover a box on one axis, and one more on each side, so that the sheet's own smooth edges
    // lie outside the box: the first one's place in its image, their number, and where they start and how long they are.
    private static (int From, int Texels, float Start, float Length) Cover(
        float box,
        float boxLength,
        float tile,
        float tileLength,
        int texels
    )
    {
        const float rounding = 1 / 128f;
        float texel = tileLength / texels;
        float image = StartBefore(box, tile, tileLength);
        float edge = (box - image) / texel;
        int first = (int)MathF.Floor(edge + rounding) - 1;
        // Far longer than a sheet may be, and short enough for an int.
        float end = Math.Min(edge + boxLength / texel, 1 << 24);
        int count = (int)MathF.Ceiling(end - rounding) + 1 - first;
        return ((first + texels) % texels, count, image + first * texel, count * texel);
    }

    // A gradient layer, rasterized in core at the device size it is drawn at. A linear gradient is a strip along its line,
    // stretched across each image and cut to it. In a turned group every cut would be a geometry layer, so images that repeat
    // there come as a sheet, as those of the other gradients do where they meet inside device pixels. The sheet is made of the
    // raster of one image, which stays for the frames that draw it alone.
    private void PaintGradient(IDrawingContext context, GradientItem item)
    {
        Tiling tiling = TilingOf(item.Bounds, item.Tile, item.RepeatX, item.RepeatY, item.SpacingX, item.SpacingY);
        (DisplayRect box, DisplayRect tile) = (tiling.Box, tiling.First);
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
        var sheets = new Sheets(null, tiling);
        bool meetsInPixels = !KeepsPixels && ImagesOf(tiling).Skip(1).Any();
        bool cutsHard = meetsInPixels && strip && !IsTurned;
        GradientRaster raster;
        // How much longer than its line a strip is at each end: its own smooth edges have to lie outside the clip that ends it.
        float around = 0;
        if (strip && (cutsHard || !meetsInPixels))
        {
            // As fine as the open groups show it, so that a hard stop stays one.
            int length = Pixels(line * Vector2.TransformNormal(new Vector2(dx, dy) / line, _transform).Length());
            (float pixelX, float pixelY) = DevicePixel;
            float texels = MathF.Ceiling(2 * Math.Max(pixelX, pixelY) * length / line - 1 / 128f);
            int extra = KeepsPixels ? 0 : (int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(texels, 1, 256));
            length = Math.Min(length, MaxBitmapSide - 2 * extra);
            raster = RasterOf(gradient, length, 0, extra);
            around = extra * line / length;
        }
        else
        {
            strip = false;
            raster = HasEdge(gradient)
                ? FinerRasterOf(gradient, tile)
                : RasterOf(gradient, Pixels(tile.Width), Pixels(tile.Height));
            if (meetsInPixels)
                sheets = SheetsOver(tiling, raster.Width, raster.Height);
            if (sheets.Part is { } copies)
                raster = new GradientRaster(
                    copies.Width,
                    copies.Height,
                    SheetOf(raster, raster.Pixels, raster.Width * 4, raster.Width, raster.Height, copies)
                );
        }
        uint state = context.SaveState();
        if (strip)
            ClipTo(context, box, item.Radii);
        else
            ClipToBox(context, sheets, item.Radii);
        float diagonal = MathF.Sqrt(tile.Width * tile.Width + tile.Height * tile.Height);
        Matrix3x2 along =
            Matrix3x2.CreateRotation(MathF.Atan2(dy, dx)) * Matrix3x2.CreateTranslation(gradient.StartX, gradient.StartY);
        foreach (DisplayRect at in ImagesOf(sheets.Tiling))
        {
            // A single image that ends inside a pixel covers it in part, as in Chrome.
            DisplayRect shown = at with
            {
                Width = item.RepeatX ? at.Width : Math.Min(at.Width, tile.Width),
                Height = item.RepeatY ? at.Height : Math.Min(at.Height, tile.Height),
            };
            bool isClipped = strip || sheets.IsCut;
            uint tileState = isClipped ? context.SaveState() : 0;
            if (!strip)
            {
                if (isClipped)
                    ClipAtJoins(context, at, sheets.Tiling);
                DisplayRect to = Reaching(shown, sheets);
                context.DrawImageData(
                    raster.Pixels,
                    raster.Width,
                    raster.Height,
                    to.X,
                    to.Y,
                    to.Width,
                    to.Height,
                    BitmapInterpolation.Linear
                );
                if (isClipped)
                    context.RestoreState(tileState);
                continue;
            }
            // The box's own clip draws the edges that the image shares with it.
            if (cutsHard)
                ClipToImage(context, shown, tiling);
            else
                ClipTo(context, Loosened(shown, box), default);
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
    }

    // Whether two colours of a gradient meet within a few pixels of the page. A raster that is magnified blurs such an edge,
    // while a slower change looks as smooth as before.
    private bool HasEdge(DisplayGradient gradient)
    {
        const float few = 4;
        float length = gradient.Kind switch
        {
            GradientKind.Linear => new Vector2(gradient.EndX - gradient.StartX, gradient.EndY - gradient.StartY).Length(),
            GradientKind.Radial => Math.Min(gradient.RadiusX, gradient.RadiusY),
            _ => MathF.PI * Math.Min(gradient.Width, gradient.Height),
        };
        IReadOnlyList<GradientStop> stops = gradient.Stops;
        if (gradient.IsRepeating && stops[0].Color != stops[^1].Color)
            return true;
        for (int i = 1; i < stops.Count; i++)
            if (stops[i].Color != stops[i - 1].Color && (stops[i].Offset - stops[i - 1].Offset) * length * _scale < few)
                return true;
        return false;
    }

    // Cuts one of the images that meet inside device pixels out of a strip. An edge that joins no other image is smooth, and the
    // box's own clip draws its edges.
    private void ClipToImage(IDrawingContext context, DisplayRect at, Tiling tiling)
    {
        if (!tiling.JoinsX || !tiling.JoinsY)
        {
            (float pixelX, float pixelY) = DevicePixel;
            (float slackX, float slackY) = Slack;
            DisplayRect box = tiling.Box;
            float left = !tiling.JoinsX && at.X > box.X + slackX ? at.X : box.X - 2 * pixelX;
            float top = !tiling.JoinsY && at.Y > box.Y + slackY ? at.Y : box.Y - 2 * pixelY;
            float right = !tiling.JoinsX && at.Right < box.Right - slackX ? at.Right : box.Right + 2 * pixelX;
            float bottom = !tiling.JoinsY && at.Bottom < box.Bottom - slackY ? at.Bottom : box.Bottom + 2 * pixelY;
            context.SetClip(left, top, right - left, bottom - top, aliased: false);
        }
        ClipAtJoins(context, at, tiling);
    }

    // Clips one of the images or sheets that meet inside device pixels where it joins others. A hard clip between whole pixels
    // gives each of these to the image its centre lies in, and to one alone: neighbours count the place they share from the first
    // image, or rounding could part it. In a turned group each reaches a pixel into the next.
    private void ClipAtJoins(IDrawingContext context, DisplayRect at, Tiling tiling)
    {
        (float pixelX, float pixelY) = DevicePixel;
        (float slackX, float slackY) = Slack;
        (DisplayRect box, DisplayRect first) = (tiling.Box, tiling.First);
        bool isTurned = IsTurned;
        float left = box.X - 2 * pixelX;
        float top = box.Y - 2 * pixelY;
        float right = box.Right + 2 * pixelX;
        float bottom = box.Bottom + 2 * pixelY;
        if (tiling.JoinsX && at.X > box.X + slackX)
            left = CutX(at.X);
        if (tiling.JoinsY && at.Y > box.Y + slackY)
            top = CutY(at.Y);
        if (tiling.JoinsX && at.Right < box.Right - slackX)
            right = CutX(at.Right) + (isTurned ? pixelX : 0);
        if (tiling.JoinsY && at.Bottom < box.Bottom - slackY)
            bottom = CutY(at.Bottom) + (isTurned ? pixelY : 0);
        var shown = new DisplayRect(left, top, right - left, bottom - top);
        if (isTurned)
            ClipTo(context, shown, default);
        else
            context.SetClip(shown.X, shown.Y, shown.Width, shown.Height, aliased: true);

        float CutX(float x)
        {
            float join = Join(x, first.X, first.Width);
            return isTurned ? join : SnapOnScreenX(join);
        }

        float CutY(float y)
        {
            float join = Join(y, first.Y, first.Height);
            return isTurned ? join : SnapOnScreenY(join);
        }

        float Join(float place, float start, float length)
        {
            float step = StepOf(length);
            return start + MathF.Round((place - start) / step) * step;
        }
    }

    // Direct3D 11's largest texture, Direct2D's limit on hardware: a longer bitmap is refused and nothing is drawn.
    private const int MaxBitmapSide = 16384;

    // What rounding leaves above a whole number of pixels takes no further one.
    private int Pixels(float cssLength) =>
        Math.Max(1, (int)MathF.Ceiling(Math.Min(cssLength * _scale, MaxBitmapSide) - 1 / 128f));

    // The raster of an image as fine as the open groups show it, or one twice as fine that the last frames drew: a scale that
    // goes to and fro past a power of two would otherwise have both made again each time.
    private GradientRaster FinerRasterOf(DisplayGradient gradient, DisplayRect tile)
    {
        (float scaleX, float scaleY) = GroupScale;
        float across = tile.Width * Finer(scaleX);
        float down = tile.Height * Finer(scaleY);
        if (!_gradients.ContainsKey(KeyOf(gradient, Pixels(across), Pixels(down), 0)))
            foreach ((int x, int y) in new[] { (2, 2), (2, 1), (1, 2) })
                if (_gradients.ContainsKey(KeyOf(gradient, Pixels(across * x), Pixels(down * y), 0)))
                    return RasterOf(gradient, Pixels(across * x), Pixels(down * y));
        return RasterOf(gradient, Pixels(across), Pixels(down));
    }

    // A linear gradient's strip has the height 0, which tells it from an image one pixel high, and pixels more of its end
    // colours at each end.
    private GradientRaster RasterOf(DisplayGradient gradient, int width, int height, int extra = 0)
    {
        string key = KeyOf(gradient, width, height, extra);
        if (_gradients.TryGetValue(key, out (GradientRaster Raster, long LastUsed) held))
        {
            _gradients[key] = (held.Raster, _frame);
            return held.Raster;
        }
        GradientRaster raster =
            height == 0
                ? GradientRasterizer.RasterizeStrip(gradient, width)
                : GradientRasterizer.Rasterize(gradient, width, height);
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

    private static string KeyOf(DisplayGradient g, int width, int height, int extra)
    {
        var key = new StringBuilder();
        IFormatProvider invariant = CultureInfo.InvariantCulture;
        key.Append(invariant, $"{g.Kind}|{g.IsRepeating}|{width}x{height}+{extra}|");
        key.Append(invariant, $"{g.Width}|{g.Height}|{g.StartX}|{g.StartY}|");
        key.Append(invariant, $"{g.EndX}|{g.EndY}|{g.CenterX}|{g.CenterY}|{g.RadiusX}|{g.RadiusY}|{g.StartAngle}");
        foreach (GradientStop stop in g.Stops)
            key.Append(invariant, $"|{stop.Offset}:{stop.Color.R},{stop.Color.G},{stop.Color.B},{stop.Color.A}");
        return key.ToString();
    }
}
