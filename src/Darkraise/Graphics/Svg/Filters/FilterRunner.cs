// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/resvg/src/filter/mod.rs
// Version: resvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics.Svg.Scene;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Filters;

/// <summary>Makes the pictures of a filter's steps.</summary>
/// <remarks>
/// Ported from resvg 0.45.1, but for what it does otherwise than the standard: where a spot light is, the colours of a tile
/// and of a shadow, the size of a morphology's rectangle and the colours of a displacement's map.
/// </remarks>
/// <param name="matrix">From the filtered group's coordinates to pixels.</param>
/// <param name="work">What the drawing may cost.</param>
/// <param name="draw">Draws a group, whose place the matrix gives as well, into the pixels of an area.</param>
internal sealed class FilterRunner(Matrix3x2D matrix, SvgWork work, Func<SvgGroup, RectI, FilterPixel[]> draw)
{
    // Offsets and deviations past it move everything out of sight, and leave room to calculate with whole numbers.
    private const double Farthest = 1 << 24;

    private readonly (double X, double Y) _scale = SvgTransforms.GetScale(matrix);

    /// <summary>
    /// How many pixels away from a pixel the steps of the filters look at most; null when they may look anywhere.
    /// </summary>
    internal int? GetReach(IEnumerable<SvgFilter> filters)
    {
        double reach = 0;
        foreach (SvgFilterStep step in filters.SelectMany(filter => filter.Steps))
        {
            if (step is SvgFilterTile or SvgFilterConvolve { Edge: SvgFilterEdge.Wrap })
                return null;
            reach += step switch
            {
                SvgFilterBlur blur => FilterBlur.GetReach(Largest(blur.DeviationX, blur.DeviationY)),
                SvgFilterShadow shadow => FilterBlur.GetReach(Largest(shadow.DeviationX, shadow.DeviationY))
                    + Largest(shadow.X, shadow.Y),
                SvgFilterOffset offset => Largest(offset.X, offset.Y),
                SvgFilterMorphology morphology => Largest(morphology.RadiusX, morphology.RadiusY),
                SvgFilterDisplacement displacement => Largest(displacement.Scale, displacement.Scale) / 2,
                SvgFilterConvolve convolve => Math.Max(convolve.Columns, convolve.Rows),
                _ => 0,
            };
            reach += 2;
            // Filters used often have more steps together than can be looked through.
            if (!(reach < Farthest))
                return null;
        }

        return (int)reach;

        double Largest(double x, double y) => Math.Max(Math.Abs(x) * _scale.X, Math.Abs(y) * _scale.Y);
    }

    /// <summary>The filtered picture.</summary>
    /// <param name="filter">The filter.</param>
    /// <param name="source">The group's picture.</param>
    internal FilterImage Apply(SvgFilter filter, FilterImage source)
    {
        RectI region = ToPixels(filter.Region, matrix);
        source = source.Crop(region);
        FilterImage? alpha = null;
        var results = new FilterImage?[filter.Steps.Count];
        int[] lastUse = new int[results.Length];
        for (int i = 0; i < results.Length; i++)
        {
            foreach (int input in filter.Steps[i].Inputs)
            {
                if (input >= 0)
                    lastUse[input] = i;
            }
        }

        long held = 0;
        for (int i = 0; i < results.Length; i++)
        {
            SvgFilterStep step = filter.Steps[i];
            work.Charge((source.Pixels.Length * 4L * Math.Max(step.Inputs.Length, 1)) + i);
            // What the step may need while it is made: its inputs in other colours, its result and two copies of that.
            long working = Math.Min(step.Inputs.Length, i + 2) + 3;
            Hold(
                source.HeldPixels
                    + (alpha?.HeldPixels ?? 0)
                    + results.Take(i).Sum(result => result?.HeldPixels ?? 0)
                    + (working * source.Pixels.Length)
            );
            FilterImage[] inputs = [.. step.Inputs.Select(Find)];
            RectI part = Intersect(ToPixels(step.Region, matrix), region);
            RectI tile = step is SvgFilterTile { Input: >= 0 } repeated
                ? ToPixels(filter.Steps[repeated.Input].Tile, matrix)
                : region;
            results[i] = Make(step, inputs, source.Area, region, tile).Crop(part);
            for (int before = 0; before < i; before++)
            {
                if (lastUse[before] <= i)
                    results[before] = null;
            }
        }

        Hold(0);
        return results[^1]!.As(linear: false);

        void Hold(long pixels)
        {
            work.FilterPixels += pixels - held;
            held = pixels;
        }

        FilterImage Find(int input) =>
            input switch
            {
                SvgFilter.Source => source,
                SvgFilter.SourceAlpha => alpha ??= new FilterImage(
                    source.Area,
                    Map(source, pixel => new FilterPixel(0, 0, 0, pixel.A)),
                    region,
                    false
                ),
                _ => results[input]!,
            };
    }

