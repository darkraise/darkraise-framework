using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ColorConvertingSinkTests
{
    private const int Width = 16;
    private const int Height = 4;
    private const int Orientation = 6;

    private static readonly PixelFormat Argb8 = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Rgb, true);
    private static readonly PixelFormat Lab8 = new(ColorModel.Lab, SampleType.UInt8);

    private static readonly byte[] Truncated = IccProfileBuilder.Matrix(4).Truncate(140);
    private static readonly byte[] CmykBytes = IccProfileBuilder.CmykTable(withB2A: false).Build();
    private static readonly ColorProfile Cmyk = ColorProfile.Parse(CmykBytes);
    private static readonly byte[] AdobeBytes = ColorProfile.AdobeRgbCompatible.ToIcc().ToArray();

    private sealed class RecordingSink : IPixelSink
    {
        private int _rowBytes;

        public ImageHeader? Header { get; private set; }
        public byte[] Rows { get; private set; } = [];
        public int Calls { get; private set; }
        public int LargestWrite { get; private set; }
        public Action? OnWrite { get; init; }

        public void Begin(ImageHeader header)
        {
            Header = header;
            _rowBytes = header.Format.MinStride(0, header.Extent.Width);
            Rows = new byte[_rowBytes * header.Extent.Height];
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Calls++;
            LargestWrite = Math.Max(LargestWrite, rowCount);
            for (int r = 0; r < rowCount; r++)
                rows.Slice(r * stride, _rowBytes).CopyTo(Rows.AsSpan((y + r) * _rowBytes));
            OnWrite?.Invoke();
        }
    }

    private sealed record Row(PixelFormat Format, byte[]? Icc, ColorConversionOutcome Outcome, bool Reason)
    {
        public ColorProfile Target { get; init; } = ColorProfile.SRgb;
        public ColorConversionOptions? Options { get; init; }

        // What the inner sink must receive for the source rows; the rows themselves when null.
        public Func<byte[], byte[]>? Expected { get; init; }
    }

    private static ImageHeader Header(PixelFormat format, byte[]? icc, int width = Width, int height = Height) =>
        new(new SizeI(width, height), format, Orientation, icc, new RectI(0, 0, width, height));

    private static byte[] Pixels(PixelFormat format)
    {
        var pixels = new byte[format.MinStride(0, Width) * Height];
        new Random(20261209).NextBytes(pixels);
        return pixels;
    }

    private static (ColorConvertingSink Sink, RecordingSink Inner, byte[] Source) Run(
        PixelFormat format,
        byte[]? icc,
        ColorProfile target,
        ColorConversionOptions? options = null
    )
    {
        var inner = new RecordingSink();
        var sink = new ColorConvertingSink(inner, target, options);
        byte[] source = Pixels(format);
        sink.Begin(Header(format, icc));
        sink.WriteRows(0, 0, Height, source, format.MinStride(0, Width));
        return (sink, inner, source);
    }

    private static byte[] Formula(byte[] cmyk)
    {
        var rgb = new byte[Width * Height * 3];
        PixelConverter.ConvertRows(PixelFormat.Cmyk8, cmyk, Width * 4, PixelFormat.Rgb8, rgb, Width * 3, Width, Height);
        return rgb;
    }

    private static byte[] Transformed(
        ColorProfile from,
        PixelFormat fromFormat,
        ColorProfile to,
        PixelFormat toFormat,
        byte[] pixels
    )
    {
        var result = new byte[toFormat.MinStride(0, Width) * Height];
        ColorTransform.Create(from, fromFormat, to, toFormat).Transform(pixels, result, Width * Height);
        return result;
    }

    private static Row Case(string name)
    {
        byte[] parsedTarget = IccProfileBuilder.Matrix(4).Build();
        return name switch
        {
            "no profile" => new Row(PixelFormat.Rgb8, null, ColorConversionOutcome.AssumedDefault, Reason: false),
            "truncated" => new Row(PixelFormat.Rgb8, Truncated, ColorConversionOutcome.ProfileIgnored, Reason: true),
            "17 MiB" => new Row(
                PixelFormat.Rgb8,
                new byte[17 * 1024 * 1024],
                ColorConversionOutcome.ProfileIgnored,
                Reason: true
            ),
            "101 tags" => new Row(PixelFormat.Rgb8, TooManyTags(), ColorConversionOutcome.ProfileIgnored, Reason: true),
            "abstract class" => new Row(
                PixelFormat.Rgb8,
                IccProfileBuilder.Lab(4).WithHeader(12, "abst").Build(),
                ColorConversionOutcome.ProfileIgnored,
                Reason: true
            ),
            "cmyk profile on rgb" => new Row(PixelFormat.Rgb8, CmykBytes, ColorConversionOutcome.ProfileIgnored, Reason: true),
            "cmyk no profile" => new Row(PixelFormat.Cmyk8, null, ColorConversionOutcome.FormulaCmyk, Reason: false)
            {
                Expected = Formula,
            },
            "cmyk truncated" => new Row(PixelFormat.Cmyk8, Truncated, ColorConversionOutcome.FormulaCmyk, Reason: true)
            {
                Expected = Formula,
            },
            "cmyk to display p3" => new Row(PixelFormat.Cmyk8, null, ColorConversionOutcome.FormulaCmyk, Reason: false)
            {
                Target = ColorProfile.DisplayP3,
                Expected = cmyk =>
                    Transformed(ColorProfile.SRgb, PixelFormat.Rgb8, ColorProfile.DisplayP3, PixelFormat.Rgb8, Formula(cmyk)),
            },
            "cmyk default profile" => new Row(PixelFormat.Cmyk8, null, ColorConversionOutcome.AssumedDefault, Reason: false)
            {
                Options = new ColorConversionOptions { DefaultCmykProfile = Cmyk },
                Expected = cmyk => Transformed(Cmyk, PixelFormat.Cmyk8, ColorProfile.SRgb, PixelFormat.Rgb8, cmyk),
            },
            "cmyk truncated with a default" => new Row(
                PixelFormat.Cmyk8,
                Truncated,
                ColorConversionOutcome.ProfileIgnored,
                Reason: true
            )
            {
                Options = new ColorConversionOptions { DefaultCmykProfile = Cmyk },
                Expected = cmyk => Transformed(Cmyk, PixelFormat.Cmyk8, ColorProfile.SRgb, PixelFormat.Rgb8, cmyk),
            },
            "embedded adobe rgb" => new Row(PixelFormat.Rgb8, AdobeBytes, ColorConversionOutcome.Converted, Reason: false)
            {
                Expected = rgb =>
                    Transformed(ColorProfile.AdobeRgbCompatible, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.Rgb8, rgb),
            },
            "already in a built-in target" => new Row(
                PixelFormat.Rgba16,
                ColorProfile.DisplayP3.ToIcc().ToArray(),
                ColorConversionOutcome.AlreadyInTarget,
                Reason: false
            )
            {
                Target = ColorProfile.DisplayP3,
            },
            "already in a parsed target" => new Row(
                PixelFormat.Rgb8,
                [.. parsedTarget],
                ColorConversionOutcome.AlreadyInTarget,
                Reason: false
            )
            {
                Target = ColorProfile.Parse(parsedTarget),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such case"),
        };
    }

    private static byte[] TooManyTags()
    {
        byte[] profile = IccProfileBuilder.Matrix(4).Build();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(128), 101);
        return profile;
    }

    public static TheoryData<string> Cases =>
        [
            "no profile",
            "truncated",
            "17 MiB",
            "101 tags",
            "abstract class",
            "cmyk profile on rgb",
            "cmyk no profile",
            "cmyk truncated",
            "cmyk to display p3",
            "cmyk default profile",
            "cmyk truncated with a default",
            "embedded adobe rgb",
            "already in a built-in target",
            "already in a parsed target",
        ];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Outcome_follows_the_source_profile(string name)
    {
        Row row = Case(name);

        var (sink, inner, source) = Run(row.Format, row.Icc, row.Target, row.Options);

        Assert.Equal(row.Outcome, sink.Outcome);
        if (row.Reason)
            Assert.False(string.IsNullOrWhiteSpace(sink.IgnoredProfileReason));
        else
            Assert.Null(sink.IgnoredProfileReason);
        Assert.Equal(row.Expected is null ? source : row.Expected(source), inner.Rows);
    }

    [Fact]
    public void A_sink_reports_each_image_it_begins()
    {
        var inner = new RecordingSink();
        var sink = new ColorConvertingSink(inner, ColorProfile.SRgb);

        sink.Begin(Header(PixelFormat.Rgb8, Truncated));
        Assert.Equal(ColorConversionOutcome.ProfileIgnored, sink.Outcome);
        Assert.NotNull(sink.IgnoredProfileReason);

        sink.Begin(Header(PixelFormat.Rgb8, AdobeBytes));
        Assert.Equal(ColorConversionOutcome.Converted, sink.Outcome);
        Assert.Null(sink.IgnoredProfileReason);
    }

    [Fact]
    public void Strict_profiles_throw()
    {
        (string Name, Type Thrown)[] cases =
        [
            ("truncated", typeof(MalformedFileException)),
            ("17 MiB", typeof(ImageLimitExceededException)),
            ("101 tags", typeof(ImageLimitExceededException)),
            ("abstract class", typeof(UnsupportedFormatException)),
            ("cmyk profile on rgb", typeof(UnsupportedFormatException)),
            ("cmyk truncated", typeof(MalformedFileException)),
            ("cmyk truncated with a default", typeof(MalformedFileException)),
        ];
        foreach (var (name, thrown) in cases)
        {
            Row row = Case(name);
            var inner = new RecordingSink();
            var options = (row.Options ?? new ColorConversionOptions()) with { StrictProfiles = true };
            var sink = new ColorConvertingSink(inner, row.Target, options);

            Exception ex = Assert.Throws(thrown, () => sink.Begin(Header(row.Format, row.Icc)));

            Assert.False(string.IsNullOrWhiteSpace(ex.Message), name);
            Assert.Null(inner.Header);
        }

        // Strict handling changes nothing for an image without a profile, or with one that is used.
        var strict = new ColorConversionOptions { StrictProfiles = true };
        Assert.Equal(ColorConversionOutcome.AssumedDefault, Run(PixelFormat.Rgb8, null, ColorProfile.SRgb, strict).Sink.Outcome);
        Assert.Equal(ColorConversionOutcome.FormulaCmyk, Run(PixelFormat.Cmyk8, null, ColorProfile.SRgb, strict).Sink.Outcome);
        Assert.Equal(ColorConversionOutcome.Converted, Run(PixelFormat.Rgb8, AdobeBytes, ColorProfile.SRgb, strict).Sink.Outcome);
    }

    [Fact]
    public void The_inner_header_is_the_target_s()
    {
        ImageHeader srgb = Run(PixelFormat.Rgb8, AdobeBytes, ColorProfile.SRgb).Inner.Header!;
        Assert.Null(srgb.IccProfile);
        Assert.Equal(new SizeI(Width, Height), srgb.Size);
        Assert.Equal(new RectI(0, 0, Width, Height), srgb.Extent);
        Assert.Equal(Orientation, srgb.Orientation);

        byte[] displayP3 = ColorProfile.DisplayP3.ToIcc().ToArray();
        Assert.Equal(displayP3, Run(PixelFormat.Rgb8, null, ColorProfile.DisplayP3).Inner.Header!.IccProfile);
        Assert.Equal(displayP3, Run(PixelFormat.Rgb8, [.. displayP3], ColorProfile.DisplayP3).Inner.Header!.IccProfile);
        Assert.Null(Run(PixelFormat.Rgb8, ColorProfile.SRgb.ToIcc().ToArray(), ColorProfile.SRgb).Inner.Header!.IccProfile);

        Assert.Equal(PixelFormat.Rgba16, TargetFormat(PixelFormat.Rgba16, ColorProfile.SRgb));
        Assert.Equal(PixelFormat.Rgb8, TargetFormat(PixelFormat.Cmyk8, ColorProfile.SRgb));
        Assert.Equal(PixelFormat.Rgba8, TargetFormat(PixelFormat.GrayAlpha8, ColorProfile.SRgb));
        Assert.Equal(PixelFormat.Bgra8, TargetFormat(PixelFormat.Bgra8, ColorProfile.DisplayP3));
        Assert.Equal(Argb8, TargetFormat(Argb8, ColorProfile.DisplayP3));
        Assert.Equal(PixelFormat.RgbaFloat, TargetFormat(PixelFormat.RgbaFloat, ColorProfile.DisplayP3));
        Assert.Equal(Lab8, TargetFormat(PixelFormat.Rgb8, ColorProfile.LabD50));
        Assert.Equal(PixelFormat.Rgb16, TargetFormat(PixelFormat.Rgb8, ColorProfile.Parse(IccProfileBuilder.Xyz().Build())));
        Assert.Equal(PixelFormat.Gray8, TargetFormat(PixelFormat.Rgb8, ColorProfile.Parse(IccProfileBuilder.Gray(2.2).Build())));
        Assert.Equal(
            PixelFormat.Bgra8,
            Run(
                PixelFormat.Rgb16,
                null,
                ColorProfile.SRgb,
                new ColorConversionOptions { TargetFormat = PixelFormat.Bgra8 }
            ).Inner.Header!.Format
        );

        var planar = new RecordingSink();
        Assert.Throws<CodecUnavailableException>(() =>
            new ColorConvertingSink(planar, ColorProfile.SRgb).Begin(Header(PixelFormat.YCbCr420Planar8, null))
        );
        Assert.Null(planar.Header);
    }

    [Fact]
    public void An_argument_that_cannot_work_for_any_image_is_refused_at_construction()
    {
        var inner = new RecordingSink();

        Assert.Throws<ArgumentException>(() =>
            new ColorConvertingSink(inner, ColorProfile.SRgb, new ColorConversionOptions { TargetFormat = PixelFormat.Cmyk8 })
        );
        Assert.Throws<ArgumentException>(() =>
            new ColorConvertingSink(
                inner,
                ColorProfile.SRgb,
                new ColorConversionOptions { DefaultCmykProfile = ColorProfile.DisplayP3 }
            )
        );
        Assert.Throws<ArgumentNullException>(() => new ColorConvertingSink(null!, ColorProfile.SRgb));
        Assert.Throws<ArgumentNullException>(() => new ColorConvertingSink(inner, null!));
    }

    [Fact]
    public void Untagged_gray_and_lab_pixels_take_their_defaults()
    {
        // Gray without a profile is sRGB's gray: to sRGB it is the gray value in each channel.
        var (graySink, gray, graySource) = Run(PixelFormat.Gray8, null, ColorProfile.SRgb);
        Assert.Equal(ColorConversionOutcome.AssumedDefault, graySink.Outcome);
        Assert.Equal(graySource.SelectMany(v => new[] { v, v, v }).ToArray(), gray.Rows);

        // Lab without a profile is D50 Lab.
        var (labSink, lab, labSource) = Run(Lab8, null, ColorProfile.SRgb);
        Assert.Equal(ColorConversionOutcome.AssumedDefault, labSink.Outcome);
        Assert.Equal(PixelFormat.Rgb8, lab.Header!.Format);
        Assert.Equal(Transformed(ColorProfile.LabD50, Lab8, ColorProfile.SRgb, PixelFormat.Rgb8, labSource), lab.Rows);
    }

    [Fact]
    public void A_cancelled_token_stops_the_conversion()
    {
        const int rows = 1024;
        using var cancel = new CancellationTokenSource();
        var inner = new RecordingSink { OnWrite = cancel.Cancel };
        var sink = new ColorConvertingSink(inner, ColorProfile.SRgb, null, cancel.Token);
        sink.Begin(Header(PixelFormat.Rgb8, AdobeBytes, width: 4, height: rows));

        Assert.Throws<OperationCanceledException>(() => sink.WriteRows(0, 0, rows, new byte[4 * 3 * rows], 4 * 3));

        Assert.Equal(1, inner.Calls);
        Assert.InRange(inner.LargestWrite, 1, 256);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using PixelBuffer buffer = PixelBuffer.Allocate(4, 4, PixelFormat.Rgb8);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ColorConverter.Convert(buffer, ColorProfile.DisplayP3, cancellationToken: cancelled.Token)
        );
        byte[] png = PngIccFixture.WithProfile(buffer, AdobeBytes);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            CodecRegistry
                .CreateDefault()
                .DecodeToProfile(ByteSource.FromMemory(png), ColorProfile.SRgb, cancellationToken: cancelled.Token)
        );
    }

    private static PixelFormat TargetFormat(PixelFormat source, ColorProfile target) =>
        Run(source, null, target).Inner.Header!.Format;
}
