using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Tests.Imaging.Formats.Raw.MediumFormat;

public class PhaseOneReaderTests
{
    // Each file, and the start of the SHA-256 of its corrected samples as LibRaw 0.22.1 gives them for the same bytes; of the
    // bad columns, which LibRaw mends by a rule of its own, as dcraw 9.28 does.
    internal static readonly Dictionary<string, (Func<IiqTestFile> Make, string Hash)> Made = new()
    {
        ["plain words"] = (() => IiqTestFile.Plain(), "b461d905a43a40c7"),
        ["plain big-endian words"] = (() => IiqTestFile.Plain(little: false), "b461d905a43a40c7"),
        ["masked words, format 1"] = (() => IiqTestFile.Plain().Number(0x10e, 1).Number(0x112, 0x5ba4_ecbf), "a72ea9933953465e"),
        ["masked words, format 2"] = (() => IiqTestFile.Plain().Number(0x10e, 2).Number(0x112, 0x5ba4_ecbf), "a4bb80161b915428"),
        ["masked big-endian words"] = (
            () => IiqTestFile.Plain(little: false).Number(0x10e, 2).Number(0x112, 0x5ba4_ecbf),
            "acb4d79d33db25f1"
        ),
        ["format 3"] = (() => IiqTestFile.Compressed(3), "26834bc5821023a9"),
        ["format 5"] = (() => IiqTestFile.Compressed(5), "0328406ce37327ff"),
        ["format 8"] = (() => IiqTestFile.Compressed(8), "b461d905a43a40c7"),
        ["format 3, big-endian"] = (() => IiqTestFile.Compressed(3, little: false), "26834bc5821023a9"),
        ["black with both tables"] = (
            () =>
            {
                IiqTestFile file = IiqTestFile.Compressed(8).Number(0x21d, 900);
                return file.Block(
                        0x223,
                        file.Words([.. Enumerable.Range(0, 2 * IiqTestFile.Height).Select(i => i * 37 % 60 - 30)])
                    )
                    .Block(0x225, file.Words([.. Enumerable.Range(0, 2 * IiqTestFile.Width).Select(i => i * 53 % 80 - 40)]));
            },
            "f285feacfca308d0"
        ),
        ["single defects, at the border too"] = (
            () =>
                With(
                    0x400,
                    file =>
                        file.Words(
                            5,
                            5,
                            129,
                            0,
                            6,
                            5,
                            129,
                            0,
                            5,
                            6,
                            129,
                            0,
                            6,
                            6,
                            129,
                            0,
                            0,
                            0,
                            129,
                            0,
                            1,
                            0,
                            129,
                            0,
                            63,
                            39,
                            129,
                            0,
                            62,
                            39,
                            129,
                            0,
                            0,
                            20,
                            129,
                            0,
                            5,
                            5,
                            129,
                            0,
                            70,
                            5,
                            129,
                            0,
                            5,
                            50,
                            129,
                            0,
                            8,
                            8,
                            138,
                            0
                        )
                ),
            "e18c4164541b2d4a"
        ),
        ["bad columns"] = (
            () => With(0x400, file => file.Words(4, 0, 131, 0, 5, 0, 137, 0, 31, 0, 131, 0, 60, 0, 137, 0, 90, 0, 131, 0)),
            "e986b31ae5ed7e3c"
        ),
        ["flat field of floats"] = (
            () => With(0x401, file => Field(file, value => file.Floats(value / 32768f), 1)),
            "08dc1fda21a98db7"
        ),
        ["flat field of words"] = (() => With(0x410, file => Field(file, value => file.Words(value), 1)), "08dc1fda21a98db7"),
        ["flat field of red and blue"] = (
            () => With(0x40b, file => Field(file, value => file.Words(value), 2)),
            "ba5f0b5a7a201935"
        ),
        ["another flat field"] = (() => With(0x416, file => Field(file, value => file.Words(value), 1)), "08dc1fda21a98db7"),
        ["curve of the right half"] = (
            () => With(0x419, file => file.Floats(0, 0, 10.5f, 0, 0.02f, 0, 1e-6f, 0.001f, 20)),
            "29fbe7f4d8089509"
        ),
        ["curve of the whole sensor"] = (() => With(0x41a, file => file.Floats(5, 0.01f, 1e-6f, 1e-11f)), "06f5b8b1d88e9d94"),
        ["gain of each quarter"] = (
            () =>
                With(
                    0x41e,
                    file =>
                    {
                        float[] numbers = new float[21];
                        (numbers[4], numbers[10], numbers[14], numbers[18]) = (0.05f, -0.03f, 0.011f, 5);
                        return file.Floats(numbers);
                    }
                ),
            "dc6920866fcf3db2"
        ),
        ["linearity of each quarter"] = (
            () =>
                With(
                    0x41f,
                    file =>
                        file.Numbers([
                            .. Enumerable.Range(0, 64).Select(i => (i % 16 + 1) * 1000 + i / 16 * 13 * (i % 5) - i % 7),
                        ])
                ),
            "55af718e3d8c645e"
        ),
        ["levels of each quarter"] = (
            () =>
                With(
                    0x431,
                    file =>
                        file.Numbers([
                            .. Enumerable.Range(1, 7).Select(i => i * i * 1100),
                            .. Enumerable.Range(0, 28).Select(i => 9800 + i * 211 % 400),
                        ])
                ),
            "c444dc41d23a7a9a"
        ),
        ["rate that grows with the row"] = (
            () =>
            {
                IiqTestFile file = IiqTestFile.Plain().Number(0x21a, 70);
                return file.Corrected((0x412, Rates(file, 10, 100)), (0x412, Rates(file, 73, 1)), (0x412, Rates(file, 60, 100)));
            },
            "289a1b55c3955cac"
        ),
        ["corrections in the order of the file, the first gains alone"] = (
            () =>
            {
                IiqTestFile file = IiqTestFile.Plain();
                byte[] gains = file.Floats([.. Enumerable.Repeat(0.25f, 21)]);
                return file.Corrected(
                    (0x41a, file.Floats(300, 0, 0, 0)),
                    (0x41e, gains),
                    (0x41e, gains),
                    (0x431, new byte[140]),
                    (0x999, []),
                    (0x41a, file.Floats(-700, 0, 0, 0))
                );
            },
            "777cdf8b3da38f9c"
        ),
    };

