using System.Runtime.InteropServices;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Color;

/// <summary>What <see cref="ColorEngine.GetTransform"/> caches a transform under.</summary>
/// <param name="From">The profile of the pixels to convert.</param>
/// <param name="To">The profile to convert to.</param>
/// <param name="Format">The format of the pixels, before and after.</param>
public readonly record struct ColorTransformKey(ColorProfileId From, ColorProfileId To, PixelFormat Format);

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
    private readonly bool _wide; // which of Transform's own two loops runs: Bgra16 when true, Bgra8 otherwise
    private readonly ToneCurveSet _from;
    private readonly ToneCurveSet _to;

    // Set by Create for everything but the two layouts the loops of Transform were written for.
    private readonly PixelCodec? _source;
    private readonly PixelCodec? _target;
    private readonly IccPipeline? _pipeline;

    // The same arithmetic as tables, where Create could build them; the loops over the curves stay for the rest.
    private readonly MatrixTable8? _matrixTable;
    private readonly GridTable16? _gridTable;

    private ColorTransform(Matrix3 srcToDst, bool isIdentity, bool wide, ToneCurveSet from, ToneCurveSet to)
    {
        _srcToDst = srcToDst;
        IsIdentity = isIdentity;
        _wide = wide;
        _from = from;
        _to = to;
    }

    private ColorTransform(
        Matrix3 srcToDst,
        bool isIdentity,
        ToneCurveSet from,
        ToneCurveSet to,
        PixelCodec source,
        PixelCodec target,
        MatrixTable8? table
    )
        : this(srcToDst, isIdentity, wide: false, from, to)
    {
        _source = source;
        _target = target;
        _matrixTable = table;
    }

    private ColorTransform(IccPipeline pipeline, FastTable8? table, PixelCodec source, PixelCodec target)
        : this(Matrix3.Identity, isIdentity: false, wide: false, ToneCurveSet.Srgb, ToneCurveSet.Srgb)
    {
        _pipeline = pipeline;
        Table = table;
        _source = source;
        _target = target;
        Path = table is null ? ColorTransformPath.Precise : ColorTransformPath.Fast8;
        if (table is null && !target.IsFloat)
            _gridTable = GridTable16.Build(pipeline);
    }

    /// <summary>
    /// True when the two profiles and the two formats are the same, so a caller can leave the pixels as they are
    /// instead of running them through <see cref="Transform"/>.
    /// </summary>
    public bool IsIdentity { get; }

    /// <summary>The path <see cref="Create"/> chose.</summary>
    internal ColorTransformPath Path { get; }

    /// <summary>True when the matrix or the precise path runs from tables.</summary>
    internal bool IsCompiled => _matrixTable is not null || _gridTable is not null;

    /// <summary>The table of the fast 8-bit path; null on the other two.</summary>
    internal FastTable8? Table { get; }

    /// <summary>
    /// Builds the transform between two profiles for pixels in the two formats. Two matrix RGB profiles at 8 or 16
    /// bits convert through their curves and one matrix, unless the intent or black point compensation would change
    /// the result; any other pair converts through the linked profiles, from a table over the source cube when both
    /// formats are 8-bit and stage by stage in 32-bit float otherwise, where a float target keeps values outside its
    /// range.
    /// </summary>
    /// <remarks>
    /// A format is interleaved, at any sample type, with its channels in any order and its alpha absent, straight or
    /// premultiplied, first or last. A gray, RGB or CMYK sample is a float in 0 to 1 or an integer over its range, and
    /// an inverted CMYK format stores one minus the ink. Lab samples are L, a and b as floats, or the ICC encodings:
    /// at 8 bits L is the sample times 100/255 and a and b are the sample minus 128; at 16 bits L is the sample times
    /// 100/65535 and a and b are the sample divided by 257, minus 128. An XYZ profile pairs with an RGB-model format
    /// holding X, Y and Z as floats, or at 16 bits as the sample divided by 32768.
    /// </remarks>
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
    /// <exception cref="NotSupportedException">An XYZ profile is paired with an 8-bit format.</exception>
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
        PixelCodec from = PixelCodec.Of(sourceFormat, source, nameof(sourceFormat));
        PixelCodec to = PixelCodec.Of(targetFormat, target, nameof(targetFormat));

        if (!from.IsFloat && !to.IsFloat && TakesMatrixPath(source, target, options))
        {
            bool same = source.Id == target.Id;
            Matrix3 srcToDst = same ? Matrix3.Identity : target.RgbToXyz.Inverse().Multiply(source.RgbToXyz);
            bool identity = same && sourceFormat == targetFormat;
            // A premultiplied sample is no level of the curve once it is divided by its alpha.
            bool levels =
                from.Sample == SampleType.UInt8 && to.Sample == SampleType.UInt8 && !from.Premultiplied && !to.Premultiplied;
            MatrixTable8? table = levels && !identity ? MatrixTable8.Build(source.Trc, srcToDst, target.Trc) : null;
            if (table is null && sourceFormat == targetFormat && sourceFormat == PixelFormat.Bgra8)
                return new ColorTransform(srcToDst, identity, wide: false, source.Trc, target.Trc);
            if (sourceFormat == targetFormat && sourceFormat == PixelFormat.Bgra16)
                return new ColorTransform(srcToDst, identity, wide: true, source.Trc, target.Trc);
            return new ColorTransform(srcToDst, identity, source.Trc, target.Trc, from, to, table);
        }

        IccPipeline pipeline = IccLink.Build(source, target, options.Intent, options.BlackPointCompensation);
        bool bytes = from.Sample == SampleType.UInt8 && to.Sample == SampleType.UInt8;
        return new ColorTransform(pipeline, bytes ? FastTable8.Build(pipeline, from, to) : null, from, to);
    }

    /// <summary>
    /// Converts <paramref name="pixelCount"/> pixels of the source format into the target format. Alpha is carried
    /// across: a target with alpha gets the source's with its depth scaled, or the maximum when the source has none.
    /// A premultiplied source's colour is divided by its alpha before the conversion (a pixel of alpha 0 has colour
    /// 0), and a premultiplied target's is multiplied by it afterwards.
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
            else if (_gridTable is not null && IsPlain16(from) && IsPlain16(to))
                TransformGrid(_gridTable, from, to, source, destination, pixelCount);
            else if (_pipeline is not null)
                TransformPrecise(_pipeline, from, to, source, destination, pixelCount);
            else if (_matrixTable is not null)
                TransformMatrixTable(_matrixTable, from, to, source, destination, pixelCount);
            else
                TransformMatrix(from, to, source, destination, pixelCount);
            return;
        }

        if (!_wide)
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

    // The arithmetic of the two loops above for the other 8-bit and 16-bit RGB layouts. A float multiplied by one is
    // itself, so a format without premultiplied alpha gets the bytes it always got.
    private void TransformMatrix(
        PixelCodec from,
        PixelCodec to,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int pixelCount
    )
    {
        for (int i = 0; i < pixelCount; i++)
        {
            ReadOnlySpan<byte> s = source.Slice(i * from.Stride, from.Stride);
            Span<byte> d = destination.Slice(i * to.Stride, to.Stride);
            ushort alpha = from.Alpha >= 0 ? from.ReadAlpha(s) : (ushort)65535;
            float unit = alpha / 65535f;
            float r = from.ReadUnit(s, from.Order[0]),
                g = from.ReadUnit(s, from.Order[1]),
                b = from.ReadUnit(s, from.Order[2]);
            if (from.Premultiplied)
            {
                r = alpha == 0 ? 0f : Clamp01(r / unit);
                g = alpha == 0 ? 0f : Clamp01(g / unit);
                b = alpha == 0 ? 0f : Clamp01(b / unit);
            }
            _srcToDst.Apply(
                _from.Red.ToLinear(r),
                _from.Green.ToLinear(g),
                _from.Blue.ToLinear(b),
                out float or,
                out float og,
                out float ob
            );
            float scale = to.Premultiplied ? unit : 1f;
            to.WriteUnit(d, to.Order[0], _to.Red.FromLinear(Clamp01(or)) * scale);
            to.WriteUnit(d, to.Order[1], _to.Green.FromLinear(Clamp01(og)) * scale);
            to.WriteUnit(d, to.Order[2], _to.Blue.FromLinear(Clamp01(ob)) * scale);
            if (to.Alpha >= 0)
                to.WriteAlpha(d, alpha);
        }
    }

    private static void TransformFast(
        FastTable8 table,
        PixelCodec from,
        PixelCodec to,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int pixelCount
    )
    {
        if (from.Premultiplied)
        {
            Span<byte> straight = stackalloc byte[BandPixels * from.Stride];
            for (int start = 0; start < pixelCount; start += BandPixels)
            {
                int count = Math.Min(BandPixels, pixelCount - start);
                from.Straighten(source.Slice(start * from.Stride, count * from.Stride), straight, count);
                Span<byte> band = destination.Slice(start * to.Stride, count * to.Stride);
                table.Transform(straight, from.Stride, from.Order, band, to.Stride, to.Order, count);
            }
        }
        else
        {
            table.Transform(source, from.Stride, from.Order, destination, to.Stride, to.Order, pixelCount);
        }

        CarryAlpha8(from, to, source, destination, pixelCount);
        if (to.Premultiplied)
            to.Premultiply(destination, pixelCount);
    }

    private static void TransformMatrixTable(
        MatrixTable8 table,
        PixelCodec from,
        PixelCodec to,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int pixelCount
    )
    {
        table.Transform(source, from.Stride, from.Order, destination, to.Stride, to.Order, pixelCount);
        CarryAlpha8(from, to, source, destination, pixelCount);
    }

    private static void CarryAlpha8(
        PixelCodec from,
        PixelCodec to,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int pixelCount
    )
    {
        if (to.Alpha < 0)
            return;
        for (int i = 0; i < pixelCount; i++)
            destination[(i * to.Stride) + to.Alpha] = from.Alpha >= 0 ? source[(i * from.Stride) + from.Alpha] : (byte)255;
    }

    private static bool IsPlain16(PixelCodec codec) => codec.Sample == SampleType.UInt16 && !codec.Premultiplied;

    private static void TransformGrid(
        GridTable16 table,
        PixelCodec from,
        PixelCodec to,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int pixelCount
    )
    {
        ReadOnlySpan<ushort> samples = MemoryMarshal.Cast<byte, ushort>(source);
        Span<ushort> results = MemoryMarshal.Cast<byte, ushort>(destination);
        int sourceStride = from.Stride / 2;
        int targetStride = to.Stride / 2;
        table.Transform(samples, sourceStride, from.Order, results, targetStride, to.Order, pixelCount);
        if (to.Alpha < 0)
            return;
        for (int i = 0; i < pixelCount; i++)
            results[(i * targetStride) + to.Alpha] = from.Alpha >= 0 ? samples[(i * sourceStride) + from.Alpha] : ushort.MaxValue;
    }

    private void TransformPrecise(
        IccPipeline pipeline,
        PixelCodec from,
        PixelCodec to,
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
            if (_gridTable is not null)
                _gridTable.Transform(device, result, count);
            else
                pipeline.Evaluate(device, result, count);
            to.Encode(result, alpha, destination.Slice(start * to.Stride, count * to.Stride), count);
        }
    }
}
