using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Serving;

public sealed class StillServeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();

    [Fact]
    public void Three_tiers_from_one_jpeg()
    {
        using IByteSource source = ByteSource.FromMemory(Jpeg(2048, 1536, PixelFormat.Rgb8));
        var streams = new[] { new MemoryStream(), new MemoryStream(), new MemoryStream() };
        int[] boxes = [256, 512, 1024];
        var request = new ServeRequest { Outputs = [.. boxes.Select((box, i) => Output("webp", box, streams[i]))] };

        ServeResult result = ImageServer.Serve(source, request, Codecs, Ct);

        SizeI[] expected = [new(256, 192), new(512, 384), new(1024, 768)];
        for (int index = 0; index < 3; index++)
        {
            ImageInfo info = new WebPCodec().Identify(ByteSource.FromMemory(streams[index].ToArray()), DecodeLimits.Default, Ct);
            Assert.Equal(expected[index], new SizeI(info.Width, info.Height));
            Assert.Equal(expected[index], result.Outputs[index].Size);
            Assert.Equal(streams[index].Length, result.Outputs[index].BytesWritten);
            Assert.Equal("webp", result.Outputs[index].FormatId);
        }
    }

    [Fact]
    public void Alpha_flattened_for_jpeg_kept_for_webp_png()
    {
        using var image = PixelBuffer.Allocate(8, 8, PixelFormat.Rgba8);
        for (int y = 0; y < 8; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            row.Clear();
            for (int x = 0; x < 8; x++)
            {
                row[(x * 4) + 0] = 255;
                row[(x * 4) + 3] = 128;
            }
        }
        using IByteSource source = ByteSource.FromMemory(Encode("png", image, new PngEncoderOptions()));
        var background = new ColorRgba(0, 0, 255, 255);
        var jpeg = new MemoryStream();
        var webp = new MemoryStream();
        var png = new MemoryStream();
        var avif = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs =
            [
                Output("jpeg", 8, jpeg) with
                {
                    Background = background,
                },
                Output("webp", 8, webp) with
                {
                    Encoder = new WebPEncoderOptions { Lossless = true },
                },
                Output("png", 8, png),
                Output("avif", 8, avif) with
                {
                    Encoder = new AvifEncoderOptions { Speed = 9 },
                },
            ],
        };

        ImageServer.Serve(source, request, Codecs, Ct);

        // By hand: Rgba8 to JPEG's Rgb8, flattened over blue: (255·128 + 0·127 + 127) / 255 = 128 red, 127 blue.
        using var flat = PixelBuffer.Allocate(8, 8, PixelFormat.Rgb8);
        for (int y = 0; y < 8; y++)
        {
            Span<byte> row = flat.GetRow(0, y);
            for (int x = 0; x < 8; x++)
            {
                row[(x * 3) + 0] = 128;
                row[(x * 3) + 1] = 0;
                row[(x * 3) + 2] = 127;
            }
        }
        Assert.Equal(PixelFormat.Rgb8, OutputEncoder.ChooseFormat(new JpegCodec(), PixelFormat.Rgba8, "jpeg", null));
        using PixelBuffer expected = Decode(Encode("jpeg", flat, new JpegEncoderOptions()));
        using PixelBuffer actual = Decode(jpeg.ToArray());
        Assert.Equal(Bytes(expected), Bytes(actual));
        using PixelBuffer keptWebP = Decode(webp.ToArray());
        using PixelBuffer keptPng = Decode(png.ToArray());
        Assert.Equal(128, keptWebP.GetRow(0, 0)[3]);
        Assert.Equal(PixelFormat.Rgba8, keptPng.Format);
        Assert.Equal(128, keptPng.GetRow(0, 0)[3]);
        byte[] keptAvif = avif.ToArray();
        Assert.True(keptAvif.AsSpan().IndexOf("auxl"u8) >= 0, "The AVIF file has no auxl reference.");
        Assert.True(keptAvif.AsSpan().IndexOf("urn:mpeg:mpegB:cicp:systems:auxiliary:alpha"u8) >= 0);
    }

    public static TheoryData<string, EncoderOptions?> CodecOutputs() =>
        new()
        {
            {
                "avif",
                new AvifEncoderOptions { Speed = 9, Quality = 60 }
            },
            {
                "heic",
                new HeicEncoderOptions { Fast = true, Quality = 60 }
            },
            { "heic", null },
        };

    // A served AVIF or HEIC is the bytes its codec writes for the same pixels and options: a PNG source at its own size
    // passes the resampler and the sRGB colour step unchanged.
    [Theory]
    [MemberData(nameof(CodecOutputs))]
    public void An_output_is_the_codecs_encode_of_the_same_pixels(string format, EncoderOptions? options)
    {
        using var image = PixelBuffer.Allocate(40, 24, PixelFormat.Rgb8);
        for (int y = 0; y < 24; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < 40; x++)
            {
                row[x * 3] = (byte)(x * 6);
                row[(x * 3) + 1] = (byte)(y * 10);
                row[(x * 3) + 2] = (byte)((x + y) * 4);
            }
        }
        var output = new MemoryStream();

        ImageServer.Serve(
            ByteSource.FromMemory(Encode("png", image, new PngEncoderOptions())),
            new ServeRequest { Outputs = [Output(format, 40, output) with { Encoder = options }] },
            Codecs,
            Ct
        );

        Assert.Equal(Encode(format, image, options ?? new EncoderOptions()), output.ToArray());
    }

    public static TheoryData<string, EncoderOptions> BlockCodecs() =>
        new()
        {
            {
                "avif",
                new AvifEncoderOptions { Speed = 9, Quality = 100 }
            },
            {
                "heic",
                new HeicEncoderOptions { Fast = true, Quality = 100 }
            },
            {
                "jpeg",
                new JpegEncoderOptions { Quality = 100 }
            },
            {
                "jpeg",
                new JpegEncoderOptions { Quality = 100, Subsampling = ChromaSubsampling.Y444 }
            },
        };

    // Two columns of noise fill blocks eight or sixteen samples wide, so the file is several times what its pixels alone
    // would take.
    [Theory]
    [MemberData(nameof(BlockCodecs))]
    public void A_thin_noisy_output_fits_its_reservation(string format, EncoderOptions options)
    {
        using var image = PixelBuffer.Allocate(2, 16_000, PixelFormat.Rgba16);
        var noise = new Random(4);
        for (int y = 0; y < image.Height; y++)
            noise.NextBytes(image.GetRow(0, y));
        var output = new MemoryStream();

        ImageServer.Serve(
            ByteSource.FromMemory(Encode("png", image, new PngEncoderOptions())),
            new ServeRequest { Outputs = [Output(format, 16_000, output) with { Encoder = options }] },
            Codecs,
            Ct
        );

        ImageInfo info = Identify(output.ToArray());
        Assert.Equal((2, 16_000), (info.Width, info.Height));
    }

    [Fact]
    public void Gray_jpeg_serves_monochrome_avif()
    {
        using IByteSource source = ByteSource.FromMemory(Jpeg(64, 48, PixelFormat.Gray8));
        var avif = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs = [Output("avif", 64, avif) with { Encoder = new AvifEncoderOptions { Speed = 9 } }],
        };

        ImageServer.Serve(source, request, Codecs, Ct);

        // av1C's third byte: tier, high_bitdepth, twelve_bit, monochrome, subsampling x and y, sample position.
        byte[] file = avif.ToArray();
        int av1C = file.AsSpan().IndexOf("av1C"u8);
        Assert.True(av1C > 0, "The AVIF file has no av1C box.");
        Assert.Equal(-1, file.AsSpan(av1C + 4).IndexOf("av1C"u8));
        Assert.Equal(1, (file[av1C + 6] >> 4) & 1);
    }

    [Fact]
    public void Metadata_stripped_by_default()
    {
        ImageMetadata blocks = MetadataWriter.Apply(
            new ImageMetadata(),
            new MetadataEdit()
                .SetGps(48.85, 2.35, null)
                .SetOrientation(6)
                .SetXmpProperty(MwgSlots.Tiff, "Orientation", XmpProperty.Simple("6"))
                .SetIptc(2, 120, ["caption"]),
            "jpeg"
        );
        Assert.NotNull(blocks.Exif);
        Assert.NotNull(blocks.Xmp);
        Assert.NotNull(blocks.Iptc);
        using IByteSource source = ByteSource.FromMemory(Jpeg(32, 24, PixelFormat.Rgb8, 6, blocks));

        var plain = new MemoryStream();
        ImageServer.Serve(source, new ServeRequest { Outputs = [Output("jpeg", 64, plain)] }, Codecs, Ct);
        MetadataSet none = MetadataReader.Read(ByteSource.FromMemory(plain.ToArray()), cancellationToken: Ct);
        Assert.Null(none.Exif);
        Assert.Null(none.Xmp);
        Assert.Null(none.Iptc);

        var all = new MemoryStream();
        ServeResult kept = ImageServer.Serve(
            source,
            new ServeRequest { Outputs = [Output("jpeg", 64, all) with { Metadata = MetadataScope.All }] },
            Codecs,
            Ct
        );
        MetadataSet everything = MetadataReader.Read(ByteSource.FromMemory(all.ToArray()), cancellationToken: Ct);
        Assert.Equal(1, ExifOrientation.Read(everything.ToBlocks().Exif));
        Assert.Equal("1", everything.Xmp!.Get(MwgSlots.Tiff, "Orientation")!.Value);
        Assert.NotNull(everything.Iptc);
        Assert.Empty(kept.Outputs[0].MetadataWarnings);

        // IFD0 lies past the end of the block, so its orientation cannot be written.
        byte[] truncated = [0x49, 0x49, 0x2A, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00];
        using IByteSource broken = ByteSource.FromMemory(Jpeg(32, 24, PixelFormat.Rgb8, 1, new ImageMetadata(Exif: truncated)));
        var dropped = new MemoryStream();
        ServeResult droppedResult = ImageServer.Serve(
            broken,
            new ServeRequest { Outputs = [Output("jpeg", 64, dropped) with { Metadata = MetadataScope.All }] },
            Codecs,
            Ct
        );
        Assert.Null(MetadataReader.Read(ByteSource.FromMemory(dropped.ToArray()), cancellationToken: Ct).Exif);
        Assert.Equal(MetadataWarningKind.Exif, Assert.Single(droppedResult.Outputs[0].MetadataWarnings).Kind);

        var webp = new MemoryStream();
        ServeResult toWebP = ImageServer.Serve(
            source,
            new ServeRequest { Outputs = [Output("webp", 64, webp) with { Metadata = MetadataScope.All }] },
            Codecs,
            Ct
        );
        Assert.Null(MetadataReader.Read(ByteSource.FromMemory(webp.ToArray()), cancellationToken: Ct).Iptc);
        Assert.Equal(MetadataWarningKind.Iptc, Assert.Single(toWebP.Outputs[0].MetadataWarnings).Kind);
    }

    [Fact]
    public void Profile_handling()
    {
        byte[] p3 = ColorProfile.DisplayP3.ToIcc().ToArray();
        byte[] file = JpegIccFixture.WithProfile(Jpeg(40, 30, PixelFormat.Rgb8), p3);
        using IByteSource source = ByteSource.FromMemory(file);

        var srgb = new MemoryStream();
        ServeResult result = ImageServer.Serve(source, new ServeRequest { Outputs = [Output("png", 64, srgb)] }, Codecs, Ct);
        using PixelBuffer stored = Decode(file);
        byte[] expected = new byte[40 * 30 * 3];
        ColorTransform
            .Create(ColorProfile.DisplayP3, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.Rgb8)
            .Transform(Bytes(stored), expected, 40 * 30);
        using PixelBuffer served = Decode(srgb.ToArray());
        Assert.Equal(expected, Bytes(served));
        Assert.Null(Identify(srgb.ToArray()).IccProfile);
        Assert.Equal(ColorConversionOutcome.Converted, result.Outputs[0].ColorOutcome);

        var kept = new MemoryStream();
        ImageServer.Serve(
            source,
            new ServeRequest { Outputs = [Output("png", 64, kept) with { Profile = ColorProfile.DisplayP3 }] },
            Codecs,
            Ct
        );
        Assert.Equal(p3, Identify(kept.ToArray()).IccProfile);
    }

    [Fact]
    public void Nothing_written_on_failure()
    {
        using IByteSource source = ByteSource.FromMemory(Jpeg(64, 48, PixelFormat.Rgb8));
        CodecRegistry codecs = CodecRegistry.CreateDefault().ToBuilder().Add(new FailingEncoder(), CodecPriority.Default).Build();
        var first = new MemoryStream();
        var second = new MemoryStream();
        var request = new ServeRequest { Outputs = [Output("png", 32, first), Output(FailingEncoder.Id, 32, second)] };

        var error = Assert.Throws<CodecFaultException>(() => ImageServer.Serve(source, request, codecs, Ct));

        Assert.Contains(FailingEncoder.Id, error.Message, StringComparison.Ordinal);
        Assert.Equal(0, first.Length);
        Assert.Equal(0, second.Length);
    }

    [Fact]
    public void Result_reports()
    {
        byte[] corrupt = [.. ColorProfile.DisplayP3.ToIcc().ToArray().AsSpan(0, 200)];
        using IByteSource source = ByteSource.FromMemory(JpegIccFixture.WithProfile(Jpeg(64, 48, PixelFormat.Rgb8), corrupt));
        var output = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs = [Output("webp", 32, output) with { LinearLight = true, Metadata = MetadataScope.All }],
        };

        ServeResult result = ImageServer.Serve(source, request, Codecs, Ct);

        ServedImage served = Assert.Single(result.Outputs);
        Assert.Equal(new SizeI(32, 24), served.Size);
        Assert.Equal("webp", served.FormatId);
        Assert.Equal(1, served.FrameCount);
        Assert.Equal(output.Length, served.BytesWritten);
        Assert.Equal(ColorConversionOutcome.ProfileIgnored, served.ColorOutcome);
        Assert.NotNull(served.IgnoredProfileReason);
        Assert.True(served.LinearLightApplied);
        Assert.Empty(served.MetadataWarnings);
        ImageInfo decoded = Codecs.Decode(source, new DecodeRequest(), new BufferSink(), null, Ct);
        Assert.Equal(decoded.Warnings, result.Source.Warnings);
        Assert.Equal(new SizeI(32, 24), result.DecodedSize);

        using IByteSource large = ByteSource.FromMemory(Jpeg(4096, 4096, PixelFormat.Rgb8));
        ServeResult scaled = ImageServer.Serve(
            large,
            new ServeRequest { Outputs = [Output("webp", 400, new MemoryStream())] },
            Codecs,
            Ct
        );
        Assert.Equal(new SizeI(512, 512), scaled.DecodedSize);
    }

    [Fact]
    public void Sixteen_bit_noise_serves_to_png()
    {
        using var image = PixelBuffer.Allocate(256, 256, PixelFormat.Rgb16);
        var random = new Random(20261213);
        for (int y = 0; y < 256; y++)
            random.NextBytes(image.GetRow(0, y)[..(256 * 6)]);
        byte[] file = Encode("png", image, new PngEncoderOptions());
        using var destination = new MemoryStream();

        ServeResult result = ImageServer.Serve(
            ByteSource.FromMemory(file),
            new ServeRequest { Outputs = [Output("png", 256, destination)] },
            Codecs,
            Ct
        );

        // Raw 16-bit RGB noise does not compress: the file holds more than its 6 bytes per pixel.
        Assert.True(destination.Length > 256 * 256 * 6, $"the output holds {destination.Length} bytes");
        Assert.Equal(destination.Length, result.Outputs[0].BytesWritten);
        using PixelBuffer served = Decode(destination.ToArray());
        Assert.Equal(PixelFormat.Rgb16, served.Format);
        Assert.Equal(Bytes(image), Bytes(served));
    }

    // JPEG 2000 is a source and an output: a 16-bit RGB picture serves at its own size to a tiled lossless file with its
    // samples kept, and the lossy options reach the encoder.
    [Fact]
    public void Sixteen_bit_jpeg_2000_serves_to_jpeg_2000()
    {
        using var image = PixelBuffer.Allocate(96, 80, PixelFormat.Rgb16);
        var random = new Random(20261223);
        for (int y = 0; y < 80; y++)
            random.NextBytes(image.GetRow(0, y)[..(96 * 6)]);
        byte[] file = Encode("jpeg2000", image, new Jpeg2000EncoderOptions());
        using var lossless = new MemoryStream();
        using var lossy = new MemoryStream();
        var tiled = new Jpeg2000EncoderOptions { TileSize = 64 };
        var small = new Jpeg2000EncoderOptions { CompressionRatios = [20] };

        ServeResult result = ImageServer.Serve(
            ByteSource.FromMemory(file),
            new ServeRequest
            {
                Outputs =
                [
                    Output("jpeg2000", 96, lossless) with
                    {
                        Encoder = tiled,
                    },
                    Output("jpeg2000", 96, lossy) with
                    {
                        Encoder = small,
                    },
                ],
            },
            Codecs,
            Ct
        );

        Assert.Equal(("jpeg2000", new SizeI(96, 80)), (result.Outputs[0].FormatId, result.Outputs[0].Size));
        using PixelBuffer served = Decode(lossless.ToArray());
        Assert.Equal(PixelFormat.Rgb16, served.Format);
        Assert.Equal(Bytes(image), Bytes(served));
        Assert.InRange(lossy.Length, 1, 96 * 80 * 6 / 20 + 256);
    }

    // A bare codestream carries no alpha, so it is flattened as for JPEG: (255 x 128 + 127) / 255 = 128 red over blue.
    [Fact]
    public void Alpha_is_flattened_into_a_bare_jpeg_2000_codestream()
    {
        using var image = PixelBuffer.Allocate(16, 8, PixelFormat.Rgba8);
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 16; x++)
            ((ReadOnlySpan<byte>)[255, 0, 0, 128]).CopyTo(image.GetRow(0, y)[(x * 4)..]);
        using var bare = new MemoryStream();
        using var file = new MemoryStream();
        ServeOutput output = Output("jpeg2000", 16, bare) with { Background = new ColorRgba(0, 0, 255, 255) };

        ImageServer.Serve(
            ByteSource.FromMemory(Encode("png", image, new PngEncoderOptions())),
            new ServeRequest
            {
                Outputs =
                [
                    output with
                    {
                        Encoder = new Jpeg2000EncoderOptions { Container = Jpeg2000Container.Codestream },
                    },
                    output with
                    {
                        Destination = file,
                    },
                ],
            },
            Codecs,
            Ct
        );

        using PixelBuffer flat = Decode(bare.ToArray());
        using PixelBuffer kept = Decode(file.ToArray());
        Assert.Equal(PixelFormat.Rgb8, flat.Format);
        Assert.Equal([128, 0, 127], flat.GetRow(0, 7)[^3..].ToArray());
        Assert.Equal(PixelFormat.Rgba8, kept.Format);
        Assert.Equal([255, 0, 0, 128], kept.GetRow(0, 7)[..4].ToArray());
    }

    // TIFF is a source and an output: a 16-bit RGB page in LZW serves at its own size to Deflate with its samples kept.
    [Fact]
    public void Sixteen_bit_tiff_serves_to_tiff()
    {
        using var image = PixelBuffer.Allocate(64, 48, PixelFormat.Rgb16);
        var random = new Random(20261222);
        for (int y = 0; y < 48; y++)
            random.NextBytes(image.GetRow(0, y)[..(64 * 6)]);
        byte[] file = Encode("tiff", image, new TiffEncoderOptions());
        using var destination = new MemoryStream();
        var deflate = new TiffEncoderOptions { Compression = TiffCompression.Zip };

        ServeResult result = ImageServer.Serve(
            ByteSource.FromMemory(file),
            new ServeRequest { Outputs = [Output("tiff", 64, destination) with { Encoder = deflate }] },
            Codecs,
            Ct
        );

        Assert.Equal(("tiff", new SizeI(64, 48)), (result.Outputs[0].FormatId, result.Outputs[0].Size));
        Assert.Equal(destination.Length, result.Outputs[0].BytesWritten);
        using PixelBuffer served = Decode(destination.ToArray());
        Assert.Equal(PixelFormat.Rgb16, served.Format);
        Assert.Equal(Bytes(image), Bytes(served));
    }

    private static ServeOutput Output(string format, int box, Stream destination) =>
        new()
        {
            Destination = destination,
            FormatId = format,
            Size = new SizeI(box, box),
        };

    private static byte[] Jpeg(int width, int height, PixelFormat format, int orientation = 1, ImageMetadata? metadata = null)
    {
        using var image = PixelBuffer.Allocate(width, height, format);
        int channels = format.BytesPerPixel(0);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width * channels; x++)
                row[x] = (byte)((x * 7) + (y * 3));
        }
        image.Orientation = orientation;
        return Encode("jpeg", image, new JpegEncoderOptions { Metadata = metadata });
    }

    private static byte[] Encode(string format, PixelBuffer image, EncoderOptions options)
    {
        using var output = new MemoryStream();
        Codecs.Encode(format, [new EncodeFrame(image)], output, options, Ct);
        return output.ToArray();
    }

    private static PixelBuffer Decode(byte[] file)
    {
        using var sink = new BufferSink();
        Codecs.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, null, Ct);
        return sink.TakeBuffer();
    }

    private static ImageInfo Identify(byte[] file) =>
        Codecs.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, null, Ct);

    private static byte[] Bytes(PixelBuffer buffer)
    {
        int rowBytes = buffer.Format.MinStride(0, buffer.Width);
        byte[] bytes = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(bytes.AsSpan(y * rowBytes));
        return bytes;
    }

    private sealed class FailingEncoder : IImageCodec
    {
        public const string Id = "failing";

        public ImageFormatInfo Format { get; } = new(Id, "Failing", ["image/x-failing"], [".failing"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Encode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Rgb8];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 0;

        public bool Sniff(ReadOnlySpan<byte> header) => false;

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            output.WriteByte(1);
            throw new InvalidOperationException("The failing encoder fails.");
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    public void Float_pixels_with_alpha_are_flattened_for_jpeg_and_keep_it_in_png(int dxgiFormat)
    {
        // Half red over blue, as DXGI_FORMAT_R32G32B32A32_FLOAT (2) and R16G16B16A16_FLOAT (10).
        using IByteSource source = ByteSource.FromMemory(FloatDds(dxgiFormat, 8, [1f, 0f, 0f, 0.5f]));
        var jpeg = new MemoryStream();
        var png = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs =
            [
                Output("jpeg", 8, jpeg) with
                {
                    Background = new ColorRgba(0, 0, 255, 255),
                    Encoder = new JpegEncoderOptions { Quality = 100 },
                },
                Output("png", 8, png),
            ],
        };

        ImageServer.Serve(source, request, Codecs, Ct);

        using PixelBuffer flat = Decode(jpeg.ToArray());
        ReadOnlySpan<byte> pixel = flat.GetRow(0, 4)[12..15];
        Assert.InRange(pixel[0], 124, 131);
        Assert.InRange(pixel[1], 0, 4);
        Assert.InRange(pixel[2], 124, 131);
        using PixelBuffer kept = Decode(png.ToArray());
        Assert.Equal(PixelFormat.Rgba8, kept.Format);
        Assert.Equal(new byte[] { 255, 0, 0, 128 }, kept.GetRow(0, 0)[..4].ToArray());
    }

    private static byte[] FloatDds(int dxgiFormat, int side, float[] pixel)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write("DDS "u8);
        writer.Write(124);
        writer.Write(0x1007); // caps, height, width, pixel format
        writer.Write(side);
        writer.Write(side);
        writer.Write(new byte[4 * 14]);
        writer.Write(32);
        writer.Write(4); // FourCC
        writer.Write("DX10"u8);
        writer.Write(new byte[20]);
        writer.Write(0x1000); // texture
        writer.Write(new byte[16]);
        writer.Write(dxgiFormat);
        writer.Write(3); // Texture2D
        writer.Write(0);
        writer.Write(1);
        writer.Write(0);
        for (int i = 0; i < side * side; i++)
        {
            foreach (float value in pixel)
            {
                if (dxgiFormat == 2)
                    writer.Write(value);
                else
                    writer.Write((Half)value);
            }
        }
        return file.ToArray();
    }
}
