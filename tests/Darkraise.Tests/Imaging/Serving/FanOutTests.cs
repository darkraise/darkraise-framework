using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Serving;

public sealed class FanOutTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void One_decode_feeds_every_output()
    {
        var codec = new CountingJpeg();
        using IByteSource source = ByteSource.FromMemory(Jpeg(2048, 1536, PixelFormat.Rgb8));
        var request = new ServeRequest { Outputs = [WebP(256), WebP(512), WebP(1024)] };

        DecodedOutputs decoded = ImageServer.DecodeOutputs(source, request, codec.Registry(), Ct);

        Assert.Equal(1, codec.Decodes);
        // The largest output needs no more than half the stored size, so the JPEG decodes at 1/2.
        Assert.Equal(new SizeI(1024, 768), decoded.DecodedSize);
        SizeI[] expected = [new(256, 192), new(512, 384), new(1024, 768)];
        Assert.Equal(expected.Length, decoded.Chains.Count);
        for (int index = 0; index < expected.Length; index++)
        {
            PixelBuffer buffer = decoded.Chains[index].TakeFrame();
            Assert.Equal(expected[index], new SizeI(buffer.Width, buffer.Height));
            Assert.Equal(PixelFormat.Rgb8, buffer.Format);
        }
    }

    public static TheoryData<ResizeMode, int, bool> Compositions()
    {
        var data = new TheoryData<ResizeMode, int, bool>();
        foreach (ResizeMode mode in new[] { ResizeMode.Fit, ResizeMode.Cover, ResizeMode.Exact })
        {
            foreach (int orientation in new[] { 1, 6, 8 })
            {
                data.Add(mode, orientation, false);
                data.Add(mode, orientation, true);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Compositions))]
    public void Chain_equals_the_composition(ResizeMode mode, int orientation, bool linearLight)
    {
        byte[] icc = IccProfileBuilder.RgbTable(2, swapRedAndBlue: true).Build();
        byte[] file = JpegIccFixture.WithProfile(Jpeg(120, 80, PixelFormat.Rgb8, orientation), icc);
        using IByteSource source = ByteSource.FromMemory(file);
        SizeI size = mode switch
        {
            ResizeMode.Fit => new SizeI(70, 70),
            ResizeMode.Cover => new SizeI(50, 140),
            _ => new SizeI(90, 45),
        };
        ServeOutput output = WebP(0) with
        {
            Size = size,
            Mode = mode,
            AllowUpscale = mode == ResizeMode.Cover,
            LinearLight = linearLight,
        };
        var request = new ServeRequest { Outputs = [output] };
        CodecRegistry codecs = CodecRegistry.CreateDefault();

        DecodedOutputs decoded = ImageServer.DecodeOutputs(source, request, codecs, Ct);
        OutputChain chain = Assert.Single(decoded.Chains);
        PixelBuffer actual = chain.TakeFrame();

        ImageInfo info = codecs.Identify(source, DecodeLimits.Default, null, Ct);
        Assert.Equal(orientation, info.Orientation);
        OutputPlan plan = ServePlanner.Plan(info, request, codecs).Outputs[0];
        using var whole = new BufferSink();
        codecs.Decode(source, new DecodeRequest { TargetSize = decoded.DecodedSize }, whole, null, Ct);
        using PixelBuffer stored = whole.TakeBuffer();
        Assert.Equal(decoded.DecodedSize, new SizeI(stored.Width, stored.Height));
        RectI? region = mode == ResizeMode.Cover ? ServePlanner.CoverRegion(decoded.DecodedSize, plan.PreOrientationSize) : null;
        using PixelBuffer resized = Resampler.Resize(
            stored,
            plan.PreOrientationSize,
            new ResampleOptions { LinearLight = linearLight, SourceRegion = region },
            Ct
        );
        byte[] converted = new byte[resized.Width * resized.Height * 3];
        ColorTransform
            .Create(ColorProfile.Parse(icc), PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.Rgb8)
            .Transform(Tight(resized), converted, resized.Width * resized.Height);
        byte[] expected = Orient(converted, resized.Width, resized.Height, orientation, 3);

        Assert.Equal(plan.TargetSize, new SizeI(actual.Width, actual.Height));
        Assert.Equal(PixelFormat.Rgb8, actual.Format);
        Assert.Equal(1, actual.Orientation);
        Assert.Equal(expected, Tight(actual));
        Assert.Equal(ColorConversionOutcome.Converted, chain.Outcome);
        Assert.Null(chain.IgnoredProfileReason);
        Assert.Equal(linearLight, chain.LinearLightApplied);
    }

    [Fact]
    public void Scaled_decode_is_used()
    {
        var codec = new CountingJpeg();
        using IByteSource source = ByteSource.FromMemory(Jpeg(4096, 4096, PixelFormat.Rgb8));
        var request = new ServeRequest { Outputs = [WebP(400)] };

        DecodedOutputs decoded = ImageServer.DecodeOutputs(source, request, codec.Registry(), Ct);

        Assert.Equal(new SizeI(512, 512), codec.Header!.Size);
        Assert.Equal(new SizeI(512, 512), decoded.DecodedSize);
        PixelBuffer buffer = Assert.Single(decoded.Chains).TakeFrame();
        Assert.Equal(new SizeI(400, 400), new SizeI(buffer.Width, buffer.Height));
    }

    [Fact]
    public void Gray_stays_gray()
    {
        using IByteSource source = ByteSource.FromMemory(Jpeg(64, 48, PixelFormat.Gray8));

        DecodedOutputs gray = ImageServer.DecodeOutputs(
            source,
            new ServeRequest { Outputs = [WebP(32)] },
            CodecRegistry.CreateDefault(),
            Ct
        );
        DecodedOutputs rgb = ImageServer.DecodeOutputs(
            source,
            new ServeRequest { Outputs = [WebP(32) with { Profile = ColorProfile.SRgb }] },
            CodecRegistry.CreateDefault(),
            Ct
        );

        OutputChain grayChain = Assert.Single(gray.Chains);
        Assert.False(grayChain.ConvertsColour);
        Assert.Equal(ColorConversionOutcome.AssumedDefault, grayChain.Outcome);
        Assert.Equal(PixelFormat.Gray8, grayChain.TakeFrame().Format);
        OutputChain rgbChain = Assert.Single(rgb.Chains);
        Assert.True(rgbChain.ConvertsColour);
        Assert.Equal(PixelFormat.Rgb8, rgbChain.TakeFrame().Format);
    }

    [Fact]
    public void Cmyk_reports_linear_light_off()
    {
        byte[] file = File.ReadAllBytes(VerificationAssets.Path("conformance/jpeg/cases/synthetic-huff-base-cmyk-app14-q90.jpg"));
        Assert.SkipWhen(file.AsSpan().StartsWith("version https://git-lfs"u8), "the conformance LFS objects are not fetched");
        using IByteSource source = ByteSource.FromMemory(file);
        var request = new ServeRequest { Outputs = [WebP(16) with { LinearLight = true }] };

        DecodedOutputs decoded = ImageServer.DecodeOutputs(source, request, CodecRegistry.CreateDefault(), Ct);

        OutputChain chain = Assert.Single(decoded.Chains);
        Assert.False(chain.LinearLightApplied);
        Assert.Equal(ColorModel.Rgb, chain.TakeFrame().Format.ColorModel);
    }

    private static ServeOutput WebP(int box) =>
        new()
        {
            Destination = Stream.Null,
            FormatId = "webp",
            Size = new SizeI(box, box),
        };

    private static byte[] Jpeg(int width, int height, PixelFormat format, int orientation = 1)
    {
        using var image = PixelBuffer.Allocate(width, height, format);
        int channels = format.BytesPerPixel(0);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < channels; c++)
                    row[(x * channels) + c] = (byte)((x * (3 + c)) + (y * (5 - c)) + ((x ^ y) & 31));
            }
        }
        image.Orientation = orientation;
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("jpeg", [new EncodeFrame(image)], output, new JpegEncoderOptions(), Ct);
        return output.ToArray();
    }

    private static byte[] Tight(PixelBuffer buffer)
    {
        int rowBytes = buffer.Format.MinStride(0, buffer.Width);
        byte[] bytes = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(bytes.AsSpan(y * rowBytes));
        return bytes;
    }

    // Gathers each destination pixel from the stored pixels under ExifOrientationTransform's rule.
    private static byte[] Orient(byte[] stored, int width, int height, int orientation, int bytesPerPixel)
    {
        (bool transpose, bool flipX, bool flipY) = ExifOrientationTransform.For(orientation);
        int destWidth = transpose ? height : width;
        int destHeight = transpose ? width : height;
        byte[] oriented = new byte[stored.Length];
        for (int dy = 0; dy < destHeight; dy++)
        {
            for (int dx = 0; dx < destWidth; dx++)
            {
                int gx = flipX ? destWidth - 1 - dx : dx;
                int gy = flipY ? destHeight - 1 - dy : dy;
                (int sx, int sy) = transpose ? (gy, gx) : (gx, gy);
                stored
                    .AsSpan(((sy * width) + sx) * bytesPerPixel, bytesPerPixel)
                    .CopyTo(oriented.AsSpan(((dy * destWidth) + dx) * bytesPerPixel));
            }
        }
        return oriented;
    }

    private sealed class CountingJpeg : IImageCodec
    {
        private readonly JpegCodec _inner = new();

        public int Decodes { get; private set; }
        public ImageHeader? Header { get; private set; }

        public ImageFormatInfo Format => _inner.Format;
        public CodecCapabilities Capabilities => _inner.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => _inner.EncodeFormats;
        public MetadataSupport MetadataSupport => _inner.MetadataSupport;
        public int SniffLength => _inner.SniffLength;

        public CodecRegistry Registry() => CodecRegistry.CreateDefault().ToBuilder().Add(this, CodecPriority.Default + 1).Build();

        public bool Sniff(ReadOnlySpan<byte> header) => _inner.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            Decodes++;
            return _inner.Decode(source, request, new Recording(this, sink), cancellationToken);
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => _inner.Encode(frames, output, options, cancellationToken);

        private sealed class Recording(CountingJpeg owner, IPixelSink inner) : IPixelSink
        {
            public void Begin(ImageHeader header)
            {
                owner.Header = header;
                inner.Begin(header);
            }

            public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
                inner.WriteRows(plane, y, rowCount, rows, stride);
        }
    }
}
