using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Textures;

/// <summary>
/// Paints into a texture at UV coordinates: a 3D editor projects a brush hit to a UV and paints here. UV (0, 0) is the
/// top left corner of the texture and (1, 1) the bottom right; flip V first when the mesh uses a
/// bottom-left origin. <see cref="Dab"/> and <see cref="Stroke"/> paint in place and return the rectangle they changed,
/// for a partial upload.
/// </summary>
public static class UvPainting
{
    private const int C = TexturePixels.Channels;

    /// <summary>Paints one round brush mark, in place.</summary>
    /// <param name="texture">The texture to paint into: an 8-bit interleaved gray or RGB format, with or without straight alpha.</param>
    /// <param name="uv">The centre of the mark.</param>
    /// <param name="radiusPixels">The brush radius in texture pixels, above 0.</param>
    /// <param name="color">The paint, in the texture's own colour encoding; its alpha scales the opacity.</param>
    /// <param name="hardness">The share of the radius painted at full strength, 0 (soft to the centre) to 1 (a hard edge).</param>
    /// <param name="opacity">The strength of the mark at its core, 0 to 1.</param>
    /// <param name="wrap">Whether a mark crossing an edge continues at the opposite edge (a tiling texture) and is not clipped.</param>
    /// <returns>The rectangle of pixels that may have changed; empty when the mark misses the texture.</returns>
    /// <exception cref="NotSupportedException">The texture's format cannot be painted in place.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not above 0, or the hardness or opacity is outside 0 to 1.</exception>
    /// <exception cref="ArgumentException">The UV is not finite.</exception>
    public static RectI Dab(
        PixelBuffer texture,
        Vector2 uv,
        float radiusPixels,
        ColorRgba color,
        float hardness = 0.8f,
        float opacity = 1f,
        bool wrap = false
    ) => Stroke(texture, uv, uv, radiusPixels, color, hardness, opacity, wrap);

