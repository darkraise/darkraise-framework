using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color.Icc;

public sealed class CurveTablesTests
{
    public static readonly TheoryData<string> Curves = ["srgb", "gamma 1", "gamma 2.2", "gamma 3", "sampled", "stored srgb"];

    [Theory]
    [MemberData(nameof(Curves))]
    public void The_levels_are_the_curves_own(string name)
    {
        var (levels, _, curve) = Of(name);
        Assert.NotNull(levels);
        foreach (float value in Values())
        {
            byte level = CurveLevels8.At(levels, levels, levels, Vector128.Create(value)).Second;
            Assert.True(level == Depth8.FromUnit(curve(value)), $"{name} at {value:G9}: {level} for {curve(value) * 255f}");
        }
    }

    [Theory]
    [MemberData(nameof(Curves))]
    public void The_values_are_within_half_a_16_bit_level(string name)
    {
        var (_, values, curve) = Of(name);
        Assert.NotNull(values);
        foreach (float value in Values())
        {
            float got = CurveValues.At(values, values, values, Vector128.Create(value))[2];
            float exact = Math.Clamp(curve(value), 0f, 1f);
            Assert.True(Math.Abs(got - exact) * 65535f <= 0.51f, $"{name} at {value:G9}: {got} for {exact}");
        }
    }

    [Fact]
    public void Not_a_number_reads_as_black()
    {
        CurveLevels8 levels = CurveTables.Levels(SrgbToneCurve.Instance)!;
        CurveValues values = CurveTables.Values(SrgbToneCurve.Instance)!;
        var nan = Vector128.Create(float.NaN);
        Assert.Equal((0, 0, 0), CurveLevels8.At(levels, levels, levels, nan));
        Assert.Equal(0f, CurveValues.At(values, values, values, nan)[0], tolerance: 1e-9f);
    }

    // A curve that is flat and then jumps has no inverse to interpolate, and one that falls has no levels in order.
    [Fact]
    public void A_curve_without_a_table_is_refused()
    {
        var step = new float[TabulatedToneCurve.Samples + 1];
        Array.Fill(step, 0.3f, 1000, 4000);
        Array.Fill(step, 1f, 5000, step.Length - 5000);
        Assert.Null(CurveTables.Values(new TabulatedToneCurve(step)));

        IccCurve falling = IccCurve.Parametric(1, [1, -1, 1, 0, 0, 0, 0]);
        Assert.Null(CurveTables.Levels(falling));
    }

    [Fact]
    public void A_curves_tables_are_built_once()
    {
        var curve = new GammaToneCurve(1.8f);
        Assert.Same(CurveTables.Levels(curve), CurveTables.Levels(curve));
        Assert.Same(CurveTables.Values(curve), CurveTables.Values(curve));
    }

    // Which conversions run from tables: 8-bit matrix ones without premultiplied alpha, and 16-bit ones from a table
    // profile in an XYZ connection space to a matrix profile. The others keep the loops over the curves.
    [Theory]
    [InlineData("rgb-lut16.icc", "Rgb16", "Rgb16", true)]
    [InlineData("rgb-lut16.icc", "RgbF32", "Rgb16", true)]
    [InlineData("rgb-lut16.icc", "Rgb16", "RgbF32", false)]
    [InlineData("cmyk-lut16.icc", "Cmyk16", "Rgb16", false)]
    [InlineData("builtin-adobe-rgb.icc", "Rgb8", "Bgra8", true)]
    [InlineData("builtin-adobe-rgb.icc", "Rgb16", "Rgb16", false)]
    public void Create_compiles_what_qualifies(string profile, string source, string target, bool compiled)
    {
        ColorTransform transform = ColorTransform.Create(Parsed(profile), Format(source), ColorProfile.SRgb, Format(target));
        Assert.Equal(compiled, transform.IsCompiled);
        Assert.False(ColorTransform.Create(ColorProfile.SRgb, Format("Rgb8"), ColorProfile.SRgb, Format("Rgb8")).IsCompiled);
    }

