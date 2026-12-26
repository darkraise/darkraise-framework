using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Demosaic;
using Darkraise.Tests.Imaging.Codecs.Raw.Dng;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

public class RawDecoderTests
{
    [Fact]
    public void Three_channels_come_out_as_dng_validate_has_them()
    {
        RawCorpusCase sample = RawCorpusCase.Get("opcode3-gain-map-rgb");
        RawStage expected = sample.Read("picture");

        using PixelBuffer actual = Decode(File.ReadAllBytes(sample.FilePath), out RawCameraColor color);

        Assert.Equal((expected.Width, expected.Height, PixelFormat.Bgra16), (actual.Width, actual.Height, actual.Format));
        Assert.Equal(("Darkraise", "Synthetic"), (color.Make, color.Model));
        for (int y = 0, i = 0; y < expected.Height; y++)
        {
            ReadOnlySpan<ushort> row = Row(actual, y);
            for (int x = 0; x < expected.Width; x++, i += 3)
            {
                Assert.InRange(row[x * 4] - expected.Integers[i + 2], -2, 2);
                Assert.InRange(row[x * 4 + 1] - expected.Integers[i + 1], -2, 2);
                Assert.InRange(row[x * 4 + 2] - expected.Integers[i], -2, 2);
                Assert.Equal(65535, row[x * 4 + 3]);
            }
        }
    }

    // LibRaw's AHD under the gains the file states.
    [Fact]
    public void A_mosaic_comes_out_as_LibRaw_interpolates_it()
    {
        RawCorpusCase sample = RawCorpusCase.Get("demosaic-rggb");
        RawStage reference = sample.References.Single(picture => picture is { Method: "ahd", Gains: "shot" }).Read();
        ushort[] expected = DemosaicRun.WithoutShotGains(
            reference.Integers,
            sample.StoredSamples(),
            reference.Width,
            DemosaicRun.Rggb
        );

        using PixelBuffer actual = Decode(File.ReadAllBytes(sample.FilePath), out _);

        Assert.Equal((reference.Width, reference.Height), (actual.Width, actual.Height));
        for (int y = 0, i = 0; y < actual.Height; y++)
        {
            for (int x = 0; x < actual.Width; x++, i += 3)
                Assert.Equal([expected[i + 2], expected[i + 1], expected[i], 65535], Row(actual, y).Slice(x * 4, 4).ToArray());
        }
    }

    // Without a balance of its own the picture is interpolated under the camera's daylight gains, which decide edges.
    [Fact]
    public void A_mosaic_without_an_as_shot_balance_takes_the_daylight_one()
    {
        var random = new Random(3);
        ushort[] samples =
        [
            .. Enumerable.Range(0, DngTestFile.Width * DngTestFile.Height).Select(_ => (ushort)random.Next(65536)),
        ];

        using PixelBuffer actual = Decode(DngTestFile.Build(raw => raw.Strip(Bytes(samples))), out RawCameraColor color);

        Assert.Equal([0, 0, 0, 0], color.CamMul);
        ushort[] expected = Interpolate(color.PreMul[..3]);
        Assert.NotEqual(Interpolate(DemosaicRun.UnityGains), expected);
        for (int i = 0; i < samples.Length; i++)
        {
            Assert.Equal(
                [expected[i * 3 + 2], expected[i * 3 + 1], expected[i * 3], 65535],
                Row(actual, i / DngTestFile.Width).Slice(i % DngTestFile.Width * 4, 4).ToArray()
            );
        }

        ushort[] Interpolate(float[] gains) =>
            DemosaicRun.Interpolate(
                samples,
                DngTestFile.Width,
                DngTestFile.Height,
                DemosaicRun.Rggb,
                DemosaicMethod.Best,
                gains,
                rgbCam: color.RgbCam
            );
    }

    // Opcode 8, a polynomial of degree 1 over the whole picture: 0 and 0.5.
    [Fact]
    public void The_third_list_changes_the_picture_a_mosaic_gave()
    {
        ushort[] samples = Samples();
        uint[] half = [0, 0, 6, 8, 0, 3, 1, 1, 1, 0, 0, 0x3FE00000, 0];

        using PixelBuffer whole = Decode(DngTestFile.Build(raw => raw.Strip(Bytes(samples))), out _);
        using PixelBuffer halved = Decode(DngTestFile.Build(raw => raw.Strip(Bytes(samples)).Opcodes(51022, (8, half))), out _);

        for (int y = 0; y < whole.Height; y++)
        {
            for (int x = 0; x < whole.Width; x++)
            {
                for (int channel = 0; channel < 3; channel++)
                    Assert.InRange(2 * Row(halved, y)[x * 4 + channel] - Row(whole, y)[x * 4 + channel], -1, 1);
                Assert.Equal(65535, Row(halved, y)[x * 4 + 3]);
            }
        }

        // The red sample of the third column, where the interpolation leaves the stored number.
        Assert.Equal((2000, 1000), (Row(whole, 0)[2 * 4 + 2], Row(halved, 0)[2 * 4 + 2]));
    }

