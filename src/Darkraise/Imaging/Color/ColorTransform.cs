using System.Runtime.InteropServices;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Color;

public enum PixelLayout : byte
{
    Bgra8Straight,
    Bgra16Straight,
}

public readonly record struct ColorTransformKey(ColorProfileId From, ColorProfileId To, PixelLayout Layout);

/// <summary>The arithmetic <see cref="ColorTransform.Create"/> chose for a pair of profiles and formats.</summary>
internal enum ColorTransformPath
{
    /// <summary>Source curves, one 3×3 matrix, target curves: two matrix RGB profiles at integer depths.</summary>
    Matrix,

    /// <summary>A table over the 8-bit source cube, built once with the precise path.</summary>
    Fast8,

    /// <summary>The linked stages in 32-bit float for every pixel.</summary>
    Precise,
}

/// <summary>
/// Converts pixels from one profile and pixel format to another. A transform is immutable: one instance serves any
/// number of threads.
/// </summary>
public sealed class ColorTransform
{
    private const int BandPixels = 256;

    private readonly Matrix3 _srcToDst; // source-linear -> dest-linear
    private readonly PixelLayout _layout;
    private readonly ToneCurveSet _from;
    private readonly ToneCurveSet _to;

    // Set by Create for everything but the two layouts the loops of Transform were written for.
    private readonly Packing? _source;
    private readonly Packing? _target;
    private readonly IccPipeline? _pipeline;

    internal ColorTransform(Matrix3 srcToDst, bool isIdentity, PixelLayout layout, ToneCurveSet from, ToneCurveSet to)
    {
        _srcToDst = srcToDst;
        IsIdentity = isIdentity;
        _layout = layout;
        _from = from;
        _to = to;
    }

    private ColorTransform(Matrix3 srcToDst, bool isIdentity, ToneCurveSet from, ToneCurveSet to, Packing source, Packing target)
        : this(srcToDst, isIdentity, default, from, to)
    {
        _source = source;
        _target = target;
    }

    private ColorTransform(IccPipeline pipeline, FastTable8? table, Packing source, Packing target)
        : this(Matrix3.Identity, isIdentity: false, default, ToneCurveSet.Srgb, ToneCurveSet.Srgb)
    {
        _pipeline = pipeline;
        Table = table;
        _source = source;
        _target = target;
        Path = table is null ? ColorTransformPath.Precise : ColorTransformPath.Fast8;
    }

    /// <summary>
    /// True when the two profiles and the two formats are the same, so a caller can leave the pixels as they are
    /// instead of running them through <see cref="Transform"/>.
    /// </summary>
    public bool IsIdentity { get; }

    /// <summary>The path <see cref="Create"/> chose.</summary>
    internal ColorTransformPath Path { get; }

    /// <summary>The table of the fast 8-bit path; null on the other two.</summary>
    internal FastTable8? Table { get; }

    /// <summary>
    /// Builds the transform between two profiles for pixels in the two formats. Two matrix RGB profiles at 8 or 16
    /// bits convert through their curves and one matrix, unless the intent or black point compensation would change
    /// the result; any other pair converts through the linked profiles, from a table over the source cube when both
    /// formats are 8-bit and stage by stage in 32-bit float otherwise, where a float target keeps values outside its
    /// range.
    /// </summary>
    /// <param name="source">The profile of the pixels to convert.</param>
    /// <param name="sourceFormat">Their format, whose colour model is that of <paramref name="source"/>.</param>
    /// <param name="target">The profile to convert to.</param>
    /// <param name="targetFormat">The format to write, whose colour model is that of <paramref name="target"/>.</param>
    /// <param name="options">The intent and black point compensation; the defaults when null.</param>
    /// <exception cref="ArgumentException">A format's colour model is not its profile's colour space.</exception>
    /// <exception cref="UnsupportedFormatException">
    /// A profile has no path for its side under the intent: see <see cref="ColorProfile.CanBeSource"/> and
    /// <see cref="ColorProfile.CanBeTarget"/>.
    /// </exception>
    /// <exception cref="NotSupportedException">A format is one colour conversion does not handle.</exception>
    public static ColorTransform Create(
        ColorProfile source,
        PixelFormat sourceFormat,
        ColorProfile target,
        PixelFormat targetFormat,
        ColorConversionOptions? options = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        options ??= ColorConversionOptions.Default;
        Packing from = Packing.Of(sourceFormat, source, nameof(sourceFormat));
        Packing to = Packing.Of(targetFormat, target, nameof(targetFormat));

        if (!from.IsFloat && !to.IsFloat && TakesMatrixPath(source, target, options))
        {
            bool same = source.Id == target.Id;
            Matrix3 srcToDst = same ? Matrix3.Identity : target.RgbToXyz.Inverse().Multiply(source.RgbToXyz);
            bool identity = same && sourceFormat == targetFormat;
            if (sourceFormat == targetFormat && sourceFormat == PixelFormat.Bgra8)
                return new ColorTransform(srcToDst, identity, PixelLayout.Bgra8Straight, source.Trc, target.Trc);
            if (sourceFormat == targetFormat && sourceFormat == PixelFormat.Bgra16)
                return new ColorTransform(srcToDst, identity, PixelLayout.Bgra16Straight, source.Trc, target.Trc);
            return new ColorTransform(srcToDst, identity, source.Trc, target.Trc, from, to);
        }

        IccPipeline pipeline = IccLink.Build(source, target, options.Intent, options.BlackPointCompensation);
        bool bytes = from.Sample == SampleType.UInt8 && to.Sample == SampleType.UInt8;
        return new ColorTransform(pipeline, bytes ? FastTable8.Build(pipeline) : null, from, to);
    }