    public static TheoryData<string> MadeNames => [.. Made.Keys];

    [Theory]
    [MemberData(nameof(MadeNames))]
    public void A_form_gives_the_corrected_samples_of_the_reference(string name)
    {
        (Func<IiqTestFile> make, string hash) = Made[name];
        byte[] file = make().Build();

        using RawPicture one = MediumCorpusTests.Corrected(IiqTestFile.Read(file));
        using RawPicture many = MediumCorpusTests.Corrected(IiqTestFile.Read(file, workers: 5), workers: 5);

        Assert.Equal(hash, MediumCorpusTests.Hash(one));
        Assert.Equal(hash, MediumCorpusTests.Hash(many));
    }

    [Fact]
    public void The_words_of_a_plain_file_are_its_samples()
    {
        using RawFrame frame = IiqTestFile.Read(IiqTestFile.Plain().Build());

        for (int y = 0; y < IiqTestFile.Height; y++)
            Assert.Equal(IiqTestFile.Samples.AsSpan(y * IiqTestFile.Width, IiqTestFile.Width), frame.Row(y));
    }

    [Fact]
    public void Columns_after_the_last_eight_are_whole_samples()
    {
        const int Columns = 60;

        using RawFrame frame = IiqTestFile.Read(IiqTestFile.Compressed(8, columns: Columns).Build());

        for (int y = 0; y < IiqTestFile.Height; y++)
            Assert.Equal(IiqTestFile.Samples.AsSpan(y * IiqTestFile.Width, Columns), frame.Row(y));
    }