    [Fact]
    public void One_channel_stands_for_all_three()
    {
        ushort[] samples = Samples();

        using PixelBuffer actual = Decode(
            DngTestFile.Build(raw => raw.Set(262, 3, 34892).Remove(33421).Remove(33422).Strip(Bytes(samples))),
            out _
        );

        for (int i = 0; i < samples.Length; i++)
            Assert.Equal([samples[i], samples[i], samples[i], 65535], Row(actual, i / 8).Slice(i % 8 * 4, 4).ToArray());
    }

    // The crop starts at column 2 and row 1; the orientation is only stated.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_the_part_to_show_comes_out(bool mosaic)
    {
        ushort[] samples = Samples();

        using PixelBuffer actual = Decode(
            DngTestFile.Build(raw =>
            {
                raw.Set(50719, 4, 2, 1).Set(50720, 4, 4, 3).Set(274, 3, 6).Strip(Bytes(samples));
                if (!mosaic)
                    raw.Set(262, 3, 34892).Remove(33421).Remove(33422);
            }),
            out _
        );

        Assert.Equal((4, 3, 6), (actual.Width, actual.Height, actual.Orientation));
        // Row 2 of the picture has red samples in its even columns.
        Assert.Equal(samples[2 * 8 + 4], Row(actual, 1)[2 * 4 + 2]);
    }

    [Theory]
    [InlineData("demosaic-xtrans")]
    [InlineData("opcode3-warp-lateral")]
    [InlineData("ljpeg-tiles-be")]
    public void A_file_gives_the_same_from_memory_and_from_a_source(string id)
    {
        string path = RawCorpusCase.Get(id).FilePath;
        byte[] file = File.ReadAllBytes(path);
        using IByteSource source = ByteSource.FromFile(path);
        using var sink = new BufferSink();

        RawCameraColor color = new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, sink);
        using PixelBuffer fromSource = sink.TakeBuffer();
        using PixelBuffer fromMemory = Decode(file, out RawCameraColor same);