    /// <summary>
    /// Converts <paramref name="pixelCount"/> pixels of the source format into the target format. Alpha is carried
    /// across: a target with alpha gets the source's, or the maximum when the source has none.
    /// </summary>
    /// <param name="source">The pixels to convert, one after another.</param>
    /// <param name="destination">Receives the converted pixels.</param>
    /// <param name="pixelCount">How many pixels to convert.</param>
    // On the matrix path each channel is decoded through the SOURCE profile's transfer curve and re-encoded through
    // the DESTINATION's — the two are not the same curve, and using one for both cancels out in a round trip while
    // being wrong in each single direction. Identity is a straight copy the caller (Stage 5 export) can skip entirely.
    public void Transform(ReadOnlySpan<byte> source, Span<byte> destination, int pixelCount)
    {
        if (_source is { } from && _target is { } to)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(pixelCount);
            if (source.Length < (long)pixelCount * from.Stride)
                throw new ArgumentException("The source holds fewer than pixelCount pixels.", nameof(source));
            if (destination.Length < (long)pixelCount * to.Stride)
                throw new ArgumentException("The destination holds fewer than pixelCount pixels.", nameof(destination));
            if (Table is not null)
                TransformFast(Table, from, to, source, destination, pixelCount);
            else if (_pipeline is not null)
                TransformPrecise(_pipeline, from, to, source, destination, pixelCount);
            else
                TransformMatrix(from, to, source, destination, pixelCount);
            return;
        }