    /// <summary>The pixels a rectangle touches.</summary>
    internal static RectI ToPixels(RectD rectangle, in Matrix3x2D matrix)
    {
        // What is a whole number but for rounding must not reach into the next pixel.
        const double Rounding = 1e-6;
        Box box = Box.Of(rectangle, matrix);
        int left = (int)Math.Clamp(Math.Floor(box.Left + Rounding), -Farthest, Farthest),
            top = (int)Math.Clamp(Math.Floor(box.Top + Rounding), -Farthest, Farthest),
            right = (int)Math.Clamp(Math.Ceiling(box.Right - Rounding), left, Farthest),
            bottom = (int)Math.Clamp(Math.Ceiling(box.Bottom - Rounding), top, Farthest);
        return new RectI(left, top, right - left, bottom - top);
    }

    internal static RectI Intersect(RectI a, RectI b)
    {
        int left = Math.Max(a.X, b.X),
            top = Math.Max(a.Y, b.Y);
        return new RectI(
            left,
            top,
            Math.Max(Math.Min(a.Right, b.Right) - left, 0),
            Math.Max(Math.Min(a.Bottom, b.Bottom) - top, 0)
        );
    }

    private FilterImage Make(SvgFilterStep step, FilterImage[] inputs, RectI area, RectI region, RectI tile)
    {
        bool isLinear = step.IsLinear;
        FilterImage First() => inputs[0].As(isLinear);
        FilterImage Second() => inputs[1].As(isLinear);
        FilterImage Result(FilterPixel[] pixels) => new(area, pixels, region, isLinear);
        switch (step)
        {
            case SvgFilterBlend blend:
                return Result(Combine(First(), Second(), (upper, lower) => Blending.Over(lower, upper, blend.Mode)));
            case SvgFilterComposite composite:
                return Result(Combine(First(), Second(), (upper, lower) => Blending.Combine(lower, upper, composite.Operation)));
            case SvgFilterArithmetic arithmetic:
                Vector4 k = arithmetic.Factors;
                return Result(
                    Combine(
                        First(),
                        Second(),
                        (a, b) =>
                        {
                            Vector4 color = (a * b * k.X) + (a * k.Y) + (b * k.Z) + new Vector4(k.W);
                            color = Vector4.Clamp(color, Vector4.Zero, Vector4.One);
                            return Vector4.Min(color, new Vector4(color.W));
                        }
                    )
                );
            case SvgFilterMerge:
                FilterImage merged = Result(new FilterPixel[area.Width * area.Height]);
                foreach (FilterImage layer in inputs)
                {
                    work.CancellationToken.ThrowIfCancellationRequested();
                    merged = Result(Combine(layer.As(isLinear), merged, Over));
                }

                return merged;
            case SvgFilterMatrix values:
                return Result(Recolor(First(), values.Values));
            case SvgFilterTransfer transfer:
                return Result(
                    Map(
                        First(),
                        pixel =>
                        {
                            pixel = pixel.Divide();
                            return new FilterPixel(
                                transfer.Tables[2]?[pixel.B] ?? pixel.B,
                                transfer.Tables[1]?[pixel.G] ?? pixel.G,
                                transfer.Tables[0]?[pixel.R] ?? pixel.R,
                                transfer.Tables[3]?[pixel.A] ?? pixel.A
                            ).Multiply();
                        }
                    )
                );
            case SvgFilterFlood flood:
                var filled = new FilterPixel[area.Width * area.Height];
                Array.Fill(filled, ToPixel(flood.Color).Multiply());
                return new FilterImage(area, filled, region, false);
            case SvgFilterPicture picture:
                return new FilterImage(area, draw(picture.Root, area), region, false);
            case SvgFilterBlur blur:
                return Result(Blur(First(), blur.DeviationX, blur.DeviationY));
            case SvgFilterShadow shadow:
                return MakeShadow(First(), shadow, region);
            case SvgFilterOffset offset:
                return new FilterImage(area, Move(inputs[0], offset.X, offset.Y), region, inputs[0].IsLinear);
            case SvgFilterTile:
                return new FilterImage(area, Repeat(inputs[0], tile), region, inputs[0].IsLinear);
            case SvgFilterConvolve convolve:
                return Result(FilterKernels.Convolve(First(), convolve, work));
            case SvgFilterMorphology morphology:
                return Result(
                    FilterKernels.Spread(
                        First(),
                        morphology.IsDilation,
                        (int)Math.Min(Math.Round(morphology.RadiusX * _scale.X), Farthest),
                        (int)Math.Min(Math.Round(morphology.RadiusY * _scale.Y), Farthest),
                        work
                    )
                );
            case SvgFilterDisplacement displacement:
                return Result(Displace(First(), Second(), displacement));
            case SvgFilterNoise noise:
                return Result(MakeNoise(noise, area, region));
            case SvgFilterLighting lighting:
                FilterPixel color = FilterImage.Convert(ToPixel(lighting.Color), toLinear: true);
                return Result(
                    FilterKernels.Light(
                        inputs[0],
                        lighting with
                        {
                            Light = Place(lighting.Light),
                            Color = isLinear ? new ColorRgba(color.R, color.G, color.B, 255) : lighting.Color,
                        },
                        work
                    )
                );
            default:
                throw new InvalidOperationException($"{step.GetType().Name} has no implementation.");
        }
    }