    /// <summary>
    /// Paints a straight stroke between two UVs, in place: a capsule of even strength, so that a stroke drawn as many
    /// short segments does not build up along its length the way overlapping dabs do. With <paramref name="wrap"/> the
    /// UVs may lie outside 0 to 1 to cross an edge.
    /// </summary>
    /// <param name="texture">The texture to paint into: an 8-bit interleaved gray or RGB format, with or without straight alpha.</param>
    /// <param name="fromUv">Where the stroke starts.</param>
    /// <param name="toUv">Where the stroke ends.</param>
    /// <param name="radiusPixels">The brush radius in texture pixels, above 0.</param>
    /// <param name="color">The paint, in the texture's own colour encoding; its alpha scales the opacity.</param>
    /// <param name="hardness">The share of the radius painted at full strength, 0 (soft to the centre) to 1 (a hard edge).</param>
    /// <param name="opacity">The strength of the stroke at its core, 0 to 1.</param>
    /// <param name="wrap">Whether a stroke crossing an edge continues at the opposite edge (a tiling texture) and is not clipped.</param>
    /// <returns>The rectangle of pixels that may have changed; empty when the stroke misses the texture.</returns>
    /// <exception cref="NotSupportedException">The texture's format cannot be painted in place.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not above 0, or the hardness or opacity is outside 0 to 1.</exception>
    /// <exception cref="ArgumentException">A UV is not finite.</exception>
    public static RectI Stroke(
        PixelBuffer texture,
        Vector2 fromUv,
        Vector2 toUv,
        float radiusPixels,
        ColorRgba color,
        float hardness = 0.8f,
        float opacity = 1f,
        bool wrap = false
    )
    {
        ArgumentNullException.ThrowIfNull(texture);
        PixelFormat format = texture.Format;
        if (
            format.PlaneCount != 1
            || format.SampleType != SampleType.UInt8
            || format.ColorModel is not (ColorModel.Rgb or ColorModel.Gray)
            || format.AlphaMode == AlphaMode.Premultiplied
        )
            throw new NotSupportedException(
                $"Painting takes an 8-bit gray or RGB format with straight or no alpha, not {format}."
            );
        if (!(radiusPixels > 0f) || !float.IsFinite(radiusPixels))
            throw new ArgumentOutOfRangeException(nameof(radiusPixels), radiusPixels, "The radius is above 0.");
        if (!(hardness >= 0f && hardness <= 1f))
            throw new ArgumentOutOfRangeException(nameof(hardness), hardness, "The hardness is between 0 and 1.");
        if (!(opacity >= 0f && opacity <= 1f))
            throw new ArgumentOutOfRangeException(nameof(opacity), opacity, "The opacity is between 0 and 1.");
        if (!float.IsFinite(fromUv.X) || !float.IsFinite(fromUv.Y) || !float.IsFinite(toUv.X) || !float.IsFinite(toUv.Y))
            throw new ArgumentException("The UVs must be finite.", nameof(fromUv));

        int width = texture.Width;
        int height = texture.Height;
        // Pixel centres sit at half-integers, so a UV times the size is already in the space of (x + 0.5, y + 0.5).
        float ax = fromUv.X * width;
        float ay = fromUv.Y * height;
        float bx = toUv.X * width;
        float by = toUv.Y * height;
        float reach = radiusPixels + 1f;
        float limit = 1 << 24;
        if (MathF.Abs(ax) > limit || MathF.Abs(ay) > limit || MathF.Abs(bx) > limit || MathF.Abs(by) > limit || reach > limit)
            throw new ArgumentException("The stroke lies too far outside the texture.", nameof(fromUv));

        int left = (int)MathF.Floor(MathF.Min(ax, bx) - reach);
        int right = (int)MathF.Ceiling(MathF.Max(ax, bx) + reach);
        int top = (int)MathF.Floor(MathF.Min(ay, by) - reach);
        int bottom = (int)MathF.Ceiling(MathF.Max(ay, by) + reach);
        if (wrap)
        {
            // Of a pixel's copies beyond an end of the stroke only the nearest counts, and a period further out holds
            // every pixel's nearest copy: a brush larger than the texture costs no more than one of its size.
            left = Math.Max(left, (int)MathF.Floor(MathF.Min(ax, bx)) - width - 1);
            right = Math.Min(right, (int)MathF.Ceiling(MathF.Max(ax, bx)) + width + 1);
            top = Math.Max(top, (int)MathF.Floor(MathF.Min(ay, by)) - height - 1);
            bottom = Math.Min(bottom, (int)MathF.Ceiling(MathF.Max(ay, by)) + height + 1);
        }
        else
        {
            left = Math.Max(left, 0);
            top = Math.Max(top, 0);
            right = Math.Min(right, width);
            bottom = Math.Min(bottom, height);
        }
        if (right <= left || bottom <= top)
            return default;

        int spanX = Math.Min(right - left, width);
        int spanY = Math.Min(bottom - top, height);
        float strength = opacity * (color.A / 255f);
        if (strength > 0f)
        {
            var brush = new Brush(ax, ay, bx, by, radiusPixels, hardness, strength);
            int pixelBytes = format.BytesPerPixel(0);
            Span<byte> paint = stackalloc byte[4];
            int channels = PaintOf(format, color, paint, out int alphaAt);
            // A stroke longer than the texture passes the same pixel more than once; the pixel takes its strongest
            // coverage and is painted once.
            float[] amounts = new float[spanX];
            for (int line = 0; line < spanY; line++)
            {
                Array.Clear(amounts);
                int full = 0;
                for (int y = top + line; y < bottom && full < spanX; y += height)
                {
                    var (from, to) = brush.Across(y + 0.5f, reach);
                    if (wrap)
                    {
                        // Coverage only falls to both sides of the line's nearest point, so the same holds along it.
                        float nearest = brush.NearestOn(y + 0.5f);
                        from = MathF.Max(from, nearest - width - 1f);
                        to = MathF.Min(to, nearest + width + 1f);
                    }
                    int end = Math.Min(right, (int)MathF.Ceiling(to));
                    for (int x = Math.Max(left, (int)MathF.Floor(from)); x < end; x++)
                    {
                        ref float amount = ref amounts[(x - left) % width];
                        if (amount >= strength)
                            continue;
                        amount = MathF.Max(amount, brush.Coverage(x + 0.5f, y + 0.5f));
                        if (amount >= strength)
                            full++;
                    }
                }
                Span<byte> row = texture.GetRow(0, TexturePixels.Wrap(top + line, height));
                for (int i = 0; i < spanX; i++)
                {
                    if (amounts[i] <= 0f)
                        continue;
                    Span<byte> pixel = row.Slice(TexturePixels.Wrap(left + i, width) * pixelBytes, pixelBytes);
                    Blend(pixel, paint, channels, alphaAt, amounts[i]);
                }
            }
        }

        int rectX = TexturePixels.Wrap(left, width);
        int rectY = TexturePixels.Wrap(top, height);
        bool splitX = rectX + spanX > width;
        bool splitY = rectY + spanY > height;
        return new RectI(splitX ? 0 : rectX, splitY ? 0 : rectY, splitX ? width : spanX, splitY ? height : spanY);
    }

