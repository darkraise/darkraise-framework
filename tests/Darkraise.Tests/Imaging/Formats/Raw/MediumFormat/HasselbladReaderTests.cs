using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.MediumFormat;

public class HasselbladReaderTests
{
    private const int Pixels = HasselbladTestFile.Width * HasselbladTestFile.Height;

    // Each file, and the start of the SHA-256 of its samples as LibRaw 0.22.1 gives them for the same bytes; of the
    // several shots, which LibRaw does not give one by one, as dcraw 9.28 does.
    internal static readonly Dictionary<string, (Func<byte[]> Make, string Hash)> Made = new()
    {
        ["predictor 8"] = (() => Compressed(8, 1), "c55653b4da95f3d6"),
        ["predictor 11, which adds from the row two above"] = (() => Compressed(11, 1), "f343fe91ee829acd"),
        ["four shots, the first read"] = (() => Compressed(11, 4), "287dadf98de596e5"),
    };

    public static TheoryData<string> MadeNames => [.. Made.Keys];

    [Theory]
    [MemberData(nameof(MadeNames))]
    public void A_stream_gives_the_samples_of_the_reference(string name)
    {
        (Func<byte[]> make, string hash) = Made[name];

        using RawPicture picture = MediumCorpusTests.Corrected(HasselbladTestFile.Read(make()));

        Assert.Equal(hash, MediumCorpusTests.Hash(picture));
    }

    [Fact]
    public void The_highest_difference_of_16_bits_is_the_lowest_number()
    {
        byte[] stream = HasselbladTestFile.Stream(8, [5, 0, ushort.MaxValue, 0, .. Enumerable.Repeat(0, Pixels - 4)]);

        using RawFrame frame = HasselbladTestFile.Read(HasselbladTestFile.Build(stream, 7));

        Assert.Equal([0x8005, 0x8000, 5, 0x8000, 5], frame.Row(0)[..5].ToArray());
        Assert.Equal([0x8000, 0x8000], frame.Row(1)[..2].ToArray());
    }

    // The crop of a 3FR counts from the frame's corner, and a sensor that is not known shows that part alone.
    [Fact]
    public void An_unknown_sensor_is_lit_where_its_file_shows_it()
    {
        byte[] file = HasselbladTestFile.Build(
            new byte[Pixels * 2],
            1,
            raw => raw.Short(50714, 256).Short(50717, 60_000).Short(50719, 5, 4).Short(50720, 50, 30)
        );

        using RawFrame frame = HasselbladTestFile.Read(file);

        Assert.Equal(new RectI(5, 4, 50, 30), frame.Facts.ActiveArea);
        Assert.Equal(new RectI(0, 0, 50, 30), frame.Facts.Crop);
        Assert.Equal([1, 0, 2, 1], frame.Facts.Mosaic!.Colors);
        Assert.All(frame.Facts.Levels.Black, black => Assert.Equal(256, black));
        Assert.Equal([60_000], frame.Facts.Levels.White);
    }

    // The columns of every known sensor and the part of it that is lit, as LibRaw 0.22.1 gives it for the H3D, the H4D-40 and
    // the X1D; the others by dcraw's rules, an odd corner moved to the next even one.
    [Theory]
    [InlineData(4090, 5000, 4, 6, 4079, 4994)]
    [InlineData(7262, 5456, 8, 4, 7247, 5444)]
    [InlineData(7410, 5586, 42, 4, 7327, 5502)]
    [InlineData(8282, 6240, 42, 4, 8199, 6156)]
    [InlineData(8384, 6304, 48, 96, 8278, 6208)]
    [InlineData(9044, 6732, 40, 8, 8964, 6716)]
    public void A_sensor_is_known_by_its_columns(int width, int height, int left, int top, int litWidth, int litHeight)
    {
        byte[] file = HasselbladTestFile.Build(
            [],
            1,
            raw => raw.Remove(256).Short(256, width).Remove(257).Short(257, height).Remove(279).Long(279, 0x7FFFFFFF)
        );
        using var source = new PaddedSource(file, file.Length + 2L * width * height);

        RawFrameFacts facts = HasselbladFile.Read(source, CameraStream.Context()).Facts;

        Assert.Equal(new RectI(left, top, litWidth, litHeight), facts.ActiveArea);
        Assert.Equal([0, 1, 1, 2], facts.Mosaic!.Colors);
    }

