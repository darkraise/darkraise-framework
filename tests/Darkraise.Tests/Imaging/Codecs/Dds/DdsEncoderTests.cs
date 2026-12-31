using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Tests.Textures;
using Darkraise.Imaging.Textures;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Dds;

// The DDS encoder, checked through the DDS decoder: what is written must read back as the texture that was asked for.
public sealed class DdsEncoderTests
{
    private static readonly DdsCodec Codec = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] Encode(PixelBuffer image, DdsEncoderOptions options)
    {
        using var output = new MemoryStream();
        DdsEncoder.Encode(image, output, options, Ct);
        return output.ToArray();
    }

    private static byte[] Encode(IReadOnlyList<PixelBuffer> frames, DdsEncoderOptions options)
    {
        using var output = new MemoryStream();
        DdsEncoder.Encode(frames, output, options, Ct);
        return output.ToArray();
    }

    private static DdsTextureInfo Describe(byte[] file)
    {
        using var source = ByteSource.FromMemory(file);
        return DdsCodec.Describe(source, DecodeLimits.Default, Ct);
    }

    // A frame of the file as Rgba8, whatever the stored format decodes to.
    private static PixelBuffer Decode(byte[] file, int frame = 0)
    {
        using var source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        Codec.Decode(source, new DecodeRequest { Frame = frame }, sink, Ct);
        using PixelBuffer decoded = sink.TakeBuffer();
        return TextureImages.Convert(decoded, PixelFormat.Rgba8);
    }

    // ---------------------------------------------------------------- uncompressed

    [Fact]
    public void Uncompressed_formats_read_back_exactly_with_either_header()
    {
        using PixelBuffer image = TextureImages.Make(
            7,
            5,
            (x, y) => ((byte)(x * 30), (byte)(y * 50), (byte)(x + y), (byte)(255 - x))
        );
        foreach (DdsTextureFormat format in new[] { DdsTextureFormat.Rgba8, DdsTextureFormat.Bgra8 })
        {
            foreach (bool legacy in new[] { false, true })
            {
                byte[] file = Encode(image, new DdsEncoderOptions { Format = format, LegacyHeader = legacy });
                DdsTextureInfo texture = Describe(file);
                using PixelBuffer decoded = Decode(file);

                Assert.Equal(!legacy, texture.HasDx10Header);
                Assert.False(texture.IsBlockCompressed);
                Assert.Equal((7, 5, 1), (texture.Width, texture.Height, texture.MipCount));
                Assert.Equal(TextureImages.Bytes(image), TextureImages.Bytes(decoded));
            }
        }
    }

    [Fact]
    public void The_header_names_the_format_and_its_srgb_form()
    {
        using PixelBuffer image = TextureImages.Smooth(8, 8);
        (DdsTextureFormat Format, bool Srgb, bool Legacy, string Name)[] cases =
        [
            (DdsTextureFormat.Rgba8, false, false, "R8G8B8A8_UNORM"),
            (DdsTextureFormat.Rgba8, true, false, "R8G8B8A8_UNORM_SRGB"),
            (DdsTextureFormat.Bgra8, true, false, "B8G8R8A8_UNORM_SRGB"),
            (DdsTextureFormat.Bc1, false, false, "BC1_UNORM"),
            (DdsTextureFormat.Bc1, true, false, "BC1_UNORM_SRGB"),
            (DdsTextureFormat.Bc3, true, false, "BC3_UNORM_SRGB"),
            (DdsTextureFormat.Bc4, true, false, "BC4_UNORM"),
            (DdsTextureFormat.Bc5, true, false, "BC5_UNORM"),
            (DdsTextureFormat.Bc7, false, false, "BC7_UNORM"),
            (DdsTextureFormat.Bc7, true, false, "BC7_UNORM_SRGB"),
            (DdsTextureFormat.Bc1, true, true, "DXT1"),
            (DdsTextureFormat.Bc3, false, true, "DXT5"),
            (DdsTextureFormat.Bc4, false, true, "ATI1"),
            (DdsTextureFormat.Bc5, false, true, "ATI2"),
        ];
        foreach (var (format, srgb, legacy, name) in cases)
        {
            DdsTextureInfo texture = Describe(
                Encode(
                    image,
                    new DdsEncoderOptions
                    {
                        Format = format,
                        Srgb = srgb,
                        LegacyHeader = legacy,
                    }
                )
            );

            Assert.Equal(name, texture.FormatName);
            Assert.Equal(!legacy, texture.HasDx10Header);
            Assert.Equal(DdsDimension.Texture2D, texture.Dimension);
            Assert.Equal(srgb && !legacy && name.EndsWith("_SRGB", StringComparison.Ordinal), texture.IsSrgb);
        }
    }

    // ---------------------------------------------------------------- block formats

    [Fact]
    public void Block_formats_decode_close_to_a_smooth_image()
    {
        using PixelBuffer image = TextureImages.Smooth(64, 48);
        (DdsTextureFormat Format, int Channels, double Floor)[] cases =
        [
            (DdsTextureFormat.Bc1, 3, 34),
            (DdsTextureFormat.Bc3, 4, 34),
            (DdsTextureFormat.Bc4, 1, 44),
            (DdsTextureFormat.Bc5, 2, 44),
            (DdsTextureFormat.Bc7, 4, 40),
        ];
        foreach (var (format, channels, floor) in cases)
        {
            foreach (DdsQuality quality in Enum.GetValues<DdsQuality>())
            {
                using PixelBuffer decoded = Decode(Encode(image, new DdsEncoderOptions { Format = format, Quality = quality }));

                double psnr = TextureImages.Psnr(image, decoded, channels);
                Assert.True(psnr >= floor, $"{format} at {quality} gives {psnr:F2} dB; the floor is {floor}");
            }
        }
    }

    [Fact]
    public void Bc7_quality_levels_never_lose_to_a_faster_one_on_a_hard_image()
    {
        // Two colour populations split along a diagonal: what the two-subset modes exist for.
        using PixelBuffer image = TextureImages.Make(
            32,
            32,
            (x, y) =>
                x + y < 30
                    ? ((byte)(200 + (x % 5)), (byte)(20 + y), (byte)30, (byte)255)
                    : ((byte)10, (byte)(90 + x), (byte)(220 - y), (byte)255)
        );
        double last = 0;
        foreach (DdsQuality quality in Enum.GetValues<DdsQuality>())
        {
            using PixelBuffer decoded = Decode(
                Encode(image, new DdsEncoderOptions { Format = DdsTextureFormat.Bc7, Quality = quality })
            );
            double psnr = TextureImages.Psnr(image, decoded, 4);

            Assert.True(psnr >= last, $"{quality} gives {psnr:F2} dB, below the {last:F2} dB of the level before");
            last = psnr;
        }
        Assert.True(last >= 40, $"the slow level gives {last:F2} dB");
    }

    [Fact]
    public void Solid_colours_survive_every_block_format()
    {
        using PixelBuffer image = TextureImages.Solid(8, 8, 201, 77, 34, 255);
        (DdsTextureFormat Format, int Channels, int Tolerance)[] cases =
        [
            (DdsTextureFormat.Bc1, 3, 4),
            (DdsTextureFormat.Bc3, 4, 4),
            (DdsTextureFormat.Bc4, 1, 0),
            (DdsTextureFormat.Bc5, 2, 0),
            (DdsTextureFormat.Bc7, 4, 1),
        ];
        foreach (var (format, channels, tolerance) in cases)
        {
            using PixelBuffer decoded = Decode(Encode(image, new DdsEncoderOptions { Format = format }));

            Assert.True(
                TextureImages.MaxDifference(image, decoded, channels) <= tolerance,
                $"{format} moves a solid colour by {TextureImages.MaxDifference(image, decoded, channels)}"
            );
        }
    }

    [Fact]
    public void Bc7_keeps_opaque_pixels_opaque_and_carries_alpha()
    {
        using PixelBuffer opaque = TextureImages.Smooth(16, 16);
        using PixelBuffer decodedOpaque = Decode(Encode(opaque, new DdsEncoderOptions { Format = DdsTextureFormat.Bc7 }));
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
                Assert.Equal(255, TextureImages.At(decodedOpaque, x, y).A);
        }

        using PixelBuffer faded = TextureImages.Make(16, 16, (x, y) => (40 + (x * 4), 200 - (x * 3), 90 + y, x * 17));
        using PixelBuffer decodedFaded = Decode(Encode(faded, new DdsEncoderOptions { Format = DdsTextureFormat.Bc7 }));
        Assert.True(TextureImages.Psnr(faded, decodedFaded, 4) >= 40, $"{TextureImages.Psnr(faded, decodedFaded, 4):F2} dB");
        Assert.Equal(0, TextureImages.At(decodedFaded, 0, 3).A);
    }

    [Fact]
    public void Alpha_handling_changes_what_is_stored()
    {
        using PixelBuffer image = TextureImages.Make(8, 8, (x, _) => ((byte)200, (byte)100, (byte)50, (byte)(x < 4 ? 40 : 220)));

        using PixelBuffer opaque = Decode(
            Encode(image, new DdsEncoderOptions { Format = DdsTextureFormat.Rgba8, Alpha = DdsAlphaHandling.Opaque })
        );
        Assert.Equal((200, 100, 50, 255), TextureImages.At(opaque, 0, 0));

        using PixelBuffer premultiplied = Decode(
            Encode(image, new DdsEncoderOptions { Format = DdsTextureFormat.Rgba8, Alpha = DdsAlphaHandling.Premultiplied })
        );
        Assert.Equal((31, 16, 8, 40), TextureImages.At(premultiplied, 0, 0));

        using PixelBuffer cutout = Decode(
            Encode(image, new DdsEncoderOptions { Format = DdsTextureFormat.Bc1, Alpha = DdsAlphaHandling.Cutout })
        );
        Assert.Equal(0, TextureImages.At(cutout, 1, 1).A);
        Assert.Equal(255, TextureImages.At(cutout, 6, 6).A);
        Assert.InRange(TextureImages.At(cutout, 6, 6).R, 196, 204);

        // Without cutout BC1 is written opaque, whatever the alpha.
        using PixelBuffer straight = Decode(Encode(image, new DdsEncoderOptions { Format = DdsTextureFormat.Bc1 }));
        Assert.Equal(255, TextureImages.At(straight, 1, 1).A);
    }

    [Fact]
    public void Sizes_that_are_not_multiples_of_four_keep_their_size()
    {
        foreach ((int width, int height) in new[] { (1, 1), (5, 3), (9, 2), (3, 17) })
        {
            using PixelBuffer image = TextureImages.Make(width, height, (x, y) => (100 + (x * 3), 50 + (y * 2), 0, 255));
            foreach (DdsTextureFormat format in Enum.GetValues<DdsTextureFormat>())
            {
                byte[] file = Encode(image, new DdsEncoderOptions { Format = format, Mipmaps = DdsMipmaps.Full });
                DdsTextureInfo texture = Describe(file);
                using PixelBuffer decoded = Decode(file);

                Assert.Equal((width, height), (decoded.Width, decoded.Height));
                Assert.Equal(MipChain.LevelCount(width, height), texture.MipCount);
                Assert.True(TextureImages.Psnr(image, decoded, format == DdsTextureFormat.Bc4 ? 1 : 2) >= 30);
            }
        }
    }

    [Fact]
    public void Encoding_twice_gives_the_same_bytes()
    {
        using PixelBuffer image = TextureImages.Smooth(128, 96);
        var options = new DdsEncoderOptions { Format = DdsTextureFormat.Bc7, Mipmaps = DdsMipmaps.Full };

        Assert.Equal(Encode(image, options), Encode(image, options));
    }

    // ---------------------------------------------------------------- mip levels, arrays and cubes

    [Fact]
    public void Mip_generation_stores_the_levels_asked_for()
    {
        using PixelBuffer image = TextureImages.Smooth(20, 12);

        DdsTextureInfo full = Describe(
            Encode(image, new DdsEncoderOptions { Format = DdsTextureFormat.Bc3, Mipmaps = DdsMipmaps.Full })
        );
        Assert.Equal(5, full.MipCount);
        Assert.Equal(
            [(20, 12), (10, 6), (5, 3), (2, 1), (1, 1)],
            full.SubImages.Select(sub => (sub.Width, sub.Height)).ToArray()
        );

        var counted = new DdsEncoderOptions
        {
            Format = DdsTextureFormat.Rgba8,
            Mipmaps = DdsMipmaps.Count,
            MipCount = 3,
        };
        Assert.Equal(3, Describe(Encode(image, counted)).MipCount);
        Assert.Equal(5, Describe(Encode(image, counted with { MipCount = 40 })).MipCount);
        Assert.Equal(1, Describe(Encode(image, counted with { Mipmaps = DdsMipmaps.None })).MipCount);
    }

    [Fact]
    public void A_generated_level_is_the_average_of_the_level_above()
    {
        using PixelBuffer image = TextureImages.Make(
            4,
            4,
            (x, y) => (x + y) % 2 == 0 ? ((byte)200, (byte)0, (byte)40, (byte)255) : ((byte)100, (byte)80, (byte)40, (byte)255)
        );
        byte[] file = Encode(image, new DdsEncoderOptions { Format = DdsTextureFormat.Rgba8, Mipmaps = DdsMipmaps.Full });

        using PixelBuffer half = Decode(file, 1);
        Assert.Equal((2, 2), (half.Width, half.Height));
        Assert.Equal((150, 40, 40, 255), TextureImages.At(half, 1, 0));
    }

    [Theory]
    [InlineData(false, 128)]
    [InlineData(true, 188)]
    public void A_premultiplied_level_is_the_average_of_the_level_above_as_stored(bool srgb, int red)
    {
        // Opaque red beside transparent black: half the light, so 188 where the average is taken in linear light.
        using PixelBuffer image = TextureImages.Make(2, 2, (x, _) => x == 0 ? (255, 0, 0, 255) : (0, 0, 0, 0));
        var options = new DdsEncoderOptions
        {
            Format = DdsTextureFormat.Rgba8,
            Mipmaps = DdsMipmaps.Full,
            Alpha = DdsAlphaHandling.Premultiplied,
            Srgb = srgb,
        };

        using PixelBuffer level = Decode(Encode(image, options), 1);

        Assert.Equal((red, 0, 0, 128), TextureImages.At(level, 0, 0));
    }

    [Fact]
    public void An_image_too_large_for_the_working_pixels_is_refused_as_an_argument()
    {
        // 23,200 pixels a side are a 269 MB surface in BC4, but more than 2 GiB of RGBA.
        using var pixels = new UnreadableMemory(23_200 * 23_200);
        using PixelBuffer image = PixelBuffer.Wrap(pixels.Memory, 23_200, 23_200, PixelFormat.Gray8, 23_200);
        var options = new DdsEncoderOptions { Format = DdsTextureFormat.Bc4 };

        Assert.Throws<ArgumentException>(() => DdsEncoder.EncodeSurface(image, options, Ct));
        Assert.Throws<ArgumentException>(() => Encode(image, options));
    }

    // Memory of any length that holds nothing: a refusal must come before it is read.
    private sealed class UnreadableMemory(int length) : System.Buffers.MemoryManager<byte>
    {
        public override Memory<byte> Memory => CreateMemory(length);

        public override Span<byte> GetSpan() => throw new NotSupportedException();

        public override System.Buffers.MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

        public override void Unpin() { }

        protected override void Dispose(bool disposing) { }
    }

    [Fact]
    public void Supplied_mip_levels_are_stored_as_given()
    {
        using PixelBuffer top = TextureImages.Solid(8, 4, 10, 20, 30);
        using PixelBuffer middle = TextureImages.Solid(4, 2, 40, 50, 60);
        using PixelBuffer last = TextureImages.Solid(2, 1, 70, 80, 90);
        var options = new DdsEncoderOptions { Format = DdsTextureFormat.Rgba8, Layout = DdsFrameLayout.MipLevels };

        byte[] file = Encode([top, middle, last], options);
        Assert.Equal(3, Describe(file).MipCount);
        using PixelBuffer decoded = Decode(file, 2);
        Assert.Equal((70, 80, 90, 255), TextureImages.At(decoded, 1, 0));

        Assert.Throws<ArgumentException>(() => Encode([top, last], options));
    }

    [Fact]
    public void Several_frames_make_an_array_or_a_cube()
    {
        PixelBuffer[] faces = [.. Enumerable.Range(0, 6).Select(face => TextureImages.Solid(8, 8, (byte)(face * 40), 0, 0))];
        try
        {
            byte[] cubeFile = Encode(
                faces,
                new DdsEncoderOptions
                {
                    Format = DdsTextureFormat.Bc7,
                    Layout = DdsFrameLayout.CubeFaces,
                    Mipmaps = DdsMipmaps.Full,
                }
            );
            DdsTextureInfo cube = Describe(cubeFile);
            Assert.Equal(
                (DdsDimension.Cube, 6, 1, 4, 24),
                (cube.Dimension, cube.FaceCount, cube.ArraySize, cube.MipCount, cube.SubImages.Count)
            );
            using PixelBuffer thirdFace = Decode(cubeFile, cube.Find(0, 2, 0, 0)!.Value.Frame);
            Assert.InRange(TextureImages.At(thirdFace, 3, 3).R, 79, 81);

            DdsTextureInfo legacyCube = Describe(
                Encode(
                    faces,
                    new DdsEncoderOptions
                    {
                        Format = DdsTextureFormat.Bc1,
                        Layout = DdsFrameLayout.CubeFaces,
                        LegacyHeader = true,
                    }
                )
            );
            Assert.Equal((DdsDimension.Cube, 6), (legacyCube.Dimension, legacyCube.FaceCount));

            DdsTextureInfo array = Describe(Encode(faces[..3], new DdsEncoderOptions { Format = DdsTextureFormat.Bc4 }));
            Assert.Equal((DdsDimension.Texture2D, 3, 3), (array.Dimension, array.ArraySize, array.SubImages.Count));

            Assert.Throws<ArgumentException>(() =>
                Encode(faces[..5], new DdsEncoderOptions { Layout = DdsFrameLayout.CubeFaces })
            );
            Assert.Throws<ArgumentException>(() =>
                Encode(faces[..2], new DdsEncoderOptions { Format = DdsTextureFormat.Bc1, LegacyHeader = true })
            );
        }
        finally
        {
            foreach (PixelBuffer face in faces)
                face.Dispose();
        }
    }

    // ---------------------------------------------------------------- the codec and its refusals

    [Fact]
    public void The_codec_encodes_through_the_registry()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using PixelBuffer image = TextureImages.Smooth(16, 16);
        using var stream = new MemoryStream();

        registry.Encode(
            "dds",
            [new EncodeFrame(image)],
            stream,
            new DdsEncoderOptions { Format = DdsTextureFormat.Bc3, Mipmaps = DdsMipmaps.Full },
            Ct
        );
        DdsTextureInfo texture = Describe(stream.ToArray());
        Assert.Equal(("BC3_UNORM", 5), (texture.FormatName, texture.MipCount));

        // Options of another codec encode with the DDS defaults.
        using var plain = new MemoryStream();
        registry.Encode("dds", [new EncodeFrame(image)], plain, new EncoderOptions(), Ct);
        Assert.Equal("BC7_UNORM", Describe(plain.ToArray()).FormatName);

        Assert.Equal(
            CodecCapabilities.Decode
                | CodecCapabilities.Encode
                | CodecCapabilities.MultiFrameDecode
                | CodecCapabilities.MultiFrameEncode,
            Codec.Capabilities
        );
        Assert.Equal([PixelFormat.Rgba8, PixelFormat.Bgra8, PixelFormat.Rgb8, PixelFormat.Gray8], Codec.EncodeFormats);
    }

    [Fact]
    public void Every_encode_format_is_accepted_and_others_are_refused()
    {
        using PixelBuffer image = TextureImages.Smooth(8, 8);
        foreach (PixelFormat format in Codec.EncodeFormats)
        {
            using PixelBuffer frame = TextureImages.Convert(image, format);
            using var output = new MemoryStream();
            Codec.Encode([new EncodeFrame(frame)], output, new DdsEncoderOptions { Format = DdsTextureFormat.Rgba8 }, Ct);
            using PixelBuffer decoded = Decode(output.ToArray());
            using PixelBuffer expected = TextureImages.Convert(frame, PixelFormat.Rgba8);
            Assert.Equal(TextureImages.Bytes(expected), TextureImages.Bytes(decoded));
        }

        using PixelBuffer deep = TextureImages.Convert(image, PixelFormat.Rgba16);
        using var refused = new MemoryStream();
        Assert.Throws<ArgumentException>(() => Codec.Encode([new EncodeFrame(deep)], refused, new DdsEncoderOptions(), Ct));
        Assert.Equal(0, refused.Length);

        // The static encoder converts what the codec refuses.
        Assert.Equal("BC7_UNORM", Describe(Encode(deep, new DdsEncoderOptions())).FormatName);
    }

    [Fact]
    public void Options_that_do_not_fit_are_refused_and_nothing_is_written()
    {
        using PixelBuffer image = TextureImages.Smooth(8, 8);
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() =>
            DdsEncoder.Encode(image, output, new DdsEncoderOptions { Format = DdsTextureFormat.Bc7, LegacyHeader = true }, Ct)
        );
        Assert.Throws<ArgumentException>(() => DdsEncoder.Encode(image, output, new DdsEncoderOptions { MipCount = 0 }, Ct));
        Assert.Throws<ArgumentException>(() =>
            DdsEncoder.Encode(image, output, new DdsEncoderOptions { Format = (DdsTextureFormat)99 }, Ct)
        );
        Assert.Throws<ArgumentException>(() => DdsEncoder.Encode(Array.Empty<PixelBuffer>(), output, null, Ct));
        Assert.Throws<ArgumentException>(() => Codec.Encode([], output, new DdsEncoderOptions(), Ct));
        Assert.Throws<ArgumentNullException>(() => DdsEncoder.Encode((PixelBuffer)null!, output, null, Ct));
        Assert.Throws<ArgumentNullException>(() => DdsEncoder.Encode(image, null!, null, Ct));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void A_cancelled_token_stops_the_encode_before_anything_is_written()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using PixelBuffer image = TextureImages.Smooth(64, 64);
        using var output = new MemoryStream();

        Assert.ThrowsAny<OperationCanceledException>(() => DdsEncoder.Encode(image, output, null, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => DdsEncoder.EncodeSurface(image, null, cancelled.Token));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void A_surface_is_the_file_without_its_header()
    {
        using PixelBuffer image = TextureImages.Smooth(20, 12);
        foreach (DdsTextureFormat format in Enum.GetValues<DdsTextureFormat>())
        {
            var options = new DdsEncoderOptions { Format = format };
            byte[] surface = DdsEncoder.EncodeSurface(image, options, Ct);
            byte[] file = Encode(image, options);

            Assert.Equal(148 + surface.Length, file.Length);
            Assert.Equal(surface, file[148..]);
        }
    }
}