        AssertSame(color, same);
        AssertSame(color, new RawDecoder().ReadCameraColor(file));
        AssertSame(color, new RawDecoder().ReadCameraColor(source, DecodeLimits.Default));
        for (int y = 0; y < fromMemory.Height; y++)
            Assert.Equal(Row(fromMemory, y), Row(fromSource, y));
    }

    [Fact]
    public void One_decoder_serves_several_decodes_at_once()
    {
        var decoder = new RawDecoder();
        byte[] file = File.ReadAllBytes(RawCorpusCase.Get("demosaic-rggb").FilePath);
        using PixelBuffer expected = Decode(file, out _);

        Parallel.For(
            0,
            8,
            _ =>
            {
                using var sink = new BufferSink();
                decoder.DecodeCameraSpace(file, sink, CancellationToken.None);
                using PixelBuffer actual = sink.TakeBuffer();
                for (int y = 0; y < expected.Height; y++)
                    Assert.Equal(Row(expected, y), Row(actual, y));
            }
        );
    }

    [Fact]
    public void A_raw_file_without_a_decoder_is_named()
    {
        var failure = Assert.Throws<RawDecodeException>(() => new RawDecoder().ReadCameraColor(CameraTiff("Mamiya")));

        Assert.Equal("The file is a camera's own TIFF, a camera raw format with no decoder.", failure.Message);
        Assert.IsType<UnsupportedFormatException>(failure.InnerException);
    }

    private static byte[] CameraTiff(string make)
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.NewDirectory().Ascii(271, make));
        return tiff.Build();
    }

    [Fact]
    public void What_the_sink_throws_is_left_as_it_is()
    {
        byte[] file = File.ReadAllBytes(RawCorpusCase.Get("demosaic-rggb").FilePath);

        Assert.Throws<IOException>(() => new RawDecoder().DecodeCameraSpace(file, new FullDisk(), CancellationToken.None));
    }

    // The caller's own trouble is not a damaged raw file, also when it has the type of one.
    [Theory]
    [InlineData("choose")]
    [InlineData("begin")]
    [InlineData("rows")]
    public void A_format_exception_of_the_sink_is_not_the_files(string member)
    {
        byte[] file = RawDecoderPreviewTests.File((16, 8, RawDecoderPreviewTests.Jpeg(16, 8)), (4, 3, null));
        using IByteSource source = ByteSource.FromMemory(file);
        foreach (
            Exception failure in (Exception[])
                [new UnsupportedFormatException("no"), new MalformedFileException("no"), new ImageLimitExceededException("no")]
        )
        {
            var sink = new RefusingSink(member, failure);

            Assert.Same(
                failure,
                Record.Exception(() => new RawDecoder().DecodePreview(source, DecodeLimits.Default, new(16, 8), sink))
            );

            // The picture has one form, so the sink is not asked to choose.
            if (member != "choose")
            {
                Assert.Same(
                    failure,
                    Record.Exception(() => new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, sink))
                );
            }
        }
    }

    // A host's decoder that has only the two members the interface asks for.
    [Fact]
    public void A_decoder_of_whole_files_reads_a_source_too()
    {
        var host = new WholeFileDecoder();
        byte[] file = [.. Enumerable.Range(0, 3_000_000).Select(i => (byte)(i * 7))];
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();

        host.Decoder.ReadCameraColor(source, DecodeLimits.Default);
        Assert.Equal(file, host.Seen);
        host.Seen = null;
        host.Decoder.DecodeCameraSpace(source, DecodeLimits.Default, sink);
        Assert.Equal(file, host.Seen);

        host.Seen = null;
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = file.Length - 1 };
        long requested = DngTestFile.Requested(() =>
        {
            Assert.Throws<ImageLimitExceededException>(() => host.Decoder.ReadCameraColor(source, limits));
            Assert.Throws<ImageLimitExceededException>(() => host.Decoder.DecodeCameraSpace(source, limits, sink));
        });
        Assert.Null(host.Seen);
        Assert.Equal(0, requested);
        Assert.Throws<RawDecodeException>(() => host.Decoder.ReadCameraColor(new CutSource(file), DecodeLimits.Default));
    }

    internal static PixelBuffer Decode(byte[] file, out RawCameraColor color)
    {
        using var sink = new BufferSink();
        color = new RawDecoder().DecodeCameraSpace(file, sink, CancellationToken.None);
        return sink.TakeBuffer();
    }

    internal static ReadOnlySpan<ushort> Row(PixelBuffer buffer, int y) => MemoryMarshal.Cast<byte, ushort>(buffer.GetRow(0, y));

    internal static byte[] Bytes(ushort[] samples) => MemoryMarshal.AsBytes<ushort>(samples).ToArray();

    // A thousand times the number of the sample: 0 to 47,000, a multiple of two everywhere.
    private static ushort[] Samples() =>
        [.. Enumerable.Range(0, DngTestFile.Width * DngTestFile.Height).Select(i => (ushort)(i * 1000))];

    private static void AssertSame(RawCameraColor expected, RawCameraColor actual)
    {
        Assert.Equal((expected.Make, expected.Model), (actual.Make, actual.Model));
        Assert.Equal(expected.CamMul, actual.CamMul);
        Assert.Equal(expected.PreMul, actual.PreMul);
        Assert.Equal(expected.RgbCam, actual.RgbCam);
    }

    private sealed class FullDisk : IPixelSink
    {
        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            throw new IOException("There is no room left.");
    }

    private sealed class RefusingSink(string member, Exception failure) : IFormatChoosingSink
    {
        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available) =>
            member == "choose" ? throw failure : native;

        public void Begin(ImageHeader header)
        {
            if (member == "begin")
                throw failure;
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) => throw failure;
    }

    private sealed class WholeFileDecoder : IRawDecoder
    {
        public byte[]? Seen { get; set; }

        public IRawDecoder Decoder => this;

        public RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file)
        {
            Seen = file.ToArray();
            return default;
        }

        public RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IPixelSink sink, CancellationToken ct) =>
            ReadCameraColor(file);
    }

    // Says it has all the bytes, and ends in the middle.
    private sealed class CutSource(byte[] file) : IByteSource
    {
        public long Length => file.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int there = (int)Math.Clamp(file.Length / 2 - offset, 0, destination.Length);
            file.AsSpan((int)offset, there).CopyTo(destination);
            return there;
        }

        public void Dispose() { }
    }
}