    // Of a grid of 65,535 columns those that reach the picture are held and stepped, not all of them for every row.
    [Theory]
    [InlineData(0x401, 1)]
    [InlineData(0x40b, 2)]
    public void A_flat_field_far_wider_than_the_picture_costs_no_more_than_one_as_wide(uint tag, int fields)
    {
        IiqTestFile file = IiqTestFile.Plain();
        byte[] Field(int columns) =>
            [
                .. file.Words(0, 0, columns, 60, 1, 30, 0, 0),
                .. Enumerable
                    .Range(0, 2 * columns * fields)
                    .SelectMany(i =>
                        tag == 0x401
                            ? file.Floats(1 + i % columns % 100 / 200f)
                            : file.Words(32_768 + i / fields % columns % 100 * 50)
                    ),
            ];

        byte[] wide = file.Corrected((tag, Field(65_535))).Build();
        byte[] narrow = file.Corrected((tag, Field(100))).Build();
        using RawFrame frame = IiqTestFile.Read(wide);
        RawCorrection field = frame.Facts.StoredCorrections[1];
        using RawPicture ofWide = MediumCorpusTests.Corrected(IiqTestFile.Read(wide));
        using RawPicture ofNarrow = MediumCorpusTests.Corrected(IiqTestFile.Read(narrow));
        using var picture = new RawPicture(frame.TakeSamples(), 0, frame.Width * 2, frame.Width, frame.Height, 1, null);

        long requested = Requested(() => field.Apply(picture, CameraStream.Context()));

        Assert.InRange(field.ExtraBytes(frame.Width, frame.Height, 1), requested, 64 * 1024);
        Assert.Equal(MediumCorpusTests.Hash(ofNarrow), MediumCorpusTests.Hash(ofWide));
        Assert.NotEqual(Made["plain words"].Hash, MediumCorpusTests.Hash(ofWide));
    }

    [Fact]
    public void A_flat_field_beside_the_picture_changes_nothing()
    {
        IiqTestFile file = IiqTestFile.Plain();
        byte[] field = [.. file.Words(500, 0, 64, 40, 8, 8, 0, 0), .. new byte[8 * 5 * 2]];

        using RawPicture picture = MediumCorpusTests.Corrected(IiqTestFile.Read(file.Corrected((0x410, field)).Build()));

        Assert.Equal(Made["plain words"].Hash, MediumCorpusTests.Hash(picture));
    }

    [Fact]
    public void A_window_a_thread_and_the_files_corrections_count_against_the_limit()
    {
        const int FrameBytes = IiqTestFile.Width * IiqTestFile.Height * 2;
        const int Window = 64 * 1024;
        const int Block = 200_000;
        byte[] file = IiqTestFile.Compressed(3).Corrected((0x999, new byte[Block])).Build();
        DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = FrameBytes + Window + 1000 };

        using RawFrame frame = new PhaseOneReader().ReadFrame(
            ByteSource.FromMemory(file),
            CameraStream.Context(workers: 8, limits)
        );

