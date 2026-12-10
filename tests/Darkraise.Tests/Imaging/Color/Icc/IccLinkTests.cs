using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color.Icc;

public sealed class IccLinkTests
{
    // GammaCurveTag stores a gamma as u8Fixed8Number, so the curve nearest 2.2 is 563/256.
    private const double Gamma = 563.0 / 256.0;

    // A lut16Type table stores Lab in the v2 encoding: L* 100 is 0xFF00, and a or b of zero is 0x8000.
    private const double LabV2 = 65280.0 / 65535.0;
    private const double NeutralV2 = 128.0 / 255.0 * LabV2;

    private static readonly RenderingIntent[] Intents =
    [
        RenderingIntent.Perceptual,
        RenderingIntent.RelativeColorimetric,
        RenderingIntent.Saturation,
        RenderingIntent.AbsoluteColorimetric,
    ];

    [Fact]
    public void A_side_falls_back_as_littlecms_does()
    {
        float[] sample = [0.25f, 0.5f, 0.75f];

        ColorProfile onlyPerceptual = Parse(IccProfileBuilder.RgbTable(4));
        float[] perceptual = ConnectionValue(onlyPerceptual, RenderingIntent.Perceptual, sample);
        Assert.InRange(perceptual[0], 0.3f, 0.7f);
        foreach (RenderingIntent intent in Intents)
            Assert.Equal(perceptual, ConnectionValue(onlyPerceptual, intent, sample));

        ColorProfile withColorimetric = Parse(
            IccProfileBuilder.RgbTable(4).WithTag("A2B1", IccProfileBuilder.LutAToBTag(3, 3, 2, _ => [0.125, 0.5, 0.5]))
        );
        Assert.Equal(perceptual, ConnectionValue(withColorimetric, RenderingIntent.Perceptual, sample));
        Assert.Equal(perceptual, ConnectionValue(withColorimetric, RenderingIntent.Saturation, sample));
        foreach (RenderingIntent intent in (RenderingIntent[])[Intents[1], Intents[3]])
        {
            float[] colorimetric = ConnectionValue(withColorimetric, intent, sample);
            Assert.Equal(0.125, colorimetric[0], 1e-4);
            Assert.Equal(0.5, colorimetric[1], 1e-4);
            Assert.Equal(0.5, colorimetric[2], 1e-4);
        }

        ColorProfile matrix = Parse(IccProfileBuilder.Matrix(4));
        matrix.Data!.Colorants!.Value.Apply(1f, 1f, 1f, out float x, out float y, out float z);
        foreach (RenderingIntent intent in Intents)
        {
            float[] white = ConnectionValue(matrix, intent, [1f, 1f, 1f]);
            Assert.Equal(x / IccPcs.MaxXyz, white[0], 1e-5);
            Assert.Equal(y / IccPcs.MaxXyz, white[1], 1e-5);
            Assert.Equal(z / IccPcs.MaxXyz, white[2], 1e-5);
        }
    }

    [Fact]
    public void CanBeSource_and_CanBeTarget_predict_Build()
    {
        ColorProfile cmyk = Parse(IccProfileBuilder.CmykTable(withB2A: false));
        ColorProfile both = Parse(IccProfileBuilder.CmykTable(withB2A: true));
        foreach (RenderingIntent intent in Intents)
        {
            Assert.True(cmyk.CanBeSource(intent));
            Assert.False(cmyk.CanBeTarget(intent));
            Assert.Equal(3, IccLink.Build(cmyk, ColorProfile.SRgb, intent, blackPointCompensation: true).TargetChannels);
            Assert.Throws<UnsupportedFormatException>(() =>
                IccLink.Build(ColorProfile.SRgb, cmyk, intent, blackPointCompensation: true)
            );

            Assert.True(both.CanBeSource(intent));
            Assert.True(both.CanBeTarget(intent));
            Assert.Equal(4, IccLink.Build(ColorProfile.SRgb, both, intent, blackPointCompensation: true).TargetChannels);

            Assert.True(ColorProfile.SRgb.CanBeSource(intent));
            Assert.True(ColorProfile.SRgb.CanBeTarget(intent));
        }
    }

    [Fact]
    public void Lab_encodings_are_reconciled()
    {
        ColorProfile v2 = Parse(IccProfileBuilder.Lab(2));
        ColorProfile v4 = Parse(IccProfileBuilder.Lab(4));
        float[] encoded = [0.5f, (20f + 128f) / 255f, (-30f + 128f) / 255f];

        float[] fromV2 = ConnectionValue(v2, RenderingIntent.RelativeColorimetric, encoded);
        float[] fromV4 = ConnectionValue(v4, RenderingIntent.RelativeColorimetric, encoded);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(encoded[i], fromV4[i], 1e-4);
            Assert.Equal(fromV4[i], fromV2[i], 1e-4);
        }