        if (_layout == PixelLayout.Bgra8Straight)
            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 4;
                float b = _from.Blue.ToLinear(source[o] / 255f),
                    g = _from.Green.ToLinear(source[o + 1] / 255f),
                    r = _from.Red.ToLinear(source[o + 2] / 255f);
                _srcToDst.Apply(r, g, b, out float or, out float og, out float ob);
                destination[o] = Depth8.FromUnit(_to.Blue.FromLinear(Clamp01(ob)));
                destination[o + 1] = Depth8.FromUnit(_to.Green.FromLinear(Clamp01(og)));
                destination[o + 2] = Depth8.FromUnit(_to.Red.FromLinear(Clamp01(or)));
                destination[o + 3] = source[o + 3];
            }
        else
        {
            var s = MemoryMarshal.Cast<byte, ushort>(source);
            var d = MemoryMarshal.Cast<byte, ushort>(destination);
            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 4;
                float b = _from.Blue.ToLinear(s[o] / 65535f),
                    g = _from.Green.ToLinear(s[o + 1] / 65535f),
                    r = _from.Red.ToLinear(s[o + 2] / 65535f);
                _srcToDst.Apply(r, g, b, out float or, out float og, out float ob);
                d[o] = Depth16.FromUnit(_to.Blue.FromLinear(Clamp01(ob)));
                d[o + 1] = Depth16.FromUnit(_to.Green.FromLinear(Clamp01(og)));
                d[o + 2] = Depth16.FromUnit(_to.Red.FromLinear(Clamp01(or)));
                d[o + 3] = s[o + 3];
            }
        }
    }

    private static float Clamp01(float v) =>
        v < 0f ? 0f
        : v > 1f ? 1f
        : v;

    // The matrix path as it has always been computed, and only that: both profiles are matrix RGB, and neither the
    // intent nor black point compensation would change a value. Compensation changes nothing between equal black
    // points, where the link adds no scaling, and between two that are black: detection goes through Lab in 32-bit
    // float, so a profile whose black is zero reads a few parts in a thousand million.
    private static bool TakesMatrixPath(ColorProfile source, ColorProfile target, ColorConversionOptions options)
    {
        if (!source.IsMatrixShaper || !target.IsMatrixShaper)
            return false;
        IccProfileData targetData = IccLink.DataOf(target);
        if (options.Intent == RenderingIntent.AbsoluteColorimetric)
            return IccLink.MediaWhitePoint(IccLink.DataOf(source)) == IccLink.MediaWhitePoint(targetData);
        if (!IccLink.Compensates(targetData, options.Intent, options.BlackPointCompensation))
            return true;
        var blackIn = IccBlackPoint.Detect(source, options.Intent);
        var blackOut = IccBlackPoint.DetectDestination(target, options.Intent);
        return blackIn == blackOut || (IsBlack(blackIn) && IsBlack(blackOut));
    }

    // Below the light of the first 16-bit level of an sRGB-encoded channel (1.2e-6).
    private static bool IsBlack((double X, double Y, double Z) point) =>
        Math.Abs(point.X) < 1.0e-6 && Math.Abs(point.Y) < 1.0e-6 && Math.Abs(point.Z) < 1.0e-6;

    // The arithmetic of the two loops above for the other 8-bit and 16-bit RGB layouts.
    private void TransformMatrix(Packing from, Packing to, ReadOnlySpan<byte> source, Span<byte> destination, int pixelCount)
    {
        for (int i = 0; i < pixelCount; i++)
        {
            ReadOnlySpan<byte> s = source.Slice(i * from.Stride, from.Stride);
            Span<byte> d = destination.Slice(i * to.Stride, to.Stride);
            float r = _from.Red.ToLinear(from.ReadUnit(s, from.Order[0])),
                g = _from.Green.ToLinear(from.ReadUnit(s, from.Order[1])),
                b = _from.Blue.ToLinear(from.ReadUnit(s, from.Order[2]));
            _srcToDst.Apply(r, g, b, out float or, out float og, out float ob);
            to.WriteUnit(d, to.Order[0], _to.Red.FromLinear(Clamp01(or)));
            to.WriteUnit(d, to.Order[1], _to.Green.FromLinear(Clamp01(og)));
            to.WriteUnit(d, to.Order[2], _to.Blue.FromLinear(Clamp01(ob)));
            if (to.Alpha >= 0)
                to.WriteAlpha(d, from.Alpha >= 0 ? from.ReadAlpha(s) : (ushort)65535);
        }
    }

    private static void TransformFast(
        FastTable8 table,
        Packing from,
        Packing to,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int pixelCount
    )
    {
        table.Transform(source, from.Stride, from.Order, destination, to.Stride, to.Order, pixelCount);
        if (to.Alpha < 0)
            return;
        for (int i = 0; i < pixelCount; i++)
            destination[(i * to.Stride) + to.Alpha] = from.Alpha >= 0 ? source[(i * from.Stride) + from.Alpha] : (byte)255;
    }

    private static void TransformPrecise(
        IccPipeline pipeline,
        Packing from,
        Packing to,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int pixelCount
    )
    {
        Span<float> device = stackalloc float[BandPixels * from.Channels];
        Span<float> result = stackalloc float[BandPixels * to.Channels];
        Span<float> alpha = stackalloc float[BandPixels];
        for (int start = 0; start < pixelCount; start += BandPixels)
        {
            int count = Math.Min(BandPixels, pixelCount - start);
            from.Decode(source.Slice(start * from.Stride, count * from.Stride), device, alpha, count);
            pipeline.Evaluate(device, result, count);
            to.Encode(result, alpha, destination.Slice(start * to.Stride, count * to.Stride), count);
        }
    }

    // Where a format keeps each of its profile's channels and its alpha. Order is in samples, not bytes.
    private sealed class Packing
    {
        private Packing(PixelFormat format, int channels)
        {
            Sample = format.SampleType;
            Channels = channels;
            Order = new int[channels];
            for (int i = 0; i < channels; i++)
                Order[i] = format.ChannelOrder == ChannelOrder.Bgr ? channels - 1 - i : i;
            Alpha = format.AlphaMode == AlphaMode.None ? -1 : channels;
            SampleBytes = format.SampleType switch
            {
                SampleType.UInt8 => 1,
                SampleType.UInt16 => 2,
                _ => 4,
            };
            Stride = format.BytesPerPixel(0);
        }

        public SampleType Sample { get; }

        public bool IsFloat => Sample == SampleType.Float32;

        public int Channels { get; }

        /// <summary>The sample within a pixel of each of the profile's channels.</summary>
        public int[] Order { get; }

        /// <summary>The sample that holds alpha, or -1.</summary>
        public int Alpha { get; }

        public int SampleBytes { get; }

        /// <summary>A pixel's bytes.</summary>
        public int Stride { get; }

        public static Packing Of(PixelFormat format, ColorProfile profile, string parameterName)
        {
            ColorModel model = profile.ColorSpace switch
            {
                ColorSpaceClass.Gray => ColorModel.Gray,
                ColorSpaceClass.Cmyk => ColorModel.Cmyk,
                ColorSpaceClass.Lab => ColorModel.Lab,
                _ => ColorModel.Rgb,
            };
            if (format.ColorModel != model)
            {
                throw new ArgumentException(
                    $"The format {format} holds {format.ColorModel} pixels and the profile is a {profile.ColorSpace} profile.",
                    parameterName
                );
            }

            // Lab and XYZ have their own integer encodings, which a plain division by the maximum does not give.
            bool encoded =
                profile.ColorSpace is ColorSpaceClass.Lab or ColorSpaceClass.Xyz && format.SampleType != SampleType.Float32;
            if (
                encoded
                || format.SampleType == SampleType.Float16
                || format.AlphaMode == AlphaMode.Premultiplied
                || format.AlphaFirst
                || format.Inverted
            )
            {
                throw new NotSupportedException($"Colour conversion does not handle the pixel format {format}.");
            }
            return new Packing(
                format,
                model == ColorModel.Gray ? 1
                    : model == ColorModel.Cmyk ? 4
                    : 3
            );
        }

        public float ReadUnit(ReadOnlySpan<byte> pixel, int sample) =>
            SampleBytes == 1 ? pixel[sample] / 255f : MemoryMarshal.Read<ushort>(pixel[(sample * 2)..]) / 65535f;

        public void WriteUnit(Span<byte> pixel, int sample, float unit)
        {
            if (SampleBytes == 1)
                pixel[sample] = Depth8.FromUnit(unit);
            else
                MemoryMarshal.Write(pixel[(sample * 2)..], Depth16.FromUnit(unit));
        }

        /// <summary>A pixel's alpha at 16 bits.</summary>
        public ushort ReadAlpha(ReadOnlySpan<byte> pixel) =>
            SampleBytes == 1 ? Depth16.From8(pixel[Alpha]) : MemoryMarshal.Read<ushort>(pixel[(Alpha * 2)..]);

        public void WriteAlpha(Span<byte> pixel, ushort alpha)
        {
            if (SampleBytes == 1)
                pixel[Alpha] = Depth16.To8(alpha);
            else
                MemoryMarshal.Write(pixel[(Alpha * 2)..], alpha);
        }

        /// <summary>
        /// A band's colour channels in the profile's order, integers divided by their maximum, and its alpha in 0..1
        /// (1 where the format has none).
        /// </summary>
        public void Decode(ReadOnlySpan<byte> pixels, Span<float> device, Span<float> alpha, int count)
        {
            int samples = Stride / SampleBytes;
            for (int pixel = 0; pixel < count; pixel++)
            {
                int at = pixel * samples;
                for (int i = 0; i < Channels; i++)
                    device[(pixel * Channels) + i] = Read(pixels, at + Order[i]);
                alpha[pixel] = Alpha >= 0 ? Read(pixels, at + Alpha) : 1f;
            }
        }

        /// <summary>The reverse of <see cref="Decode"/>: integers are clamped and rounded half to even, floats kept.</summary>
        public void Encode(ReadOnlySpan<float> device, ReadOnlySpan<float> alpha, Span<byte> pixels, int count)
        {
            int samples = Stride / SampleBytes;
            for (int pixel = 0; pixel < count; pixel++)
            {
                int at = pixel * samples;
                for (int i = 0; i < Channels; i++)
                    Write(pixels, at + Order[i], device[(pixel * Channels) + i]);
                if (Alpha >= 0)
                    Write(pixels, at + Alpha, alpha[pixel]);
            }
        }

        private float Read(ReadOnlySpan<byte> pixels, int sample) =>
            Sample switch
            {
                SampleType.UInt8 => pixels[sample] / 255f,
                SampleType.UInt16 => MemoryMarshal.Read<ushort>(pixels[(sample * 2)..]) / 65535f,
                _ => MemoryMarshal.Read<float>(pixels[(sample * 4)..]),
            };

        private void Write(Span<byte> pixels, int sample, float value)
        {
            switch (Sample)
            {
                case SampleType.UInt8:
                    pixels[sample] = (byte)Level(value, 255f);
                    break;
                case SampleType.UInt16:
                    MemoryMarshal.Write(pixels[(sample * 2)..], (ushort)Level(value, 65535f));
                    break;
                default:
                    MemoryMarshal.Write(pixels[(sample * 4)..], value);
                    break;
            }
        }

        // A NaN fails both comparisons and reads as zero.
        private static float Level(float value, float max)
        {
            float level = MathF.Round(value * max);
            return level >= max ? max
                : level > 0f ? level
                : 0f;
        }
    }
}