        Assert.InRange(frame.Facts.StoredCorrections[0].ExtraBytes(IiqTestFile.Width, IiqTestFile.Height, 1), Block, Block + 100);
        Assert.Throws<ImageLimitExceededException>(() =>
            new PhaseOneReader().ReadFrame(
                ByteSource.FromMemory(file),
                CameraStream.Context(workers: 8, limits with { MaxDecompressedBytes = FrameBytes + Window })
            )
        );
    }

    [Fact]
    public void An_odd_corner_moves_to_the_next_even_one_and_the_pattern_stays_on_the_sensor()
    {
        byte[] file = IiqTestFile.Plain().Number(0x10b, 1).Number(0x10d, 39).Build();

        using RawFrame frame = IiqTestFile.Read(file);

        Assert.Equal(new RectI(4, 2, 60, 38), frame.Facts.ActiveArea);
        Assert.Equal([1, 2, 0, 1], frame.Facts.Mosaic!.Colors);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 6)]
    [InlineData(2, 8)]
    [InlineData(3, 3)]
    public void The_turn_is_an_exif_orientation(int turn, int orientation)
    {
        using RawFrame frame = IiqTestFile.Read(IiqTestFile.Plain().Number(0x100, (uint)turn).Build());

        Assert.Equal(orientation, frame.Facts.Orientation);
    }

    // Its samples are another decoder's work, which a build may lack; what lies before them is read in any build.
    [Fact]
    public void A_file_of_format_6_has_its_size_and_colour()
    {
        byte[] file = IiqTestFile.Compressed(3).Number(0x10e, 6).Block(0x107, IiqTestFile.Plain().Floats(2, 1, 3)).Build();
        IByteSource source = ByteSource.FromMemory(file);

        Assert.Equal(new SizeI(60, 38), new PhaseOneReader().ReadSize(source, CameraStream.Context()));
        Assert.Equal([2, 1, 3, 0], new PhaseOneReader().ReadColor(source, CameraStream.Context()).CamMul);
    }

    // The numbers of the IQ3 100MP's file, whose camera dcraw does not know. The matrix is Phase One's own, so that it is near
    // LibRaw's 2.431, -1.175, -0.256, -0.295, 1.437, -0.142, 0.025, -0.372, 1.347 without being it.
    [Fact]
    public void A_camera_that_no_table_lists_has_the_matrix_of_its_file()
    {
        IiqTestFile file = IiqTestFile.Plain();
        file.Block(0x106, file.Floats(1.193f, -0.2f, 0.007f, -0.018f, 1.129f, -0.111f, 0.028f, -0.173f, 1.145f))
            .Block(0x107, file.Floats(3.2264216f, 1, 1.3080478f));

        RawCameraColor color = new PhaseOneReader().ReadColor(ByteSource.FromMemory(file.Build()), CameraStream.Context());

        Assert.Equal(("Phase One", "Made"), (color.Make, color.Model));
        Assert.Equal([3.2264216f, 1, 1.3080478f, 0], color.CamMul);
        float[] expected = [2.4313f, -1.1750f, -0.2562f, 0, -0.2952f, 1.4369f, -0.1416f, 0, 0.0251f, -0.3723f, 1.3472f, 0];
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], color.RgbCam[i], 0.001);

        // It is from balanced samples, so the balance stands for the sensor's answer to daylight.
        Assert.Equal([3.2264f, 1, 1.3080f, 0], color.PreMul, (a, b) => Math.Abs(a - b) < 0.02);
    }

    public static TheoryData<string> Refused => [.. s_refused.Keys];

    private static readonly Dictionary<string, (Type Failure, Action<IiqTestFile> Change)> s_refused = new()
    {
        ["format 4"] = (typeof(UnsupportedFormatException), file => file.Number(0x10e, 4)),
        ["format 7"] = (typeof(UnsupportedFormatException), file => file.Number(0x10e, 7)),
        ["a picture over the limits"] = (
            typeof(ImageLimitExceededException),
            file => file.Number(0x108, 60_000).Number(0x109, 60_000).Number(0x10c, 59_000).Number(0x10d, 59_000)
        ),
        ["more samples than bytes"] = (typeof(MalformedFileException), file => file.Number(0x108, 16_000).Number(0x109, 16_000)),
        ["more compressed samples than bits"] = (
            typeof(MalformedFileException),
            file => file.Number(0x10e, 3).Number(0x108, 16_000).Number(0x109, 16_000)
        ),
        ["no picture"] = (typeof(MalformedFileException), file => file.Number(0x10c, 0)),
        ["a picture past the samples"] = (typeof(MalformedFileException), file => file.Number(0x10a, 5)),
        ["compressed rows without their places"] = (typeof(MalformedFileException), file => file.Number(0x10e, 3)),
        ["black tables past the file"] = (typeof(MalformedFileException), file => file.Number(0x223, uint.MaxValue)),
        ["corrections past the file"] = (
            typeof(MalformedFileException),
            file => file.Block(0x110, new byte[64]).Number(0x10f, uint.MaxValue)
        ),
        ["no light above black"] = (typeof(MalformedFileException), file => file.Number(0x21d, 65_532)),
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_refused_file_has_no_size_and_no_frame_is_rented(string name)
    {
        (Type failure, Action<IiqTestFile> change) = s_refused[name];
        IiqTestFile made = IiqTestFile.Plain();
        change(made);
        byte[] file = made.Build();

        Assert.Throws(failure, () => new PhaseOneReader().ReadSize(ByteSource.FromMemory(file), CameraStream.Context()));
        long requested = Requested(() => Assert.Throws(failure, () => IiqTestFile.Read(file)));

        Assert.InRange(requested, 0, 64 * 1024);
    }

    public static TheoryData<string> Damaged => [.. s_damaged.Keys];

    private static readonly Dictionary<string, (Type Failure, Func<IiqTestFile, IiqTestFile> Change)> s_damaged = new()
    {
        ["a row that starts past the samples"] = (
            typeof(MalformedFileException),
            file => file.Block(0x21c, file.Numbers([.. Enumerable.Repeat(1 << 24, IiqTestFile.Height)]))
        ),
        ["a row without lengths"] = (
            typeof(MalformedFileException),
            file => file.Block(0x10f, [.. Enumerable.Repeat((byte)0xFF, 20_000)])
        ),
        ["too many corrections"] = (
            typeof(ImageLimitExceededException),
            file => file.Corrected([.. Enumerable.Repeat<(uint, byte[])>((0x999, []), 1001)])
        ),
        ["more bad columns than columns"] = (typeof(MalformedFileException), file => file.Corrected((0x400, Columns(file, 65)))),
        ["a flat field past its block"] = (
            typeof(MalformedFileException),
            file => file.Corrected((0x410, file.Words(0, 0, 64, 64, 1, 1, 0, 0)))
        ),
        ["bad columns in two lists, more than columns"] = (
            typeof(MalformedFileException),
            file => file.Corrected((0x400, Columns(file, 40)), (0x400, Columns(file, 25)))
        ),
        ["flat fields that share their bytes"] = (
            typeof(MalformedFileException),
            file => Shared(file, 0x410, Field(file, value => file.Words(value), 1))
        ),
        ["lists of defects that share their bytes"] = (
            typeof(MalformedFileException),
            file => Shared(file, 0x400, file.Words([.. Enumerable.Repeat<int[]>([5, 5, 129, 0], 8).SelectMany(entry => entry)]))
        ),
        ["a quarter whose levels end at 0"] = (typeof(MalformedFileException), file => file.Corrected((0x41f, new byte[256]))),
        ["an empty table of rates"] = (typeof(MalformedFileException), file => file.Corrected((0x412, new byte[256]))),
    };

    [Theory]
    [MemberData(nameof(Damaged))]
    public void A_damaged_part_fails_with_a_format_exception(string name)
    {
        (Type failure, Func<IiqTestFile, IiqTestFile> change) = s_damaged[name];
        byte[] file = change(IiqTestFile.Compressed(3)).Build();

        Assert.Throws(failure, () => IiqTestFile.Read(file).Dispose());
    }

    [Fact]
    public void Corrections_over_the_metadata_limit_are_refused()
    {
        byte[] file = IiqTestFile.Plain().Corrected((0x999, new byte[5000])).Build();
        DecodeLimits limits = DecodeLimits.Default with { MaxMetadataBytes = 5000 };

        Assert.Throws<ImageLimitExceededException>(() =>
            new PhaseOneReader().ReadSize(ByteSource.FromMemory(file), CameraStream.Context(limits: limits))
        );
    }

    [Fact]
    public void A_cancelled_decode_stops()
    {
        byte[] file = IiqTestFile.Compressed(3).Build();
        var token = new CancellationToken(canceled: true);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new PhaseOneReader().ReadFrame(ByteSource.FromMemory(file), CameraStream.Context(token: token))
        );
    }

    // Two entries name one table.
    private static IiqTestFile Shared(IiqTestFile file, int tag, byte[] data)
    {
        int[] directory = [2, 0, tag, data.Length, 16, tag, data.Length, 16];
        return file.Block(0x110, [.. "IIII"u8, .. file.Numbers(1, 16 + data.Length, 0), .. data, .. file.Numbers(directory)]);
    }

    private static byte[] Columns(IiqTestFile file, int count) =>
        file.Words([.. Enumerable.Repeat<int[]>([3, 0, 131, 0], count).SelectMany(entry => entry)]);

    private static IiqTestFile With(uint tag, Func<IiqTestFile, byte[]> data)
    {
        IiqTestFile file = IiqTestFile.Plain();
        return file.Corrected((tag, data(file)));
    }

    // 53x33 samples from column 5 and row 3 on, a crossing every 8 columns and 6 rows; so neither side is whole steps.
    private static byte[] Field(IiqTestFile file, Func<int, byte[]> gain, int fields) =>
        [
            .. file.Words(5, 3, 53, 33, 8, 6, 0, 0),
            .. Enumerable.Range(0, 7 * 6 * fields).SelectMany(i => gain(27_000 + i * 1237 % 12_000)),
        ];

    // Five knots in each of four columns, and a second table of five; the key is the number after the head.
    private static byte[] Rates(IiqTestFile file, int key, float scale)
    {
        int[] head = [0, 5, 5, 4, 1, 0, 0, 0, 0];
        IEnumerable<int> places = Enumerable.Range(0, 25);
        return
        [
            .. file.Numbers(head),
            .. file.Words(key),
            .. file.Floats([.. places.Select(i => (i * 7 % 11 - 5) * scale)]),
            .. file.Words([.. places.Select(i => (i % 5 + 1) * 1400 + i * 31)]),
        ];
    }

    private static long Requested(Action read)
    {
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            read();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requested;
    }
}
