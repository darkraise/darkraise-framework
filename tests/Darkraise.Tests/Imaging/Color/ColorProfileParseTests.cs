using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ColorProfileParseTests
{
    private const string SliceCmyk = "cases/profiles/cmyk-lut16.icc";
    private const string SliceSrgb = "cases/profiles/srgb-lcms.icc";

    [Fact]
    public void Parse_reports_the_header()
    {
        ColorProfile gray = ColorProfile.Parse(IccProfileBuilder.Gray(2.2).Build());
        Assert.Equal(4, gray.Version.Major);
        Assert.Equal(ProfileClass.Display, gray.ProfileClass);
        Assert.Equal(ColorSpaceClass.Gray, gray.ColorSpace);
        Assert.Equal(ColorSpaceClass.Xyz, gray.ConnectionSpace);
        Assert.False(gray.IsMatrixShaper);
        Assert.Equal("hand-built gray", gray.Description);

        foreach (int version in new[] { 2, 4 })
        {
            ColorProfile lab = ColorProfile.Parse(IccProfileBuilder.Lab(version).Build());
            Assert.Equal(version, lab.Version.Major);
            Assert.Equal(ProfileClass.ColorSpace, lab.ProfileClass);
            Assert.Equal(ColorSpaceClass.Lab, lab.ColorSpace);
            Assert.Equal(ColorSpaceClass.Lab, lab.ConnectionSpace);
            Assert.False(lab.IsMatrixShaper);
            Assert.Equal("hand-built Lab", lab.Description);

            ColorProfile matrix = ColorProfile.Parse(IccProfileBuilder.Matrix(version).Build());
            Assert.Equal(version, matrix.Version.Major);
            Assert.Equal(ColorSpaceClass.Rgb, matrix.ColorSpace);
            Assert.True(matrix.IsMatrixShaper);

            ColorProfile table = ColorProfile.Parse(IccProfileBuilder.RgbTable(version).Build());
            Assert.Equal(ColorSpaceClass.Rgb, table.ColorSpace);
            Assert.Equal(ColorSpaceClass.Lab, table.ConnectionSpace);
            Assert.False(table.IsMatrixShaper);
        }

        ColorProfile xyz = ColorProfile.Parse(IccProfileBuilder.Xyz().Build());
        Assert.Equal(ProfileClass.ColorSpace, xyz.ProfileClass);
        Assert.Equal(ColorSpaceClass.Xyz, xyz.ColorSpace);
        Assert.Equal(ColorSpaceClass.Xyz, xyz.ConnectionSpace);

        ColorProfile scanner = ColorProfile.Parse(IccProfileBuilder.Matrix(2).WithHeader(12, "scnr").Build());
        Assert.Equal(ProfileClass.Input, scanner.ProfileClass);
        Assert.Equal(new Version(2, 1, 0), scanner.Version);

        ColorProfile press = ColorProfile.Parse(IccProfileBuilder.CmykTable(withB2A: true).Build());
        Assert.Equal(ProfileClass.Output, press.ProfileClass);
        Assert.Equal(ColorSpaceClass.Cmyk, press.ColorSpace);

        // The two profiles of the conformance slice, which LittleCMS wrote.
        Apply(IccCorpus.Load().Availability(SliceCmyk, SliceSrgb));

        ColorProfile cmyk = ColorProfile.Parse(IccCorpus.ReadFile(SliceCmyk));
        Assert.Equal(2, cmyk.Version.Major);
        Assert.Equal(ProfileClass.Output, cmyk.ProfileClass);
        Assert.Equal(ColorSpaceClass.Cmyk, cmyk.ColorSpace);
        Assert.Equal(ColorSpaceClass.Lab, cmyk.ConnectionSpace);
        Assert.False(cmyk.IsMatrixShaper);

        ColorProfile srgb = ColorProfile.Parse(IccCorpus.ReadFile(SliceSrgb));
        Assert.Equal(4, srgb.Version.Major);
        Assert.Equal(ProfileClass.Display, srgb.ProfileClass);
        Assert.Equal(ColorSpaceClass.Rgb, srgb.ColorSpace);
        Assert.Equal(ColorSpaceClass.Xyz, srgb.ConnectionSpace);
        Assert.True(srgb.IsMatrixShaper);
        Assert.NotEqual("", srgb.Description);
        Assert.NotEqual("Embedded ICC profile", srgb.Description);
    }

    public static TheoryData<string, Type> Refusals() =>
        new()
        {
            { "version 5", typeof(UnsupportedFormatException) },
            { "class link", typeof(UnsupportedFormatException) },
            { "class abst", typeof(UnsupportedFormatException) },
            { "class nmcl", typeof(UnsupportedFormatException) },
            { "colour space HSV", typeof(UnsupportedFormatException) },
            { "no table", typeof(UnsupportedFormatException) },
            { "empty", typeof(MalformedFileException) },
            { "no acsp", typeof(MalformedFileException) },
            { "tag table past the end", typeof(MalformedFileException) },
            { "lut16 grid past its tag", typeof(MalformedFileException) },
            { "lut8 grid past its tag", typeof(MalformedFileException) },
            { "lutAToB grid past its tag", typeof(MalformedFileException) },
            { "lutBToA curve past its tag", typeof(MalformedFileException) },
            { "table channels", typeof(MalformedFileException) },
            { "non-finite curve", typeof(MalformedFileException) },
            { "non-finite table curve", typeof(MalformedFileException) },
            { "17 MiB", typeof(ImageLimitExceededException) },
            { "101 tags", typeof(ImageLimitExceededException) },
        };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Parse_refuses(string name, Type expected)
    {
        byte[] profile = Refused(name);
        // One refusal first, so what the measured call allocates is its own and not the runtime's first use of an
        // exception or of number formatting.
        Assert.ThrowsAny<FileFormatException>(() => ColorProfile.Parse(profile));

        long before = GC.GetAllocatedBytesForCurrentThread();
        FileFormatException? thrown = null;
        try
        {
            ColorProfile.Parse(profile);
        }
        catch (FileFormatException ex)
        {
            thrown = ex;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.NotNull(thrown);
        Assert.IsType(expected, thrown);
        if (expected == typeof(ImageLimitExceededException))
            Assert.True(allocated < 16 * 1024, $"{name}: the refusal allocated {allocated} bytes");
    }

    [Fact]
    public void Parse_refuses_a_profile_over_the_callers_limits()
    {
        byte[] profile = IccProfileBuilder.Matrix(4).Build();

        Assert.Throws<ImageLimitExceededException>(() =>
            ColorProfile.Parse(profile, new ColorProfileLimits { MaxProfileBytes = profile.Length - 1 })
        );
        Assert.Throws<ImageLimitExceededException>(() => ColorProfile.Parse(profile, new ColorProfileLimits { MaxTags = 7 }));
        Assert.True(
            ColorProfile.Parse(profile, new ColorProfileLimits { MaxProfileBytes = profile.Length, MaxTags = 8 }).IsMatrixShaper
        );
    }

    [Fact]
    public void Parse_refuses_a_cancelled_token()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            ColorProfile.Parse(IccProfileBuilder.Matrix(4).Build(), cancellationToken: source.Token)
        );
    }

    [Fact]
    public void The_one_tag_rule()
    {
        // An entry that points outside the profile is skipped: the profile is the matrix profile it was without it.
        byte[] strayTable = IccProfileBuilder.Matrix(4).WithTagEntry("A2B0", 0x00FFFFF0, 64).Build();
        ColorProfile skipped = ColorProfile.Parse(strayTable);
        Assert.True(skipped.IsMatrixShaper);
        Assert.Null(skipped.Data!.DeviceToPcs[0]);

        byte[] straySize = IccProfileBuilder.Matrix(4).WithTagEntry("A2B0", 132, 0x7FFFFFFF).Build();
        Assert.True(ColorProfile.Parse(straySize).IsMatrixShaper);

        // What is then missing decides: a colourant is unsupported, a curve falls back to sRGB's.
        byte[] noColourant = IccProfileBuilder.Matrix(4).WithTagEntry("gXYZ", 0x00FFFFF0, 20).Build();
        Assert.Throws<UnsupportedFormatException>(() => ColorProfile.Parse(noColourant));
        Assert.Throws<UnsupportedFormatException>(() =>
            ColorProfile.Parse(IccProfileBuilder.Matrix(2).WithoutTag("bXYZ").Build())
        );

        ColorProfile noCurve = ColorProfile.Parse(IccProfileBuilder.Matrix(4).WithoutTag("rTRC").Build());
        Assert.Same(SrgbToneCurve.Instance, noCurve.Trc.Red);
        Assert.NotSame(SrgbToneCurve.Instance, noCurve.Trc.Green);
        ColorProfile strayCurve = ColorProfile.Parse(IccProfileBuilder.Matrix(4).WithTagEntry("bTRC", 0x00FFFFF0, 16).Build());
        Assert.Same(SrgbToneCurve.Instance, strayCurve.Trc.Blue);

        ColorProfile gray = ColorProfile.Parse(IccProfileBuilder.Gray(1.8).Build());
        Assert.Equal(Math.Pow(0.5, 461 / 256.0), gray.GrayTrc!.ToLinear(0.5f), 1e-4);
        ColorProfile grayWithoutCurve = ColorProfile.Parse(IccProfileBuilder.Gray(1.8).WithoutTag("kTRC").Build());
        Assert.Same(SrgbToneCurve.Instance, grayWithoutCurve.GrayTrc);

        // A table profile whose only table is unusable has no path at all.
        byte[] noTable = IccProfileBuilder.CmykTable(withB2A: false).WithTagEntry("A2B0", 0x00FFFFF0, 64).Build();
        Assert.Throws<UnsupportedFormatException>(() => ColorProfile.Parse(noTable));

        // Only a matrix profile has a matrix and tone curves.
        foreach (
            byte[] bytes in new[]
            {
                IccProfileBuilder.Gray(2.2).Build(),
                IccProfileBuilder.CmykTable(withB2A: true).Build(),
                IccProfileBuilder.RgbTable(2).Build(),
                IccProfileBuilder.RgbTable(4).Build(),
            }
        )
        {
            ColorProfile profile = ColorProfile.Parse(bytes);
            Assert.False(profile.IsMatrixShaper);
            Assert.Throws<InvalidOperationException>(() => profile.RgbToXyz);
            Assert.Throws<InvalidOperationException>(() => profile.Trc);
        }
        Assert.Null(ColorProfile.Parse(IccProfileBuilder.Matrix(4).Build()).GrayTrc);
    }

    [Fact]
    public void Parse_reads_the_tables_a_profile_shares_once()
    {
        byte[] table = IccProfileBuilder.Lut16Tag(3, 3, 2, v => v);
        byte[] profile = IccProfileBuilder.Lab(2).WithTag("A2B0", table).WithTag("A2B1", table).WithTag("B2A0", table).Build();

        var data = ColorProfile.Parse(profile).Data!;

        Assert.Same(data.DeviceToPcs[0], data.DeviceToPcs[1]);
        Assert.Same(data.DeviceToPcs[0], data.PcsToDevice[0]);
        Assert.Null(data.DeviceToPcs[2]);
    }

    [Fact]
    public void Parse_reports_the_intent_and_limits_follow_decode_limits()
    {
        foreach (RenderingIntent intent in Enum.GetValues<RenderingIntent>())
        {
            byte[] profile = IccProfileBuilder.Matrix(4).WithHeader(64, (uint)intent).Build();
            Assert.Equal(intent, ColorProfile.Parse(profile).HeaderIntent);
        }
        Assert.Equal(new[] { 0, 1, 2, 3 }, Enum.GetValues<RenderingIntent>().Select(i => (int)i));
        Assert.Equal(
            RenderingIntent.Perceptual,
            ColorProfile.Parse(IccProfileBuilder.Matrix(4).WithHeader(64, 9).Build()).HeaderIntent
        );

        var limits = new DecodeLimits { MaxMetadataBytes = 12_345 };
        ColorProfileLimits fromDecode = ColorProfileLimits.From(limits);
        Assert.Equal(limits.MaxMetadataBytes, fromDecode.MaxProfileBytes);
        Assert.Equal(100, fromDecode.MaxTags);

        var defaults = new ColorProfileLimits();
        Assert.Equal(16_777_216, defaults.MaxProfileBytes);
        Assert.Equal(100, defaults.MaxTags);
        Assert.Equal(new DecodeLimits().MaxMetadataBytes, defaults.MaxProfileBytes);
    }

    private static byte[] Refused(string name) =>
        name switch
        {
            "version 5" => IccProfileBuilder.Matrix(4).WithHeader(8, 0x05000000).Build(),
            "class link" => IccProfileBuilder.Matrix(4).WithHeader(12, "link").Build(),
            "class abst" => IccProfileBuilder.Lab(4).WithHeader(12, "abst").Build(),
            "class nmcl" => IccProfileBuilder.Matrix(4).WithHeader(12, "nmcl").Build(),
            "colour space HSV" => IccProfileBuilder.Matrix(4).WithHeader(16, "HSV ").Build(),
            "no table" => IccProfileBuilder.Xyz().WithoutTag("A2B0").WithoutTag("B2A0").Build(),
            "empty" => [],
            "no acsp" => IccProfileBuilder.Matrix(4).WithHeader(36, 0).Build(),
            "tag table past the end" => IccProfileBuilder.Matrix(4).Truncate(140),
            "lut16 grid past its tag" => IccProfileBuilder
                .Lab(2)
                .WithTag("A2B0", WithByte(IccProfileBuilder.Lut16Tag(3, 3, 2, v => v), 10, 33))
                .Build(),
            "lut8 grid past its tag" => IccProfileBuilder
                .Lab(2)
                .WithTag("B2A0", WithByte(IccProfileBuilder.Lut8Tag(3, 3, 2, v => v), 10, 255))
                .Build(),
            "lutAToB grid past its tag" => IccProfileBuilder
                .RgbTable(4)
                .WithTag("A2B0", WithByte(IccProfileBuilder.LutAToBTag(3, 3, 2, v => v), 32 + 36, 200))
                .Build(),
            "lutBToA curve past its tag" => IccProfileBuilder
                .Lab(4)
                .WithTag("B2A0", WithWord(IccProfileBuilder.LutBToATag(3, 3, 0, null), 12, 0x00FFFFFF))
                .Build(),
            "table channels" => IccProfileBuilder
                .CmykTable(withB2A: false)
                .WithTag("A2B0", IccProfileBuilder.Lut16Tag(3, 3, 2, v => v))
                .Build(),
            "non-finite curve" => IccProfileBuilder.Matrix(4, curve: IccProfileBuilder.ParametricCurveTag(0, -1.0)).Build(),
            "non-finite table curve" => IccProfileBuilder
                .Lab(4)
                .WithTag("A2B0", WithNegativeGamma(IccProfileBuilder.LutAToBTag(3, 3, 0, null)))
                .Build(),
            "17 MiB" => new byte[17 * 1024 * 1024],
            "101 tags" => WithWord(IccProfileBuilder.Matrix(4).Build(), 128, 101),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such refusal"),
        };

    // Five table tags over one 8-bit grid, each a different length of it, so nothing is shared and each alone would
    // be read into four bytes of table per byte of profile.
    [Fact]
    public void Parse_bounds_what_overlapping_tags_allocate()
    {
        byte[] grid = IccProfileBuilder.Lut8Tag(3, 3, 40, v => v);
        string[] others = ["A2B1", "A2B2", "B2A1", "B2A2"];
        var builder = IccProfileBuilder.Lab(2).WithTag("A2B0", grid);
        Assert.False(ColorProfile.Parse(builder.Build()).IsMatrixShaper);

        foreach (string other in others)
            builder.WithTagEntry(other, 0, 0);
        uint offset = PlaceOf(builder.Build(), 0x41324230);
        for (int i = 0; i < others.Length; i++)
            builder.WithTagEntry(others[i], offset, (uint)(grid.Length + (4 * (i + 1))));
        byte[] profile = builder.Build();
        Assert.Equal(offset, PlaceOf(profile, 0x41324230));

        long before = GC.GetAllocatedBytesForCurrentThread();
        var ex = Assert.Throws<MalformedFileException>(() => ColorProfile.Parse(profile));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains("more table data", ex.Message, StringComparison.Ordinal);
        Assert.True(allocated < 5L * profile.Length, $"the refusal allocated {allocated} bytes for {profile.Length}");
    }

    private static uint PlaceOf(byte[] profile, uint signature)
    {
        int tagCount = (int)BinaryPrimitives.ReadUInt32BigEndian(profile.AsSpan(128));
        for (int i = 0; i < tagCount; i++)
        {
            ReadOnlySpan<byte> entry = profile.AsSpan(132 + (i * 12), 12);
            if (BinaryPrimitives.ReadUInt32BigEndian(entry) == signature)
                return BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
        }
        throw new InvalidOperationException("The profile has no such tag.");
    }

    private static byte[] WithByte(byte[] tag, int at, byte value)
    {
        tag[at] = value;
        return tag;
    }

    private static byte[] WithWord(byte[] bytes, int at, uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(at), value);
        return bytes;
    }

    // The tag's header with three B curves after it, the first a parametric curve of type 0 with the exponent -1,
    // which is infinite at 0.
    private static byte[] WithNegativeGamma(byte[] lut)
    {
        byte[] hostile = IccProfileBuilder.ParametricCurveTag(0, -1.0);
        byte[] identity = IccProfileBuilder.CurveTag();
        var tag = new byte[32 + hostile.Length + (2 * identity.Length)];
        lut.AsSpan(0, 32).CopyTo(tag);
        hostile.CopyTo(tag, 32);
        identity.CopyTo(tag, 32 + hostile.Length);
        identity.CopyTo(tag, 32 + hostile.Length + identity.Length);
        return tag;
    }

    private static void Apply(ConformanceVerdict? verdict)
    {
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }
}