    /// <summary>
    /// Bleeds the painted or baked part of a texture outwards into the empty part, so that filtering and mip levels
    /// at UV seams pick up the neighbouring colour and not the background. Each pass gives every uncovered pixel that
    /// touches a covered one the average of its covered neighbours (all four channels), then counts it as covered.
    /// </summary>
    /// <param name="texture">The texture.</param>
    /// <param name="coverageMask">
    /// Which pixels hold real content: a pixel is covered when its luminance times its alpha is above one half. It has
    /// the texture's size.
    /// </param>
    /// <param name="pixels">How far to bleed, in pixels: the number of passes.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The dilated texture, in the source's format; the caller disposes it.</returns>
    /// <exception cref="ArgumentException">The mask's size is not the texture's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pixels"/> is negative.</exception>
    public static PixelBuffer DilateEdges(
        PixelBuffer texture,
        PixelBuffer coverageMask,
        int pixels,
        CancellationToken cancellationToken = default
    )
    {
        TexturePixels.CheckReadable(texture, nameof(texture));
        TexturePixels.CheckReadable(coverageMask, nameof(coverageMask));
        ArgumentOutOfRangeException.ThrowIfNegative(pixels);
        int width = texture.Width;
        int height = texture.Height;
        if (coverageMask.Width != width || coverageMask.Height != height)
            throw new ArgumentException("The coverage mask must have the texture's size.", nameof(coverageMask));

        float[] colour = TexturePixels.ReadAll(texture, cancellationToken);
        bool[] covered = new bool[width * height];
        {
            float[] mask = TexturePixels.ReadAll(coverageMask, cancellationToken);
            for (int i = 0; i < covered.Length; i++)
            {
                int m = i * C;
                covered[i] = TexturePixels.Luminance(mask[m], mask[m + 1], mask[m + 2]) * mask[m + 3] > 0.5f;
            }
        }

        // The frontier: uncovered pixels next to covered ones. Each pass fills it and finds the next one.
        var frontier = new List<int>();
        bool[] queued = new bool[covered.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (!covered[i] && TouchesCovered(covered, x, y, width, height))
                {
                    frontier.Add(i);
                    queued[i] = true;
                }
            }
        }

