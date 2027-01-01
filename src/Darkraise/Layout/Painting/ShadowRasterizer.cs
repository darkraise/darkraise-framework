namespace Darkraise.Layout.Painting;

/// <summary>One part of a shadow and its pixels, which are stretched over it: rows top down, BGRA, premultiplied.</summary>
/// <param name="Bounds">Where the part is drawn, in the display list's CSS pixels.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">Four bytes per pixel: blue, green, red and alpha, the colours multiplied by alpha.</param>
public readonly record struct ShadowPart(DisplayRect Bounds, int Width, int Height, byte[] Pixels);

/// <summary>
/// The pixels of a blurred box shadow: its corners and edges, for every box of the <see cref="ShadowShape"/> they were made of.
/// </summary>
public sealed class ShadowRaster
{
    private readonly record struct Tile(int Column, int Row, int Width, int Height, byte[] Pixels);

    private readonly ShadowShape _shape;
    private readonly List<Tile> _tiles = [];

    internal ShadowRaster(ShadowShape shape, ReadOnlySpan<float> alpha)
    {
        _shape = shape;
        int across = (int)shape.X.Length;
        (int From, int To)[] columns = Runs(shape.X);
        (int From, int To)[] rows = Runs(shape.Y);
        for (int row = 0; row < rows.Length; row++)
        for (int column = 0; column < columns.Length; column++)
        {
            ((int left, int right), (int top, int bottom)) = (columns[column], rows[row]);
            if (right <= left || bottom <= top)
                continue;
            byte[] pixels = new byte[(right - left) * (bottom - top) * 4];
            bool shows = false;
            int at = 0;
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++, at += 4)
                shows |= Write(pixels, at, shape.Color, alpha[y * across + x]);
            if (shows)
                _tiles.Add(new Tile(column, row, right - left, bottom - top, pixels));
        }
    }

    /// <summary>The parts of a box's shadow that show, in no order: they do not overlap.</summary>
    /// <param name="box">The box the shadow's <see cref="ShadowShape"/> was asked for, or another one of that shape.</param>
    /// <returns>The parts; the same pixel arrays at every call.</returns>
    public IEnumerable<ShadowPart> PartsFor(DisplayRect box)
    {
        foreach (Tile tile in _tiles)
        {
            (double left, double right) = Place(_shape.X, tile.Column, box.X, box.Width);
            (double top, double bottom) = Place(_shape.Y, tile.Row, box.Y, box.Height);
            yield return new ShadowPart(
                new DisplayRect((float)left, (float)top, (float)(right - left), (float)(bottom - top)),
                tile.Width,
                tile.Height,
                tile.Pixels
            );
        }
    }

    private static (int From, int To)[] Runs(ShadowShape.Axis axis)
    {
        int length = (int)axis.Length;
        if (!axis.IsStretched)
            return [(0, length)];
        int cut = (int)(axis.CutStart - axis.Start);
        return [(0, cut), (cut, cut + 1), (cut + 1, length)];
    }

    private (double From, double To) Place(ShadowShape.Axis axis, int run, double start, double size)
    {
        double end = start + size;
        double scale = _shape.Scale;
        if (axis.IsStretched)
            return run switch
            {
                0 => (start + axis.Start / scale, start + axis.CutStart / scale),
                1 => (start + axis.CutStart / scale, end - axis.CutEnd / scale),
                _ => (end - axis.CutEnd / scale, end + axis.End / scale),
            };
        return (start + axis.Start / scale, end + axis.End / scale);
    }

    internal static bool Write(byte[] pixels, int at, DisplayColor color, float coverage)
    {
        float a = color.A * Math.Clamp(coverage, 0, 1);
        byte alpha = ToByte(a);
        if (alpha == 0)
            return false;
        pixels[at] = ToByte(color.B * a);
        pixels[at + 1] = ToByte(color.G * a);
        pixels[at + 2] = ToByte(color.R * a);
        pixels[at + 3] = alpha;
        return true;
    }

    private static byte ToByte(float value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Rasterizes blurred box shadows in core, so every host draws the same pixels: the box's shape, grown by the spread and
/// moved by the offset, under a Gaussian blur whose standard deviation is half the blur radius, and drawn only outside the
/// box; an inset one is what such a blurred hole leaves of the padding box. The host cuts at the box's edge where
/// <see cref="ShadowShape.NeedsClip"/> says so. A shadow without a blur has hard edges, which a host fills as shapes.
/// </summary>
public static class ShadowRasterizer
{
    /// <summary>
    /// The most pixels computed for one shadow: 2 megapixels. A larger one is rasterized without the box's edge
    /// (<see cref="ShadowShape.NeedsClip"/>) and, where that is still too large, smaller and scaled up.
    /// </summary>
    public const int MaxPixels = 2 * 1024 * 1024;

    // The longest picture most graphics cards take.
    internal const int MaxSide = 16384;

    // Up to here the blur weighs each pixel; past it three running means, within half a percent of a Gaussian, cost less.
    private const double MeansFrom = 8;

    /// <summary>Rasterizes a shadow.</summary>
    /// <param name="shape">The shadow's shape.</param>
    /// <returns>Its pixels.</returns>
    public static ShadowRaster Rasterize(ShadowShape shape)
    {
        int width = (int)shape.X.Length;
        int height = (int)shape.Y.Length;
        if (width <= 0 || height <= 0)
            return new ShadowRaster(shape, new float[Math.Max(0, width) * Math.Max(0, height)]);
        // Where the area starts from the box's corner; the hole of an inset shadow is read as far around it as the blur reaches.
        (double left, double top) = (shape.X.Start, shape.Y.Start);
        int margin = shape.IsInset ? shape.Reach : 0;
        int across = width + 2 * margin;
        int down = height + 2 * margin;
        float[] cast = new float[across * down];
        Cover(
            cast,
            across,
            down,
            shape.OffsetX - shape.Spread - left + margin,
            shape.OffsetY - shape.Spread - top + margin,
            shape.X.Size + shape.OffsetX + shape.Spread - left + margin,
            shape.Y.Size + shape.OffsetY + shape.Spread - top + margin,
            shape.CastRadii
        );
        cast = Blur(cast, across, down, shape.Sigma);
        // An opaque box hides the shadow under it: that reaches one pixel in, so that no gap shows along a round corner.
        int under = shape.IsBoxOpaque && !shape.IsInset ? 1 : 0;
        // The share of each pixel under the box: where the host clips, none for an outer shadow and all for an inset one.
        float[] box = new float[width * height];
        if (!shape.NeedsClip)
            Cover(
                box,
                width,
                height,
                under - left,
                under - top,
                shape.X.Size - under - left,
                shape.Y.Size - under - top,
                shape.Radii.Shrink(under, under, under, under)
            );
        else if (shape.IsInset)
            Array.Fill(box, 1f);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float blurred = cast[(y + margin) * across + x + margin];
            ref float at = ref box[y * width + x];
            at = shape.IsInset ? (1 - blurred) * at : blurred * (1 - at);
        }
        return new ShadowRaster(shape, box);
    }

    // The share of each pixel a rounded rectangle covers: exact along a row, eight steps down each pixel at the corners.
    private static void Cover(
        float[] pixels,
        int width,
        int height,
        double left,
        double top,
        double right,
        double bottom,
        BoxRadii radii
    )
    {
        if (right <= left || bottom <= top)
            return;
        double upper = top + Math.Max(radii.TopLeft.Y, radii.TopRight.Y);
        double lower = bottom - Math.Max(radii.BottomLeft.Y, radii.BottomRight.Y);
        int last = (int)Math.Min(height, Math.Ceiling(bottom));
        for (int y = (int)Math.Max(0, Math.Floor(top)); y < last; y++)
        {
            double from = Math.Max(y, top);
            double to = Math.Min(y + 1, bottom);
            int steps = from < upper || to > lower ? 8 : 1;
            for (int i = 0; i < steps; i++)
            {
                double at = from + (to - from) * (i + 0.5) / steps;
                double start =
                    left
                    + Math.Max(
                        Inset(radii.TopLeft, top + radii.TopLeft.Y - at),
                        Inset(radii.BottomLeft, at - bottom + radii.BottomLeft.Y)
                    );
                double end =
                    right
                    - Math.Max(
                        Inset(radii.TopRight, top + radii.TopRight.Y - at),
                        Inset(radii.BottomRight, at - bottom + radii.BottomRight.Y)
                    );
                Span(pixels.AsSpan(y * width, width), start, end, (float)((to - from) / steps));
            }
        }
    }

    // How far a corner's ellipse takes the edge in, a distance above or below its centre.
    private static double Inset(CornerRadius corner, double away)
    {
        if (corner.IsSquare || away <= 0)
            return 0;
        double share = Math.Min(1, away / corner.Y);
        return corner.X * (1 - Math.Sqrt(1 - share * share));
    }

    private static void Span(Span<float> row, double start, double end, float weight)
    {
        start = Math.Max(start, 0);
        end = Math.Min(end, row.Length);
        if (end <= start)
            return;
        int first = (int)start;
        int last = Math.Min((int)end, row.Length - 1);
        if (first == last)
        {
            row[first] += weight * (float)(end - start);
            return;
        }
        row[first] += weight * (float)(first + 1 - start);
        for (int x = first + 1; x < last; x++)
            row[x] += weight;
        row[last] += weight * (float)(end - last);
    }

    internal static float[] Blur(float[] pixels, int width, int height, double sigma)
    {
        if (!(sigma > 0))
            return pixels;
        float[] other = new float[pixels.Length];
        if (sigma < MeansFrom)
        {
            float[] weights = Weights(sigma);
            Weigh(pixels, other, width, height, 1, weights);
            Weigh(other, pixels, width, height, width, weights);
            return pixels;
        }
        // Filter Effects 1 §9.4: three means of this length come near the Gaussian; two of an even length lean apart.
        int length = (int)Math.Floor(sigma * 3 * Math.Sqrt(2 * Math.PI) / 4 + 0.5);
        int half = length / 2;
        (int Before, int After)[] means =
            length % 2 == 1 ? [(half, half), (half, half), (half, half)] : [(half, half - 1), (half - 1, half), (half, half)];
        foreach (int step in (int[])[1, width])
        foreach ((int before, int after) in means)
        {
            Mean(pixels, other, width, height, step, before, after);
            (pixels, other) = (other, pixels);
        }
        return pixels;
    }

    private static float[] Weights(double sigma)
    {
        int reach = (int)Math.Ceiling(3 * sigma);
        float[] weights = new float[2 * reach + 1];
        double sum = 0;
        for (int i = -reach; i <= reach; i++)
            sum += Math.Exp(-i * i / (2 * sigma * sigma));
        for (int i = -reach; i <= reach; i++)
            weights[i + reach] = (float)(Math.Exp(-i * i / (2 * sigma * sigma)) / sum);
        return weights;
    }

    // Blurs along the rows (a step of 1) or the columns (a step of a row), nothing lying outside.
    private static void Weigh(float[] from, float[] to, int width, int height, int step, float[] weights)
    {
        Array.Clear(to);
        int reach = weights.Length / 2;
        for (int i = -reach; i <= reach; i++)
        {
            float weight = weights[i + reach];
            if (step == 1)
            {
                int first = Math.Max(0, -i);
                int count = width - Math.Abs(i);
                for (int y = 0; count > 0 && y < height; y++)
                    AddScaled(from.AsSpan(y * width + first + i, count), to.AsSpan(y * width + first, count), weight);
            }
            else
                for (int y = Math.Max(0, -i); y < Math.Min(height, height - i); y++)
                    AddScaled(from.AsSpan((y + i) * width, width), to.AsSpan(y * width, width), weight);
        }
    }

    private static void AddScaled(ReadOnlySpan<float> from, Span<float> to, float weight)
    {
        for (int i = 0; i < from.Length; i++)
            to[i] += from[i] * weight;
    }

    private static void Mean(float[] from, float[] to, int width, int height, int step, int before, int after)
    {
        (int lines, int length, int across) = step == 1 ? (height, width, width) : (width, height, 1);
        double share = 1.0 / (before + after + 1);
        for (int line = 0; line < lines; line++)
        {
            int start = line * across;
            double sum = 0;
            for (int i = 0; i < Math.Min(after, length); i++)
                sum += from[start + i * step];
            for (int i = 0; i < length; i++)
            {
                if (i + after < length)
                    sum += from[start + (i + after) * step];
                to[start + i * step] = (float)(sum * share);
                if (i >= before)
                    sum -= from[start + (i - before) * step];
            }
        }
    }
}
