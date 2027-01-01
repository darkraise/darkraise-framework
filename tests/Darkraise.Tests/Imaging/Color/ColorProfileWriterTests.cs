using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ColorProfileWriterTests
{
    private static readonly RenderingIntent[] Intents =
    [
        RenderingIntent.Perceptual,
        RenderingIntent.RelativeColorimetric,
        RenderingIntent.Saturation,
        RenderingIntent.AbsoluteColorimetric,
    ];

    public static TheoryData<string> BuiltIns => ["sRGB", "Adobe RGB", "Display P3", "Lab D50"];

    public static TheoryData<string> RgbBuiltIns => ["sRGB", "Adobe RGB", "Display P3"];

    [Theory]
    [MemberData(nameof(BuiltIns))]
    public void A_built_in_is_byte_stable_and_parses_back_to_itself(string name)
    {
        ColorProfile builtIn = Named(name);
        byte[] first = builtIn.ToIcc().ToArray();
        Assert.Equal(first, builtIn.ToIcc().ToArray());
        Assert.True(builtIn.IccBytes.IsEmpty);

        ColorProfile parsed = ColorProfile.Parse(first);
        Assert.Same(builtIn, parsed);
        Assert.True(parsed.IccBytes.IsEmpty);

        // Limits hold for a built-in's bytes as for any profile's.
        Assert.Throws<LimitExceededException>(() =>
            ColorProfile.Parse(first, new ColorProfileLimits { MaxProfileBytes = first.Length - 1 })
        );
        Assert.Throws<LimitExceededException>(() => ColorProfile.Parse(first, new ColorProfileLimits { MaxTags = 4 }));
    }

    [Theory]
    [MemberData(nameof(BuiltIns))]
    public void The_written_header_is_fixed(string name)
    {
        ColorProfile builtIn = Named(name);
        byte[] icc = builtIn.ToIcc().ToArray();
        bool lab = builtIn.ColorSpace == ColorSpaceClass.Lab;

        Assert.Equal((uint)icc.Length, BinaryPrimitives.ReadUInt32BigEndian(icc));
        Assert.Equal(0, icc.Length % 4);
        Assert.Equal(4, icc[8]);
        Assert.Equal(lab ? "spac" : "mntr", Signature(icc, 12));
        Assert.Equal(lab ? "Lab " : "RGB ", Signature(icc, 16));
        Assert.Equal(lab ? "Lab " : "XYZ ", Signature(icc, 20));
        ushort[] date = [.. Enumerable.Range(0, 6).Select(i => BinaryPrimitives.ReadUInt16BigEndian(icc.AsSpan(24 + (i * 2))))];
        Assert.Equal([2026, 1, 1, 0, 0, 0], date);
        Assert.Equal("acsp", Signature(icc, 36));
        Assert.All(icc[80..100], b => Assert.Equal(0, b));

        string[] expected = lab
            ? ["desc", "cprt", "wtpt", "A2B0", "B2A0"]
            : ["desc", "cprt", "wtpt", "chad", "rXYZ", "gXYZ", "bXYZ", "rTRC", "gTRC", "bTRC"];
        var tags = Tags(icc);
        Assert.Equal(expected, tags.Select(tag => tag.Signature));
        Assert.All(tags, tag => Assert.Equal(0, tag.Offset % 4));
        Assert.Equal("mluc", Signature(icc, tags[0].Offset));
        Assert.Equal("mluc", Signature(icc, tags[1].Offset));
        Assert.Equal(builtIn.Description, Text(icc, tags[0]));
        Assert.NotEmpty(Text(icc, tags[1]));

        if (lab)
        {
            Assert.Equal("mAB ", Signature(icc, tags[3].Offset));
            Assert.Equal("mBA ", Signature(icc, tags[4].Offset));
        }
        else
        {
            Assert.All(tags[7..], tag => Assert.Equal("para", Signature(icc, tag.Offset)));
        }

        Assert.Equal(new Version(4, 4, 0), builtIn.Version);
        Assert.Equal(lab ? ProfileClass.ColorSpace : ProfileClass.Display, builtIn.ProfileClass);
        Assert.Equal(lab ? ColorSpaceClass.Lab : ColorSpaceClass.Xyz, builtIn.ConnectionSpace);
    }

    [Fact]
    public void LabD50_is_d50_lab_at_every_intent()
    {
        ColorProfile lab = ColorProfile.LabD50;
        Assert.Equal(ColorSpaceClass.Lab, lab.ColorSpace);
        Assert.False(lab.IsMatrixShaper);
        Assert.All(
            Intents,
            intent =>
            {
                Assert.True(lab.CanBeSource(intent));
                Assert.True(lab.CanBeTarget(intent));
            }
        );

        // L* 50 is a luminance of 0.18419, which sRGB encodes as 0.46633; a and b beyond the gamut still come back.
        float[] labPixels = [100f, 0f, 0f, 50f, 0f, 0f, 0f, 0f, 0f];
        float[] rgb = new float[9];
        IccLink.Build(lab, ColorProfile.SRgb, RenderingIntent.RelativeColorimetric, false).Evaluate(labPixels, rgb, 3);
        float[] expected = [1f, 1f, 1f, 0.46633f, 0.46633f, 0.46633f, 0f, 0f, 0f];
        for (int i = 0; i < 9; i++)
            Assert.InRange(rgb[i], expected[i] - 5e-4f, expected[i] + 5e-4f);

        float[] source = [1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f, 1f];
        float[] stored = new float[9];
        IccLink.Build(ColorProfile.SRgb, lab, RenderingIntent.RelativeColorimetric, false).Evaluate(source, stored, 3);

        // sRGB's red and blue in D50 Lab (Bradford-adapted).
        float[] inLab = [100f, 0f, 0f, 54.29f, 80.81f, 69.89f, 29.57f, 68.30f, -112.03f];
        for (int i = 0; i < 9; i++)
            Assert.InRange(stored[i], inLab[i] - 0.05f, inLab[i] + 0.05f);

        float[] back = new float[9];
        IccLink.Build(lab, ColorProfile.SRgb, RenderingIntent.RelativeColorimetric, false).Evaluate(stored, back, 3);
        for (int i = 0; i < 9; i++)
            Assert.InRange(back[i], source[i] - 1e-3f, source[i] + 1e-3f);
    }

    [Theory]
    [MemberData(nameof(RgbBuiltIns))]
    public void A_reparsed_copy_keeps_the_numbers(string name)
    {
        ColorProfile builtIn = Named(name);
        byte[] icc = builtIn.ToIcc().ToArray();
        var description = Tags(icc)[0];
        icc[description.Offset + description.Size - 1] ^= 0x01;

        ColorProfile copy = ColorProfile.Parse(icc);
        Assert.NotSame(builtIn, copy);
        Assert.NotEqual(builtIn.Id, copy.Id);
        Assert.NotEqual(builtIn.Description, copy.Description);
        Assert.True(copy.IsMatrixShaper);
        Assert.Equal(icc, copy.IccBytes.ToArray());

        // Colourants are stored as s15Fixed16 and adapted to D50 and back.
        float[] expected = Elements(builtIn.RgbToXyz);
        float[] actual = Elements(copy.RgbToXyz);
        for (int i = 0; i < 9; i++)
            Assert.InRange(actual[i], expected[i] - 1e-4f, expected[i] + 1e-4f);

        // sRGB's curve parameters are s15Fixed16 too: 1/1.055 is stored 6.6e-6 low.
        for (int i = 0; i <= 16; i++)
        {
            float x = i / 16f;
            Assert.InRange(copy.Trc.Red.ToLinear(x), builtIn.Trc.Red.ToLinear(x) - 1e-5f, builtIn.Trc.Red.ToLinear(x) + 1e-5f);
            Assert.Equal(copy.Trc.Red.ToLinear(x), copy.Trc.Green.ToLinear(x));
            Assert.Equal(copy.Trc.Red.ToLinear(x), copy.Trc.Blue.ToLinear(x));
        }
    }

    [Fact]
    public void A_parsed_profile_returns_its_bytes()
    {
        switch (IccCorpus.Load().Availability("cases/profiles/cmyk-lut16.icc"))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
        byte[] bytes = IccCorpus.ReadFile("cases/profiles/cmyk-lut16.icc");
        Assert.Equal(bytes, ColorProfile.Parse(bytes).ToIcc().ToArray());
    }

    private static ColorProfile Named(string name) =>
        name switch
        {
            "sRGB" => ColorProfile.SRgb,
            "Adobe RGB" => ColorProfile.AdobeRgbCompatible,
            "Display P3" => ColorProfile.DisplayP3,
            _ => ColorProfile.LabD50,
        };

    private static string Signature(byte[] icc, int offset) => Encoding.ASCII.GetString(icc, offset, 4);

    private static (string Signature, int Offset, int Size)[] Tags(byte[] icc)
    {
        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(128));
        var tags = new (string, int, int)[count];
        for (int i = 0; i < count; i++)
        {
            int entry = 132 + (i * 12);
            tags[i] = (
                Signature(icc, entry),
                (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(entry + 4)),
                (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(entry + 8))
            );
        }
        return tags;
    }

    // The one record of a multiLocalizedUnicodeType tag.
    private static string Text(byte[] icc, (string Signature, int Offset, int Size) tag)
    {
        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(tag.Offset + 20));
        int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(tag.Offset + 24));
        return Encoding.BigEndianUnicode.GetString(icc, tag.Offset + offset, length);
    }

    private static float[] Elements(Matrix3 matrix)
    {
        float[] elements = new float[9];
        for (int column = 0; column < 3; column++)
        {
            matrix.Apply(column == 0 ? 1 : 0, column == 1 ? 1 : 0, column == 2 ? 1 : 0, out float x, out float y, out float z);
            elements[column] = x;
            elements[3 + column] = y;
            elements[6 + column] = z;
        }
        return elements;
    }
}