    // The samples of several shots lose their lowest bit. dcraw 9.28 prints "darkness 128" for the same bytes.
    [Theory]
    [InlineData(1, 256)]
    [InlineData(4, 128)]
    public void The_black_of_several_shots_is_half_of_the_stated_one(int shots, int black)
    {
        using RawFrame frame = HasselbladTestFile.Read(Compressed(8, shots));

        Assert.All(frame.Facts.Levels.Black, level => Assert.Equal(black, level));
    }

    // An FFF keeps the camera's own first directory, and the matrix in it, as a TIFF inside an entry.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_matrix_of_an_FFF_is_in_the_TIFF_it_encloses(bool isSound)
    {
        int[] matrix = [4446, -940, 142, -3141, 9890, 1613, -1183, 2720, 4605];
        var inner = new TiffTestFile();
        inner.Add(inner.NewDirectory()).Entry(50721, 10, [.. matrix.Select(value => (uint)value | 8192UL << 32)]);
        byte[] enclosed = isSound ? inner.Build() : new byte[100];
        IByteSource source = ByteSource.FromMemory(
            HasselbladTestFile.Build(new byte[Pixels * 2], 1, raw => raw.Bytes(50459, 7, enclosed))
        );

        RawCameraColor color = new HasselbladReader().ReadColor(source, CameraStream.Context());

        float[] daylight = isSound ? [2.38119721f, 0.945822775f, 1.23948991f] : [1, 1, 1];
        for (int i = 0; i < daylight.Length; i++)
            Assert.Equal(daylight[i], color.PreMul[i], 2e-4);
    }

    // By dcraw's rule for the H4D-60, of whose files no free one is known.
    [Fact]
    public void The_widest_sensor_is_stored_above_a_level_of_256()
    {
        const int Width = 9044;
        byte[] stream = HasselbladTestFile.Stream(8, Enumerable.Repeat(0, Width * HasselbladTestFile.Height));
        byte[] file = HasselbladTestFile.Build(stream, 7, raw => raw.Remove(256).Short(256, Width));

        using RawFrame frame = HasselbladTestFile.Read(file);

        Assert.Equal(0x8100, frame.Row(39)[Width - 1]);
        Assert.Equal(new RectI(40, 8, 8964, 32), frame.Facts.ActiveArea);
        Assert.All(frame.Facts.Levels.Black, black => Assert.Equal(256, black));
        Assert.Equal([0x8101], frame.Facts.Levels.White);
    }

    [Fact]
    public void The_file_gives_the_matrix_the_balance_and_the_preview()
    {
        int[] matrix = [4446, -940, 142, -3141, 9890, 1613, -1183, 2720, 4605];
        ulong[] denominators = [19902, 8192, 11760];
        byte[] file = HasselbladTestFile.Build(
            new byte[Pixels * 2],
            1,
            raw =>
                raw.Entry(50721, 10, [.. matrix.Select(value => (uint)value | 8192UL << 32)])
                    .Entry(50728, 5, [.. denominators.Select(value => 8192 | value << 32)])
        );
        IByteSource source = ByteSource.FromMemory(file);

        RawCameraColor color = new HasselbladReader().ReadColor(source, CameraStream.Context());
        RawPreview preview = Assert.Single(new HasselbladReader().ReadPreviews(source, CameraStream.Context()));

        // LibRaw's numbers for the H3D, whose file has this matrix.
        Assert.Equal(("Hasselblad", "Made"), (color.Make, color.Model));
        float[] daylight = [2.38119721f, 0.945822775f, 1.23948991f];
        for (int i = 0; i < daylight.Length; i++)
            Assert.Equal(daylight[i], color.PreMul[i], 2e-4);
        Assert.Equal([2.42944336f, 1, 1.43554688f, 0], color.CamMul);
        Assert.Equal((RawPreviewKind.Rgb8, 8, 6, 144L), (preview.Kind, preview.Width, preview.Height, preview.Length));
    }