    // One colour gives one result: through the 16-bit loop, through floats, and with alpha on either side.
    [Fact]
    public void A_compiled_conversion_gives_a_colour_the_same_result_in_every_layout()
    {
        ColorProfile profile = Parsed("rgb-lut16.icc");
        ushort[] rgb = [0, 0, 0, 65535, 65535, 65535, 1234, 40000, 61111, 30000, 200, 65534];
        ushort[] plain = Converted<ushort, ushort>(profile, "Rgb16", "Rgb16", rgb);
        Assert.Equal(plain, Converted<float, ushort>(profile, "RgbF32", "Rgb16", [.. rgb.Select(v => v / 65535f)]));

        ushort[] rgba = [.. rgb.Chunk(3).SelectMany((c, i) => (ushort[])[.. c, (ushort)(i * 9000)])];
        ushort[] withAlpha = Converted<ushort, ushort>(profile, "Rgba16", "Rgba16", rgba);
        Assert.Equal(plain, withAlpha.Chunk(4).SelectMany(c => c.Take(3)));
        Assert.Equal([0, 9000, 18000, 27000], withAlpha.Chunk(4).Select(c => (int)c[3]));
        Assert.All(Converted<ushort, ushort>(profile, "Rgb16", "Rgba16", rgb).Chunk(4), c => Assert.Equal(65535, c[3]));
    }

    private static TOut[] Converted<TIn, TOut>(ColorProfile profile, string from, string to, TIn[] samples)
        where TIn : unmanaged
        where TOut : unmanaged
    {
        PixelFormat source = Format(from),
            target = Format(to);
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(samples.AsSpan());
        int pixels = bytes.Length / source.BytesPerPixel(0);
        var result = new byte[pixels * target.BytesPerPixel(0)];
        ColorTransform.Create(profile, source, ColorProfile.SRgb, target).Transform(bytes, result, pixels);
        return MemoryMarshal.Cast<byte, TOut>(result).ToArray();
    }

    private static ColorProfile Parsed(string file) => ColorProfile.Parse(IccCorpus.ReadFile("cases/profiles/" + file));

    private static PixelFormat Format(string name) =>
        name switch
        {
            "Rgb8" => PixelFormat.Rgb8,
            "Bgra8" => PixelFormat.Bgra8,
            "Rgb16" => PixelFormat.Rgb16,
            "Rgba16" => PixelFormat.Rgba16,
            "Cmyk16" => PixelFormat.Cmyk16,
            _ => IccCorpus.Format("rgbf32"),
        };

    private static (CurveLevels8? Levels, CurveValues? Values, Func<float, float> Curve) Of(string name)
    {
        if (name == "stored srgb")
        {
            IccCurve function = IccLink.DataOf(ColorProfile.SRgb).TrcFunctions![0]!;
            return (CurveTables.Levels(function), CurveTables.Values(function), v => CurveTables.Inverse(function, v));
        }
        ToneCurve curve = name switch
        {
            "srgb" => SrgbToneCurve.Instance,
            "sampled" => new TabulatedToneCurve([
                .. Enumerable.Range(0, TabulatedToneCurve.Samples + 1).Select(i => MathF.Pow(i / 8192f, 1.8f)),
            ]),
            _ => new GammaToneCurve(float.Parse(name.Split(' ')[1], CultureInfo.InvariantCulture)),
        };
        return (CurveTables.Levels(curve), CurveTables.Values(curve), curve.FromLinear);
    }

    // Both ends, what lies outside them, evenly spaced and log-spaced values, and the neighbours of every 8-bit level.
    private static IEnumerable<float> Values()
    {
        yield return 0f;
        yield return -0.5f;
        yield return 1f;
        yield return 1.5f;
        for (int i = 1; i < 4000; i++)
        {
            yield return i / 4000f;
            yield return MathF.Pow(2f, -i / 100f);
        }
        for (int level = 0; level < 255; level++)
        {
            float edge = Srgb.Decode((level + 0.5f) / 255f);
            yield return edge;
            yield return MathF.BitIncrement(edge);
            yield return MathF.BitDecrement(edge);
        }
    }
}