        // Through a whole link the device values are Lab in its own units, whichever encoding each table stores.
        foreach ((ColorProfile source, ColorProfile target) in ((ColorProfile, ColorProfile)[])[(v2, v4), (v4, v2), (v2, v2)])
        {
            float[] lab = Convert(source, target, RenderingIntent.RelativeColorimetric, false, [50f, 20f, -30f]);
            Assert.Equal(50.0, lab[0], 0.01);
            Assert.Equal(20.0, lab[1], 0.01);
            Assert.Equal(-30.0, lab[2], 0.01);
        }
    }

    [Fact]
    public void Absolute_colorimetric_uses_the_media_white_points()
    {
        (double X, double Y, double Z) paper = (0.9, 0.95, 0.8);
        ColorProfile source = Parse(IccProfileBuilder.Matrix(4, paper));
        ColorProfile target = Parse(IccProfileBuilder.Matrix(4));
        Matrix3 colorants = target.Data!.Colorants!.Value;
        var white = target.Data.MediaWhitePoint!.Value;

        // Source white is the D50 of the connection space, which the absolute intent scales by the two media whites.
        colorants.Apply(1f, 1f, 1f, out float x, out float y, out float z);
        colorants
            .Inverse()
            .Apply(
                (float)(x * paper.X / white.X),
                (float)(y * paper.Y / white.Y),
                (float)(z * paper.Z / white.Z),
                out float r,
                out float g,
                out float b
            );
        float[] absolute = Convert(source, target, RenderingIntent.AbsoluteColorimetric, false, [1f, 1f, 1f]);
        Assert.Equal(Math.Pow(r, 1 / Gamma), absolute[0], 1e-5);
        Assert.Equal(Math.Pow(g, 1 / Gamma), absolute[1], 1e-5);
        Assert.Equal(Math.Pow(b, 1 / Gamma), absolute[2], 1e-5);
        Assert.InRange(absolute[0], 0.5f, 0.99f);

        float[] relative = Convert(source, target, RenderingIntent.RelativeColorimetric, false, [1f, 1f, 1f]);
        for (int i = 0; i < 3; i++)
            Assert.Equal(1.0, relative[i], 1e-5);
    }

    [Fact]
    public void A_gray_target_inverts_kTRC_on_luminance()
    {
        ColorProfile gray = Parse(IccProfileBuilder.Gray(2.2));
        double linear = Math.Pow((0.5 + 0.055) / 1.055, 2.4);

        float[] mid = Convert(ColorProfile.SRgb, gray, RenderingIntent.RelativeColorimetric, false, [0.5f, 0.5f, 0.5f]);
        Assert.Single(mid);
        Assert.Equal(Math.Pow(linear, 1 / Gamma), mid[0], 1e-5);

        float[] white = Convert(ColorProfile.SRgb, gray, RenderingIntent.RelativeColorimetric, false, [1f, 1f, 1f]);
        Assert.Equal(1.0, white[0], 1e-5);

        // The other way a gray value is its curve's luminance on the D50 axis, which the built-in's own white, adapted
        // from D65, meets to three decimals.
        float[] rgb = Convert(gray, ColorProfile.SRgb, RenderingIntent.RelativeColorimetric, false, mid);
        for (int i = 0; i < 3; i++)
            Assert.Equal(0.5, rgb[i], 1e-3);
    }

    [Fact]
    public void Compensation_applies_where_the_rule_says()
    {
        foreach (RenderingIntent intent in Intents)
        {
            var black = IccBlackPoint.Detect(ColorProfile.SRgb, intent);
            Assert.Equal(0.0, black.X, 1e-6);
            Assert.Equal(0.0, black.Y, 1e-6);
            Assert.Equal(0.0, black.Z, 1e-6);
        }

        // A v2 table profile whose colorimetric black is L* 20.
        ColorProfile raised = Parse(
            IccProfileBuilder
                .RgbTable(2)
                .WithTag("A2B1", IccProfileBuilder.Lut16Tag(3, 3, 2, v => [(0.2 + (0.8 * v[1])) * LabV2, NeutralV2, NeutralV2]))
        );
        Assert.InRange(IccBlackPoint.Detect(raised, RenderingIntent.RelativeColorimetric).Y, 0.02, 0.04);
        Assert.False(Scales(raised, ColorProfile.SRgb, RenderingIntent.RelativeColorimetric, compensate: false));
        Assert.True(Scales(raised, ColorProfile.SRgb, RenderingIntent.RelativeColorimetric, compensate: true));
        Assert.False(Scales(raised, ColorProfile.SRgb, RenderingIntent.AbsoluteColorimetric, compensate: true));

        // A v4 profile's perceptual and saturation tables are compensated whatever the option says: the table's
        // black is the one ICC fixes for them, the matrix profile's is zero.
        ColorProfile table = Parse(IccProfileBuilder.RgbTable(4));
        foreach (RenderingIntent intent in (RenderingIntent[])[RenderingIntent.Perceptual, RenderingIntent.Saturation])
        {
            Assert.Equal(0.0034731, IccBlackPoint.Detect(table, intent).Y, 1e-9);
            Assert.True(Scales(table, ColorProfile.SRgb, intent, compensate: false));
            Assert.True(Scales(table, ColorProfile.SRgb, intent, compensate: true));

            // Two such tables share that black, and equal black points leave nothing to scale.
            Assert.Equal(IccBlackPoint.Detect(table, intent), IccBlackPoint.DetectDestination(table, intent));
            Assert.False(Scales(table, table, intent, compensate: true));
        }
    }

    [Fact]
    public void A_table_target_black_point_comes_from_its_round_trip()
    {
        // A v2 RGB table profile that prints L* as its device value and reads it back no darker than L* 25, so the
        // round trip of the L* axis is flat up to 25 and straight above it.
        byte[] toDevice = IccProfileBuilder.Lut16Tag(3, 3, 17, v => Enumerable.Repeat(Math.Min(v[0] / LabV2, 1.0), 3).ToArray());
        ColorProfile printer = Parse(
            IccProfileBuilder
                .RgbTable(2)
                .WithoutTag("B2A0")
                .WithTag("B2A0", toDevice)
                .WithTag("B2A1", toDevice)
                .WithTag("A2B1", IccProfileBuilder.Lut16Tag(3, 3, 17, v => [Math.Max(0.25, v[1]) * LabV2, NeutralV2, NeutralV2]))
        );
        double expected = Math.Pow((25.0 + 16.0) / 116.0, 3);

        // Relative colorimetric: the round trip is straight above the shadows, so the black is the profile's own.
        Assert.Equal(expected, IccBlackPoint.Detect(printer, RenderingIntent.RelativeColorimetric).Y, 5e-4);
        Assert.Equal(expected, IccBlackPoint.DetectDestination(printer, RenderingIntent.RelativeColorimetric).Y, 5e-4);

        // Perceptual: the corner of the round trip, found by the quadratic fit.
        Assert.Equal(expected, IccBlackPoint.DetectDestination(printer, RenderingIntent.Perceptual).Y, 5e-4);

        Assert.Equal(default, IccBlackPoint.DetectDestination(printer, RenderingIntent.AbsoluteColorimetric));
        Assert.True(Scales(ColorProfile.SRgb, printer, RenderingIntent.RelativeColorimetric, compensate: true));
        Assert.False(Scales(ColorProfile.SRgb, printer, RenderingIntent.RelativeColorimetric, compensate: false));
    }

    private static ColorProfile Parse(IccProfileBuilder builder) => ColorProfile.Parse(builder.Build());

    private static bool Scales(ColorProfile source, ColorProfile target, RenderingIntent intent, bool compensate) =>
        IccLink.Build(source, target, intent, compensate).ScalesConnectionSpace;

    private static float[] Convert(
        ColorProfile source,
        ColorProfile target,
        RenderingIntent intent,
        bool compensate,
        float[] device
    )
    {
        IccPipeline pipeline = IccLink.Build(source, target, intent, compensate);
        Assert.Equal(device.Length, pipeline.SourceChannels);
        var result = new float[pipeline.TargetChannels];
        pipeline.Evaluate(device, result, 1);
        return result;
    }

    // The profile's connection-space value as the pipeline carries it, for device values in the same encoding.
    private static float[] ConnectionValue(ColorProfile profile, RenderingIntent intent, float[] device)
    {
        var stages = new List<IccStage>();
        IccLink.AddInputSide(stages, profile, profile.Data!, intent);
        var result = new float[3];
        new IccPipeline(stages).Evaluate(device, result, 1);
        return result;
    }
}