    private static Vector4 Over(Vector4 upper, Vector4 lower) => upper + (lower * (1 - upper.W));

    private static FilterPixel ToPixel(ColorRgba color) => new(color.B, color.G, color.R, color.A);

    private static FilterPixel[] Map(FilterImage image, Func<FilterPixel, FilterPixel> change)
    {
        var result = new FilterPixel[image.Pixels.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = change(image.Pixels[i]);
        return result;
    }

    private static FilterPixel[] Combine(FilterImage first, FilterImage second, Func<Vector4, Vector4, Vector4> combine)
    {
        var result = new FilterPixel[first.Pixels.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = FilterPixel.From(combine(first.Pixels[i].ToVector(), second.Pixels[i].ToVector()));
        return result;
    }

    private static FilterPixel[] Recolor(FilterImage image, float[] m)
    {
        // The matrix by its columns.
        var red = new Vector4(m[0], m[5], m[10], m[15]);
        var green = new Vector4(m[1], m[6], m[11], m[16]);
        var blue = new Vector4(m[2], m[7], m[12], m[17]);
        var alpha = new Vector4(m[3], m[8], m[13], m[18]);
        var add = new Vector4(m[4], m[9], m[14], m[19]);
        return Map(
            image,
            pixel =>
            {
                Vector4 color = pixel.Divide().ToVector();
                return FilterPixel
                    .From((red * color.X) + (green * color.Y) + (blue * color.Z) + (alpha * color.W) + add)
                    .Multiply();
            }
        );
    }

    private FilterPixel[] Blur(FilterImage image, double x, double y) =>
        FilterBlur.Apply(
            image.Pixels,
            image.Area.Width,
            Math.Min(x * _scale.X, Farthest),
            Math.Min(y * _scale.Y, Farthest),
            work
        );

    private FilterImage MakeShadow(FilterImage image, SvgFilterShadow shadow, RectI region)
    {
        FilterPixel color = ToPixel(shadow.Color);
        if (image.IsLinear)
            color = FilterImage.Convert(color, toLinear: true);
        var blurred = new FilterImage(image.Area, Blur(image, shadow.DeviationX, shadow.DeviationY), region, image.IsLinear);
        Vector4 paint = color.Multiply().ToVector();
        var moved = new FilterImage(image.Area, Move(blurred, shadow.X, shadow.Y), region, image.IsLinear);
        return new FilterImage(
            image.Area,
            Combine(image, moved, (upper, lower) => Over(upper, paint * lower.W)),
            region,
            image.IsLinear
        );
    }

    private FilterPixel[] Move(FilterImage image, double x, double y)
    {
        // By whole pixels, so that nothing gets blurred.
        int right = (int)Math.Clamp(x * _scale.X, -Farthest, Farthest),
            down = (int)Math.Clamp(y * _scale.Y, -Farthest, Farthest),
            width = image.Area.Width,
            height = image.Area.Height;
        var result = new FilterPixel[image.Pixels.Length];
        int count = width - Math.Abs(right);
        if (count <= 0)
            return result;
        for (int row = Math.Max(down, 0); row < Math.Min(height + down, height); row++)
            image.Row(row - down).Slice(Math.Max(-right, 0), count).CopyTo(result.AsSpan((row * width) + Math.Max(right, 0)));
        return result;
    }

    private static FilterPixel[] Repeat(FilterImage image, RectI tile)
    {
        RectI area = image.Area;
        var result = new FilterPixel[image.Pixels.Length];
        if (tile.Width <= 0 || tile.Height <= 0)
            return result;
        for (int y = 0; y < area.Height; y++)
        {
            int fromY = tile.Y + Modulo(area.Y + y - tile.Y, tile.Height) - area.Y;
            if ((uint)fromY >= (uint)area.Height)
                continue;
            ReadOnlySpan<FilterPixel> from = image.Row(fromY);
            for (int x = 0; x < area.Width; x++)
            {
                int fromX = tile.X + Modulo(area.X + x - tile.X, tile.Width) - area.X;
                if ((uint)fromX < (uint)area.Width)
                    result[(y * area.Width) + x] = from[fromX];
            }
        }

        return result;

        static int Modulo(int value, int size) => ((value % size) + size) % size;
    }

    private FilterPixel[] Displace(FilterImage image, FilterImage map, SvgFilterDisplacement step)
    {
        int width = image.Area.Width,
            height = image.Area.Height;
        double scaleX = step.Scale * _scale.X,
            scaleY = step.Scale * _scale.Y;
        var result = new FilterPixel[image.Pixels.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                FilterPixel pixel = map.Pixels[(y * width) + x].Divide();
                double fromX = Math.Round(x + (((pixel.Channel(step.ChannelX) / 255d) - 0.5) * scaleX)),
                    fromY = Math.Round(y + (((pixel.Channel(step.ChannelY) / 255d) - 0.5) * scaleY));
                if (fromX >= 0 && fromX < width && fromY >= 0 && fromY < height)
                    result[(y * width) + x] = image.Pixels[((int)fromY * width) + (int)fromX];
            }
        }

        return result;
    }

    private FilterPixel[] MakeNoise(SvgFilterNoise step, RectI area, RectI region)
    {
        var result = new FilterPixel[area.Width * area.Height];
        if (!Matrices.TryInvert(matrix, out Matrix3x2D toUser))
            return result;
        var noise = new FilterNoise(step, region.Width, region.Height);
        for (int y = 0; y < area.Height; y++)
        {
            work.Charge(area.Width * 32L * (step.Octaves + 1));
            for (int x = 0; x < area.Width; x++)
            {
                (int left, int top) = (area.X + x, area.Y + y);
                PointD at = toUser.Transform(new PointD(left, top));
                var color = new Vector4(Get(0), Get(1), Get(2), Get(3));
                result[(y * area.Width) + x] = FilterPixel.From(color).Multiply();

                float Get(int channel) => noise.Get(channel, at.X, at.Y, left - region.X, top - region.Y);
            }
        }

        return result;
    }

    // The light where it is among the pixels.
    private SvgLight Place(SvgLight light)
    {
        if (light is not SvgPointLight point)
            return light;
        double depth = Math.Sqrt(((_scale.X * _scale.X) + (_scale.Y * _scale.Y)) / 2);
        PointD at = matrix.Transform(new PointD(point.X, point.Y));
        if (light is not SvgSpotLight spot)
            return new SvgPointLight(at.X, at.Y, point.Z * depth);
        PointD to = matrix.Transform(new PointD(spot.AtX, spot.AtY));
        return spot with { X = at.X, Y = at.Y, Z = spot.Z * depth, AtX = to.X, AtY = to.Y, AtZ = spot.AtZ * depth };
    }
}