    public static TheoryData<string> Refused => [.. s_refused.Keys];

    private static readonly Dictionary<string, (Type Failure, Action<TiffTestDirectory> Change)> s_refused = new()
    {
        ["another compression"] = (typeof(UnsupportedFormatException), raw => raw.Remove(259).Short(259, 5)),
        ["samples of 12 bits"] = (typeof(UnsupportedFormatException), raw => raw.Remove(258).Short(258, 12)),
        ["seven shots"] = (typeof(UnsupportedFormatException), raw => raw.Remove(277).Short(277, 7)),
        ["an odd row"] = (typeof(MalformedFileException), raw => raw.Remove(256).Short(256, 63)),
        ["a picture over the limits"] = (
            typeof(ImageLimitExceededException),
            raw => raw.Remove(256).Short(256, 60_000).Remove(257).Short(257, 60_000)
        ),
        ["more samples than bits"] = (
            typeof(MalformedFileException),
            raw => raw.Remove(256).Short(256, 16_000).Remove(257).Short(257, 16_000)
        ),
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_refused_file_has_no_size_and_no_frame_is_rented(string name)
    {
        (Type failure, Action<TiffTestDirectory> change) = s_refused[name];
        byte[] file = HasselbladTestFile.Build(HasselbladTestFile.Stream(8, new int[Pixels]), 7, change);

        Assert.Throws(failure, () => new HasselbladReader().ReadSize(ByteSource.FromMemory(file), CameraStream.Context()));
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws(failure, () => HasselbladTestFile.Read(file));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, 64 * 1024);
    }

    public static TheoryData<string> Damaged => [.. s_damaged.Keys];

    private static readonly Dictionary<string, (Type Failure, Func<byte[], byte[]> Change)> s_damaged = new()
    {
        ["no JPEG"] = (typeof(MalformedFileException), stream => Changed(stream, 1, 0xD9)),
        ["a lossy frame"] = (typeof(UnsupportedFormatException), stream => Changed(stream, 3, 0xC1)),
        ["no first table"] = (typeof(MalformedFileException), stream => Changed(stream, 20, 1)),
        ["a difference of 17 bits"] = (typeof(MalformedFileException), stream => Changed(stream, 53, 17)),
        ["nothing after the header"] = (typeof(MalformedFileException), stream => [.. stream[..64], .. new byte[1000]]),
    };

    [Theory]
    [MemberData(nameof(Damaged))]
    public void A_damaged_stream_fails_with_a_format_exception(string name)
    {
        (Type failure, Func<byte[], byte[]> change) = s_damaged[name];
        byte[] stream = change(HasselbladTestFile.Stream(8, new int[Pixels]));

        Assert.Throws(failure, () => HasselbladTestFile.Read(HasselbladTestFile.Build(stream, 7)).Dispose());
    }

    [Fact]
    public void A_cancelled_decode_stops()
    {
        byte[] file = HasselbladTestFile.Build(HasselbladTestFile.Stream(8, new int[Pixels]), 7);
        var token = new CancellationToken(canceled: true);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new HasselbladReader().ReadFrame(ByteSource.FromMemory(file), CameraStream.Context(token: token))
        );
    }

    // The file with zeros after it.
    private sealed class PaddedSource(byte[] file, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            int count = (int)Math.Clamp(length - offset, 0, buffer.Length);
            buffer[..count].Clear();
            int there = (int)Math.Clamp(file.Length - offset, 0, count);
            file.AsSpan((int)Math.Min(offset, file.Length), there).CopyTo(buffer);
            return count;
        }

        public void Dispose() { }
    }

    private static byte[] Changed(byte[] stream, int at, byte value)
    {
        stream[at] = value;
        return stream;
    }

    private static byte[] Compressed(byte predictor, int shots)
    {
        var random = new Random(23);
        int[] differences = [.. Enumerable.Range(0, Pixels * shots).Select(i => random.Next(-1 << i % 12, (1 << i % 12) + 1))];
        return HasselbladTestFile.Build(
            HasselbladTestFile.Stream(predictor, differences),
            7,
            raw => raw.Remove(277).Short(277, shots).Short(50714, 256).Short(50717, 65_535)
        );
    }
}