        var next = new List<int>();
        var filled = new List<(int Index, float R, float G, float B, float A)>();
        for (int pass = 0; pass < pixels && frontier.Count > 0; pass++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            filled.Clear();
            foreach (int i in frontier)
            {
                int x = i % width;
                int y = i / width;
                float r = 0f,
                    g = 0f,
                    b = 0f,
                    a = 0f;
                int n = 0;
                for (int oy = -1; oy <= 1; oy++)
                {
                    int ny = y + oy;
                    if ((uint)ny >= (uint)height)
                        continue;
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int nx = x + ox;
                        if ((uint)nx >= (uint)width || !covered[(ny * width) + nx])
                            continue;
                        int p = ((ny * width) + nx) * C;
                        r += colour[p];
                        g += colour[p + 1];
                        b += colour[p + 2];
                        a += colour[p + 3];
                        n++;
                    }
                }
                filled.Add((i, r / n, g / n, b / n, a / n));
            }
            // Written after the whole pass is read, so a pass never feeds on its own output.
            foreach (var (i, r, g, b, a) in filled)
            {
                int p = i * C;
                colour[p] = r;
                colour[p + 1] = g;
                colour[p + 2] = b;
                colour[p + 3] = a;
                covered[i] = true;
            }
            next.Clear();
            foreach (var (i, _, _, _, _) in filled)
            {
                int x = i % width;
                int y = i / width;
                for (int oy = -1; oy <= 1; oy++)
                {
                    int ny = y + oy;
                    if ((uint)ny >= (uint)height)
                        continue;
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int nx = x + ox;
                        int ni = (ny * width) + nx;
                        if ((uint)nx >= (uint)width || covered[ni] || queued[ni])
                            continue;
                        queued[ni] = true;
                        next.Add(ni);
                    }
                }
            }
            (frontier, next) = (next, frontier);
        }
        return TexturePixels.WriteAll(
            colour,
            width,
            height,
            TexturePixels.OutputFormat(texture.Format),
            texture,
            cancellationToken
        );
    }

    private static bool TouchesCovered(bool[] covered, int x, int y, int width, int height)
    {
        for (int oy = -1; oy <= 1; oy++)
        {
            int ny = y + oy;
            if ((uint)ny >= (uint)height)
                continue;
            for (int ox = -1; ox <= 1; ox++)
            {
                int nx = x + ox;
                if ((uint)nx < (uint)width && covered[(ny * width) + nx])
                    return true;
            }
        }
        return false;
    }

    // The paint in the texture's channel order; returns the colour channel count and where alpha sits, or -1.
    private static int PaintOf(PixelFormat format, ColorRgba color, Span<byte> paint, out int alphaAt)
    {
        bool alpha = format.AlphaMode != AlphaMode.None;
        if (format.ColorModel == ColorModel.Gray)
        {
            paint[0] = (byte)((TexturePixels.Luminance(color.R, color.G, color.B)) + 0.5f);
            alphaAt = alpha ? 1 : -1;
            return 1;
        }
        int first = alpha && format.AlphaFirst ? 1 : 0;
        bool bgr = format.ChannelOrder == ChannelOrder.Bgr;
        paint[first] = bgr ? color.B : color.R;
        paint[first + 1] = color.G;
        paint[first + 2] = bgr ? color.R : color.B;
        alphaAt = !alpha ? -1 : (format.AlphaFirst ? 0 : 3);
        return 3;
    }

    // Source-over of the paint at `amount` onto one pixel with straight alpha.
    private static void Blend(Span<byte> pixel, ReadOnlySpan<byte> paint, int channels, int alphaAt, float amount)
    {
        int first = alphaAt == 0 ? 1 : 0;
        if (alphaAt < 0)
        {
            for (int c = 0; c < channels; c++)
                pixel[c] = (byte)(pixel[c] + ((paint[c] - pixel[c]) * amount) + 0.5f);
            return;
        }
        float under = pixel[alphaAt] / 255f;
        float outAlpha = amount + (under * (1f - amount));
        float mix = amount / outAlpha;
        for (int c = first; c < first + channels; c++)
            pixel[c] = (byte)(pixel[c] + ((paint[c] - pixel[c]) * mix) + 0.5f);
        pixel[alphaAt] = (byte)((outAlpha * 255f) + 0.5f);
    }

    // A capsule from (ax, ay) to (bx, by): full strength within the hard core, a smooth fall to 0 at the radius. The
    // fall-off band is never narrower than one pixel, which keeps a hard brush anti-aliased.
    private readonly struct Brush(float ax, float ay, float bx, float by, float radius, float hardness, float strength)
    {
        private readonly float _dx = bx - ax;
        private readonly float _dy = by - ay;
        private readonly float _lengthSquared = ((bx - ax) * (bx - ax)) + ((by - ay) * (by - ay));
        private readonly float _band = MathF.Max(radius * (1f - hardness), 1f);
        private readonly float _start = radius * (1f - hardness) >= 1f ? radius * hardness : radius - 0.5f;

        // Where on the line at y the brush can reach; empty when it does not come near it.
        public (float From, float To) Across(float y, float reach)
        {
            float start = 0f;
            float end = 1f;
            if (_dy != 0f)
            {
                float a = (y - reach - ay) / _dy;
                float b = (y + reach - ay) / _dy;
                start = MathF.Max(start, MathF.Min(a, b));
                end = MathF.Min(end, MathF.Max(a, b));
            }
            if (start > end)
                return default;
            float x0 = ax + (start * _dx);
            float x1 = ax + (end * _dx);
            return (MathF.Min(x0, x1) - reach, MathF.Max(x0, x1) + reach);
        }

        // The place on the line at y that lies nearest to the stroke.
        public float NearestOn(float y) => _dy == 0f ? ax : ax + (Math.Clamp((y - ay) / _dy, 0f, 1f) * _dx);

        public float Coverage(float x, float y)
        {
            float px = x - ax;
            float py = y - ay;
            float t = _lengthSquared > 0f ? Math.Clamp(((px * _dx) + (py * _dy)) / _lengthSquared, 0f, 1f) : 0f;
            float ox = px - (t * _dx);
            float oy = py - (t * _dy);
            float distance = MathF.Sqrt((ox * ox) + (oy * oy));
            return strength * (1f - TexturePixels.SmoothStep((distance - _start) / _band));
        }
    }
}
