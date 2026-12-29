using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Dng;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

public class RawDecoderPreviewTests
{
    // cjxl -d 0 of 24x24 black pixels.
    private const string JpegXlOf24 = "/wpFQEDRIggEAQAcAEsYixWCAwA=";

    // What a viewer fits into the target is never enlarged while a preview is large enough in one direction.
    [Theory]
    [InlineData(1, 1, 4, 3)]
    [InlineData(4, 4, 4, 3)]
    [InlineData(5, 5, 24, 24)]
    [InlineData(100, 30, 40, 30)]
    [InlineData(40, 100, 40, 30)]
    [InlineData(41, 31, 160, 120)]
    [InlineData(5000, 5000, 160, 120)]
    public void The_smallest_preview_that_fills_the_target_is_drawn(int targetWidth, int targetHeight, int width, int height)
    {
        byte[] file = File(
            (160, 120, Jpeg(160, 120)),
            (4, 3, null),
            // The directory may be wrong about its stream.
            (1000, 1000, Jpeg(40, 30)),
            (24, 24, Convert.FromBase64String(JpegXlOf24))
        );

        using PixelBuffer preview = Assert.IsType<PixelBuffer>(Preview(file, new(targetWidth, targetHeight)));

        Assert.Equal((width, height, 1), (preview.Width, preview.Height, preview.Orientation));
    }

    [Fact]
    public void The_rows_of_a_stored_preview_come_out_as_they_are()
    {
        // 120,000 bytes, more than are read together.
        byte[] rgb = [.. Enumerable.Range(0, 400 * 100 * 3).Select(i => (byte)(i * 7))];
        byte[] file = DngTestFile.BuildWithPreview(
            (_, first) => first.Set(256, 4, 400).Set(257, 4, 100).Set(278, 4, 100).Strip(rgb)
        );

        using PixelBuffer preview = Assert.IsType<PixelBuffer>(Preview(file, new(10, 10)));

        Assert.Equal((400, 100, PixelFormat.Rgb8), (preview.Width, preview.Height, preview.Format));
        for (int y = 0; y < 100; y++)
            Assert.Equal(rgb.AsSpan(y * 1200, 1200), preview.GetRow(0, y));
    }

    // An EXIF block in the stream says 8; the raw file says 6.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_raw_file_says_how_its_previews_lie(bool stated)
    {
        byte[] jpeg = Jpeg(16, 8);
        byte[] exif =
        [
            .. (byte[])[0xFF, 0xE1, 0, 34, .. "Exif\0\0MM\0*"u8, 0, 0, 0, 8],
            .. (byte[])[0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 8, 0, 0, 0, 0, 0, 0],
        ];
        jpeg = [.. jpeg.AsSpan(0, 2), .. exif, .. jpeg.AsSpan(2)];
        using (PixelBuffer alone = CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromMemory(jpeg)))
            Assert.Equal(8, alone.Orientation);
        byte[] file = File(raw => raw.Set(274, 3, stated ? 6UL : 0), _ => { }, (16, 8, jpeg));

        using PixelBuffer preview = Assert.IsType<PixelBuffer>(Preview(file, new(8, 8)));

        Assert.Equal((16, 8, stated ? 6 : 1), (preview.Width, preview.Height, preview.Orientation));
    }

    [Fact]
    public void A_preview_that_cannot_be_read_is_left_out()
    {
        byte[] broken = Jpeg(40, 30)[..40];

        using PixelBuffer preview = Assert.IsType<PixelBuffer>(
            Preview(File((40, 30, broken), (16, 8, Jpeg(16, 8))), new(40, 40))
        );

        Assert.Equal((16, 8), (preview.Width, preview.Height));
        Assert.Null(Preview(File((40, 30, broken)), new(40, 40)));
        Assert.Null(Preview(File(), new(40, 40)));
    }

    [Fact]
    public void A_preview_past_the_limits_is_left_out_unless_it_is_the_only_one()
    {
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 16 * 8 };

        using PixelBuffer preview = Assert.IsType<PixelBuffer>(
            Preview(File((40, 30, Jpeg(40, 30)), (16, 8, Jpeg(16, 8))), new(40, 40), limits)
        );

        Assert.Equal((16, 8), (preview.Width, preview.Height));
        Assert.Throws<ImageLimitExceededException>(() => Preview(File((40, 30, Jpeg(40, 30))), new(40, 40), limits));
    }

    // The coefficients of a progressive stream take twice its pixels in 16 bits, which only its decode finds; its header passes
    // every limit.
    [Fact]
    public void A_preview_whose_decode_passes_the_memory_limit_gives_way_to_the_next_best()
    {
        DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = 100_000 };
        byte[] large = Jpeg(400, 300, progressive: true);

        using PixelBuffer preview = Assert.IsType<PixelBuffer>(
            Preview(File((400, 300, large), (16, 8, Jpeg(16, 8)), (40, 30, Jpeg(40, 30))), new(300, 300), limits)
        );

        Assert.Equal((40, 30), (preview.Width, preview.Height));
        using IByteSource alone = ByteSource.FromMemory(File((400, 300, large)));
        using var sink = new BufferSink();
        Assert.Throws<ImageLimitExceededException>(() => new RawDecoder().DecodePreview(alone, limits, new(300, 300), sink));
        Assert.Throws<InvalidOperationException>(sink.TakeBuffer);
    }

    [Fact]
    public void A_preview_without_its_table_gives_way_to_the_next_best()
    {
        byte[] damaged = Damaged();

        using PixelBuffer preview = Assert.IsType<PixelBuffer>(
            Preview(File((64, 48, damaged), (16, 8, Jpeg(16, 8))), new(64, 48))
        );

        Assert.Equal((16, 8), (preview.Width, preview.Height));
        Assert.Throws<RawDecodeException>(() => Preview(File((64, 48, damaged)), new(64, 48)));
    }

    // Many directories may name one stream, which is no better the second time.
    [Fact]
    public void A_damaged_stream_that_many_directories_name_is_read_once()
    {
        byte[] damaged = Damaged();
        byte[] file = File([.. Enumerable.Repeat((64, 48, (byte[]?)damaged), 40)]);
        IReadOnlyList<RawPreview> stored = DngTestFile.Previews(file);
        Assert.Equal(40, stored.Count);
        foreach (RawPreview preview in stored)
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(OffsetEntry(file, preview)), (int)stored[0].Offset);
        Assert.Equal(stored[0].Offset, Assert.Single(DngTestFile.Previews(file).Select(preview => preview.Offset).Distinct()));

        long read = Read(file, DecodeLimits.Default, out Exception? failure);

        Assert.IsType<RawDecodeException>(failure);
        Assert.InRange(read, damaged.Length, 2 * damaged.Length);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void Four_previews_that_fail_in_their_decode_are_the_last(int count, bool drawn)
    {
        byte[] damaged = Damaged();
        byte[] file = File([.. Enumerable.Repeat((64, 48, (byte[]?)damaged), count), (16, 8, Jpeg(16, 8))]);

        long read = Read(file, DecodeLimits.Default, out Exception? failure);

        Assert.Equal(drawn, failure is null);
        if (!drawn)
            Assert.IsType<RawDecodeException>(failure);
        Assert.InRange(read, count * damaged.Length, (count + 1) * damaged.Length);
    }

    [Fact]
    public void The_previews_that_are_tried_share_the_limit_of_the_bytes_read()
    {
        byte[] damaged = Damaged();
        byte[] file = File((64, 48, damaged), (64, 48, damaged), (64, 48, damaged));
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = damaged.Length * 5 / 2 };

        long read = Read(file, limits, out Exception? failure);

        Assert.IsType<ImageLimitExceededException>(failure);
        Assert.InRange(read, 2 * damaged.Length, limits.MaxInputBytes);
        // A smaller one still fits what is left.
        using PixelBuffer preview = Assert.IsType<PixelBuffer>(
            Preview(File((64, 48, damaged), (64, 48, damaged), (64, 48, damaged), (16, 8, Jpeg(16, 8))), new(64, 48), limits)
        );
        Assert.Equal((16, 8), (preview.Width, preview.Height));
    }

    [Fact]
    public void The_previews_that_are_measured_share_the_limit_of_the_metadata()
    {
        byte[] icc = ColorProfile.DisplayP3.ToIcc().ToArray();
        byte[] file = File((64, 48, Jpeg(64, 48, icc: icc)), (16, 8, Jpeg(16, 8, icc: icc)));

        using PixelBuffer both = Assert.IsType<PixelBuffer>(
            Preview(file, new(16, 8), DecodeLimits.Default with { MaxMetadataBytes = icc.Length * 2 })
        );
        using PixelBuffer first = Assert.IsType<PixelBuffer>(
            Preview(file, new(16, 8), DecodeLimits.Default with { MaxMetadataBytes = (icc.Length * 2) - 1 })
        );

        Assert.Equal((16, 8), (both.Width, both.Height));
        Assert.Equal((64, 48), (first.Width, first.Height));
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void Eight_previews_that_cannot_be_measured_are_the_last(int count, bool drawn)
    {
        byte[] file = File([.. Enumerable.Repeat((64, 48, (byte[]?)[0xFF, 0xD8, 0xFF, 0xD9]), count), (16, 8, Jpeg(16, 8))]);

        using PixelBuffer? preview = Preview(file, new(16, 8), DecodeLimits.Default);

        Assert.Equal(drawn, preview is not null);
    }

    [Fact]
    public void A_stored_preview_is_held_to_the_limits_too()
    {
        // 57,600 bytes of rows beside a stream of less than a thousand.
        byte[] file = File((160, 120, null), (16, 8, Jpeg(16, 8)));
        byte[] alone = File((160, 120, null));
        foreach (
            DecodeLimits limits in (DecodeLimits[])
                [
                    DecodeLimits.Default with
                    {
                        MaxInputBytes = 57_599,
                    },
                    DecodeLimits.Default with
                    {
                        MaxWidth = 159,
                    },
                    DecodeLimits.Default with
                    {
                        MaxHeight = 119,
                    },
                ]
        )
        {
            using PixelBuffer preview = Assert.IsType<PixelBuffer>(Preview(file, new(160, 120), limits));
            Assert.Equal((16, 8), (preview.Width, preview.Height));
            Assert.Throws<ImageLimitExceededException>(() => Preview(alone, new(160, 120), limits));
        }

        DecodeLimits enough = DecodeLimits.Default with { MaxInputBytes = 57_600, MaxWidth = 160, MaxHeight = 120 };
        using PixelBuffer whole = Assert.IsType<PixelBuffer>(Preview(alone, new(160, 120), enough));
        Assert.Equal((160, 120), (whole.Width, whole.Height));
    }

    [Fact]
    public void The_sink_is_asked_for_the_format_of_a_preview()
    {
        using IByteSource source = ByteSource.FromMemory(File((16, 8, Jpeg(16, 8))));
        var sink = new AskedSink();

        Assert.True(new RawDecoder().DecodePreview(source, DecodeLimits.Default, new(16, 8), sink));

        Assert.Equal(PixelFormat.Rgb8, sink.Asked);
    }

    // PreviewColorSpace names them: 2 is sRGB, 3 Adobe RGB and 4 ProPhoto RGB. The numbers are the primaries' share of X, Y and Z
    // under D50, from the specifications of the two spaces.
    [Theory]
    [InlineData(null, null, 0, 0, 0)]
    [InlineData(2, null, 0, 0, 0)]
    [InlineData(3, "Adobe RGB (1998) compatible", 0.60974, 0.31111, 0.01947)]
    [InlineData(4, "ProPhoto RGB", 0.79767, 0.28804, 0)]
    public void A_preview_has_the_profile_of_the_space_its_file_names(int? space, string? name, double x, double y, double z)
    {
        byte[] file = DngTestFile.BuildWithPreview(
            (_, first) =>
            {
                if (space is { } value)
                    first.Set(50970, 4, (ulong)value);
            }
        );

        using PixelBuffer preview = Assert.IsType<PixelBuffer>(Preview(file, new(4, 3)));

        if (name is null)
        {
            Assert.Null(preview.IccProfile);
            return;
        }

        byte[] icc = Assert.IsType<byte[]>(preview.IccProfile);
        Assert.Equal(name, ColorProfile.Parse(icc).Description);
        // The three s15Fixed16 numbers of the tag rXYZ, behind its type and four zero bytes.
        int entry = icc.AsSpan().IndexOf("rXYZ"u8);
        int tag = BinaryPrimitives.ReadInt32BigEndian(icc.AsSpan(entry + 4));
        double[] red =
        [
            .. Enumerable.Range(0, 3).Select(i => BinaryPrimitives.ReadInt32BigEndian(icc.AsSpan(tag + 8 + 4 * i)) / 65536.0),
        ];
        Assert.Equal(x, red[0], 0.0005);
        Assert.Equal(y, red[1], 0.0005);
        Assert.Equal(z, red[2], 0.0005);
    }

    [Fact]
    public void A_stream_keeps_its_own_profile_and_a_grey_one_gets_none()
    {
        byte[] own = ColorProfile.DisplayP3.ToIcc().ToArray();
        byte[] Named(byte[] stream) => File(_ => { }, page => page.Set(50970, 4, 3), (16, 8, stream));

        using PixelBuffer kept = Assert.IsType<PixelBuffer>(Preview(Named(Jpeg(16, 8, icc: own)), new(16, 8)));
        using PixelBuffer given = Assert.IsType<PixelBuffer>(Preview(Named(Jpeg(16, 8)), new(16, 8)));
        using PixelBuffer grey = Assert.IsType<PixelBuffer>(Preview(Named(Jpeg(16, 8, format: PixelFormat.Gray8)), new(16, 8)));

        Assert.Equal(own, kept.IccProfile);
        Assert.Equal(ColorProfile.AdobeRgbCompatible.ToIcc().ToArray(), given.IccProfile);
        Assert.Null(grey.IccProfile);
    }

    // The length of the source is right and its last bytes cannot be read.
    [Fact]
    public void A_file_that_ends_inside_its_preview_is_refused()
    {
        byte[] file = DngTestFile.BuildWithPreview((_, _) => { });
        long end = Assert.Single(DngTestFile.Previews(file)) is var stored ? stored.Offset + stored.Length : 0;
        using var sink = new BufferSink();

        var failure = Assert.Throws<RawDecodeException>(() =>
            new RawDecoder().DecodePreview(new CutSource(file, end - 1), DecodeLimits.Default, new(4, 3), sink)
        );

        Assert.IsType<MalformedFileException>(failure.InnerException);
    }

    [Fact]
    public void A_file_that_is_no_known_raw_and_an_empty_target_are_refused()
    {
        var failure = Assert.Throws<RawDecodeException>(() => Preview([.. "IIU\0"u8, .. new byte[40]], new(8, 8)));

        Assert.Equal("IFD at 0 lies inside the 8-byte header.", failure.Message);
        Assert.Throws<RawDecodeException>(() => Preview(Jpeg(16, 8), new(8, 8)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Preview(File(), new(0, 8)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Preview(File(), new(8, -1)));
    }

    // The raw picture in the first directory, and a SubIFD for each preview: a stream, or rows of zeros without one.
    internal static byte[] File(params (int Width, int Height, byte[]? Stream)[] previews) => File(_ => { }, _ => { }, previews);

    private static byte[] File(
        Action<TiffTestDirectory> changeRaw,
        Action<TiffTestDirectory> changePreview,
        params (int Width, int Height, byte[]? Stream)[] previews
    )
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory raw = tiff.Add(DngTestFile.RawDirectory(tiff)).Bytes(50706, 1, [1, 4, 0, 0]);
        changeRaw(raw);
        TiffTestDirectory[] all =
        [
            .. previews.Select(preview =>
            {
                TiffTestDirectory page = tiff.Add(tiff.Page(preview.Width, preview.Height, 8, 3, 2)).Long(254, 1);
                changePreview(page);
                return preview.Stream is not { } stream
                    ? page
                    : page.Set(259, 3, stream[0] == 0xFF && stream[1] == 0x0A ? 52546UL : 7).Set(262, 3, 6).Strip(stream);
            }),
        ];
        if (all.Length == 0)
            return tiff.Build();

        // The first build says where they lie; the offsets take the same room whatever they are.
        raw.Set(330, 4, new ulong[all.Length]);
        tiff.Build();
        raw.Set(330, 4, [.. all.Select(child => (ulong)child.Offset)]);
        return tiff.Build();
    }

    internal static byte[] Jpeg(int width, int height, bool progressive = false, byte[]? icc = null, PixelFormat? format = null)
    {
        using var pixels = PixelBuffer.Allocate(width, height, format ?? PixelFormat.Rgb8);
        using var stream = new MemoryStream();
        CodecRegistry
            .CreateDefault()
            .Encode(
                "jpeg",
                [new EncodeFrame(pixels)],
                stream,
                new JpegEncoderOptions { Progressive = progressive, Metadata = new ImageMetadata(icc) }
            );
        return stream.ToArray();
    }

    // 64x48. Its frame is sound and its quantization table has become a comment, which only a decode misses. A decode reads all
    // its bytes, most of them behind the picture.
    private static byte[] Damaged()
    {
        byte[] jpeg = Jpeg(64, 48);
        jpeg[jpeg.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xDB]) + 1] = 0xFE;
        return [.. jpeg, .. new byte[100_000]];
    }

    // Where the StripOffsets entry of a preview keeps its offset.
    private static int OffsetEntry(byte[] file, RawPreview preview)
    {
        byte[] entry = [0x11, 1, 4, 0, 1, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(8), (int)preview.Offset);
        return file.AsSpan().IndexOf(entry) + 8;
    }

    // The bytes a call reads.
    private static long Read(byte[] file, DecodeLimits limits, out Exception? failure)
    {
        var source = new CutSource(file, file.Length);
        using var sink = new BufferSink();
        failure = Record.Exception(() => new RawDecoder().DecodePreview(source, limits, new(64, 48), sink));
        return source.BytesRead;
    }

    private sealed class AskedSink : IFormatChoosingSink
    {
        public PixelFormat? Asked { get; private set; }

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
        {
            Asked = native;
            return native;
        }

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) { }
    }

    private sealed class CutSource(byte[] file, long end) : IByteSource
    {
        public long Length => file.Length;

        public long BytesRead { get; private set; }

        public int ReadAt(long offset, Span<byte> destination)
        {
            int there = (int)Math.Clamp(end - offset, 0, destination.Length);
            BytesRead += there;
            file.AsSpan((int)Math.Min(offset, file.Length), there).CopyTo(destination);
            return there;
        }

        public void Dispose() { }
    }

    private static PixelBuffer? Preview(byte[] file, SizeI target, DecodeLimits? limits = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        bool drawn = new RawDecoder().DecodePreview(source, limits ?? DecodeLimits.Default, target, sink);
        if (drawn)
            return sink.TakeBuffer();
        Assert.Throws<InvalidOperationException>(sink.TakeBuffer);
        return null;
    }
}
