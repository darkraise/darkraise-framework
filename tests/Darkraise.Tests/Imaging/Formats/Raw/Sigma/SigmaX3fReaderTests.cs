using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Sigma;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Sigma;

public class SigmaX3fReaderTests
{
    private const int Width = X3fTestFile.Width;
    private const int Height = X3fTestFile.Height;

    // The Polaroid x530: three numbers of ten bits in a word, the first one lowest.
    [Fact]
    public void Packed_rows_add_up_the_differences_their_numbers_name()
    {
        const int Stride = Width * 4 + 8;
        byte[] data = new byte[2048 + Stride * Height];
        // The differences of the numbers 1, 2 and 1023.
        PutWords(data, 2, 300, unchecked((ushort)-400));
        PutWords(data, 2 * 1023, 7);
        for (int y = 0; y < Height; y++)
        {
            X3fTestFile.Put(data, 2048 + y * Stride, 1 | 1023 << 10 | 1 << 20);
            X3fTestFile.Put(data, 2048 + y * Stride + 4, 2 | 1023 << 10 | (uint)y % 2 << 20);
            X3fTestFile.Put(data, 2048 + y * Stride + 8, 1);
        }

        using RawFrame frame = X3fTestFile.Read(new X3fTestFile().Image(3, 5, data, stride: Stride).Build(), workers: 2);

        // The first number is blue. -100 is stored as 0 and counted on.
        Assert.Equal([300, 7, 300, 300, 14, 0, 300, 14, 200, 300, 14, 200], frame.Row(0)[..12].ToArray());
        Assert.Equal([300, 7, 300, 600, 14, 0, 600, 14, 200, 600, 14, 200], frame.Row(7)[..12].ToArray());
    }

    // The SD9, SD10 and SD14: a code of its own for each number, and the rows in any order.
    [Fact]
    public void Coded_rows_start_as_much_higher_as_their_lowest_number_is_below_0()
    {
        using RawFrame frame = X3fTestFile.Read(CodedRows(lowest: true), workers: 3);

        // -7 is the lowest number of all rows.
        Assert.Equal([12, 0, 1007, 17, 5, 2007, 22, 10, 3007], frame.Row(5)[..9].ToArray());
        Assert.Equal([12, 12, 12, 17, 17, 17, 22, 22, 22], frame.Row(0)[..9].ToArray());
    }

    [Fact]
    public void Coded_rows_without_a_number_below_0_stay_as_they_are()
    {
        using RawFrame frame = X3fTestFile.Read(CodedRows(lowest: false));

        Assert.Equal([5, 5, 5, 10, 10, 10, 15, 15, 15], frame.Row(5)[..9].ToArray());
    }

    [Theory]
    [InlineData(3, 0x1E)]
    [InlineData(1, 0x1E)]
    public void Planes_give_the_three_channels(uint type, uint format)
    {
        int[][] planes = [Samples(1, Width, Height), Samples(2, Width, Height), Samples(3, Width, Height)];
        byte[] data = X3fTestFile.Planes(planes, [Width, Width, Width]);

        using RawFrame frame = X3fTestFile.Read(new X3fTestFile().Image(type, format, data).Build(), workers: 3);

        AssertPlanes(frame, (x, y, channel) => planes[channel][y * Width + x]);
    }

    // The dp Quattros' upper plane has more columns than the picture.
    [Theory]
    [InlineData(0x23, Width + 3)]
    [InlineData(0x25, Width)]
    [InlineData(0x27, Width)]
    public void A_sample_of_a_Quattros_lower_planes_fills_four_places(uint format, int topWidth)
    {
        const int Half = Width / 2;
        int[][] planes = [Samples(1, Half, Height / 2), Samples(2, Half, Height / 2), Samples(3, topWidth, Height)];
        byte[] data = X3fTestFile.Planes(planes, [Half, Half, topWidth], hasSizes: true);

        using RawFrame frame = X3fTestFile.Read(new X3fTestFile().Image(1, format, data).Build(), workers: 2);

        AssertPlanes(
            frame,
            (x, y, channel) => channel == 2 ? planes[2][y * topWidth + x] : planes[channel][y / 2 * Half + x / 2]
        );
        // The shield as the lower planes see it: the first row, and the first and the last column.
        int[] shielded = [.. Enumerable.Range(0, Half), .. Side(0), .. Side(Half - 1), .. Enumerable.Range(3 * Half, Half)];
        Assert.Equal(shielded.Average(place => planes[0][place]), frame.Facts.Levels.Black[0], 1e-9);

        static IEnumerable<int> Side(int column) => Enumerable.Range(0, Height / 2).Select(y => y * Half + column);
    }

    [Fact]
    public void A_binned_Quattro_has_three_planes_of_one_size()
    {
        const int Wide = Width + 4;
        int[][] planes = [Samples(1, Width, Height), Samples(2, Width, Height), Samples(3, Wide, Height)];
        byte[] data = X3fTestFile.Planes(planes, [Width, Width, Wide], hasSizes: true);

        using RawFrame frame = X3fTestFile.Read(new X3fTestFile().Image(1, 0x23, data).Build());

        AssertPlanes(frame, (x, y, channel) => planes[channel][y * (channel == 2 ? Wide : Width) + x]);
    }

    [Fact]
    public void The_settings_state_the_area_and_the_levels()
    {
        using RawFrame frame = X3fTestFile.Read(Made().Build());

        Assert.Equal(new RectI(2, 1, 8, 6), frame.Facts.ActiveArea);
        Assert.Equal(new RectI(0, 0, 8, 6), frame.Facts.Crop);
        Assert.Null(frame.Facts.Mosaic);
        Assert.Equal([4000, 4100, 4200], frame.Facts.Levels.White);
        // 64 on 20 places of the shielded rows and 16 of the columns, whose ends lie in none of the rows.
        Assert.Equal([64, 128, 192], frame.Facts.Levels.Black);
    }

    // A camera may keep a part of its sensor, or add up its places.
    [Fact]
    public void An_area_counts_from_the_part_the_file_keeps_and_in_its_resolution()
    {
        X3fTestFile file = Made()
            .With(
                X3fTestFile.Numbers("KeepImageArea", [4], [10, 20, 33, 35]),
                X3fTestFile.Numbers("ActiveImageArea", [4], [12, 0, 29, 32])
            );

        using RawFrame frame = X3fTestFile.Read(file.Build());

        Assert.Equal(new RectI(1, 0, 9, 7), frame.Facts.ActiveArea);
    }

    // The planes hold 1000 in the lower shield and 64 everywhere else.
    [Theory]
    [InlineData("SIGMA DP2", null, 64)]
    [InlineData("SIGMA sd Quattro H", 41u, 64)]
    [InlineData("SIGMA DP1", null, 532)]
    public void The_lower_shield_of_two_cameras_does_not_count(string model, uint? camera, double black)
    {
        int[] plane = [.. Enumerable.Range(0, Width * Height).Select(i => i / Width == Height - 1 ? 1000 : 64)];
        X3fTestFile file = new X3fTestFile { Properties = [("CAMMODEL", model), ("CAMMANUF", "SIGMA")] }
            .Image(3, 0x1E, X3fTestFile.Planes([plane, plane, plane], [Width, Width, Width]))
            .Without("DarkShieldColRange");
        if (camera is { } number)
            file.With(X3fTestFile.Numbers("CAMERAID", [1], number));

        using RawFrame frame = X3fTestFile.Read(file.Build());

        Assert.Equal(black, frame.Facts.Levels.Black[0]);
    }

    [Theory]
    [InlineData(null, "RawSaturationLevel", 3000)]
    [InlineData(14u, "RawSaturationLevel", 16383)]
    [InlineData(null, "", 4000)]
    public void White_is_the_sensors_depth_or_the_level_of_its_generation(uint? depth, string raw, double white)
    {
        X3fTestFile file = Made();
        if (depth is { } bits)
            file.With(X3fTestFile.Numbers("ImageDepth", [1], bits));
        if (raw.Length != 0)
            file.With([.. Balances("DP1_"), X3fTestFile.Words(raw, 3000, 3100, 3200)]);

        using RawFrame frame = X3fTestFile.Read(file.Build());

        Assert.Equal(white, frame.Facts.Levels.White[0]);
    }

    // Gains 2, 1 and 4 after a factor of 0.5 for the first, over daylight's 1, 1 and 2; the matrix leaves sRGB as it is.
    [Theory]
    [InlineData("", "Overcast", null, "TempGainFact")]
    [InlineData("DP1_", "Overcast", null, "SensorAdjustmentGainFact")]
    [InlineData("DP1_", "Overcast", null, "FNumberGainFact")]
    [InlineData("", "Auto", 4, "DigitalISOGain")]
    public void The_as_shot_balance_gives_the_gains_and_the_matrix(string prefix, string header, int? number, string factor)
    {
        X3fTestFile file = Made(header)
            .With(Balances(prefix))
            .With(X3fTestFile.Floats(factor, [3], 0.5f, 1, 1), X3fTestFile.Words("RawSaturationLevel", 3000, 3000, 3000));
        if (number is { } balance)
            file.With(X3fTestFile.Bytes("WhiteBalance", (byte)balance));

        RawCameraColor color = Color(file);

        Assert.Equal(("Sigma", "Made"), (color.Make, color.Model));
        Assert.Equal([2, 1, 4, 0], color.CamMul);
        AssertClose([1, 1, 2], color.PreMul.AsSpan(0, 3), 1e-3);
        AssertClose([0.5f, 0.5f, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], color.RgbCam, 1e-3);
    }

    // Of a Quattro the settings state the balance, by a number.
    [Theory]
    [InlineData(1, "Auto")]
    [InlineData(2, "Sunlight")]
    [InlineData(3, "Shade")]
    [InlineData(4, "Overcast")]
    [InlineData(5, "Incandescent")]
    [InlineData(6, "Fluorescent")]
    [InlineData(7, "Flash")]
    [InlineData(8, "Custom")]
    [InlineData(12, "AutoLSP")]
    [InlineData(11, "Auto")]
    public void A_number_names_the_balance(byte number, string name)
    {
        X3fTestFile file = Made("no name")
            .With(
                X3fTestFile.List("WhiteBalanceGains", ("Other", "OtherGain"), (name, "ItsGain")),
                X3fTestFile.Floats("OtherGain", [3], 1, 1, 1),
                X3fTestFile.Floats("ItsGain", [3], 2, 1, 4),
                X3fTestFile.Bytes("WhiteBalance", number)
            );

        Assert.Equal([2, 1, 4, 0], Color(file).CamMul);
    }

    // The first cameras' settings have a matrix to XYZ instead, whose answer to white gives the gains.
    [Fact]
    public void A_matrix_to_XYZ_gives_both_when_there_are_no_gains()
    {
        X3fTestFile file = Made("Daylight")
            .With(
                X3fTestFile.List("WhiteBalanceIlluminants", ("Sunlight", "ToXyz")),
                X3fTestFile.List("WhiteBalanceCorrections", ("Sunlight", "Same")),
                X3fTestFile.Floats(
                    "ToXyz",
                    [3, 3],
                    0.4124f * 2,
                    0.3576f,
                    0.1805f * 4,
                    0.2126f * 2,
                    0.7152f,
                    0.0722f * 4,
                    0.0193f * 2,
                    0.1192f,
                    0.9505f * 4
                ),
                X3fTestFile.Floats("Same", [3, 3], 1, 0, 0, 0, 1, 0, 0, 0, 1)
            );

        RawCameraColor color = Color(file);

        AssertClose([2, 1, 4, 0], color.CamMul, 1e-3);
        AssertClose([2, 1, 4, 0], color.PreMul, 1e-3);
        AssertClose([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], color.RgbCam, 1e-3);
    }

    [Fact]
    public void Settings_without_the_balance_give_the_unit_matrix()
    {
        RawCameraColor color = Color(Made("Shade").With(Balances("")).With(X3fTestFile.Words("RawSaturationLevel", 9, 9, 9)));

        Assert.Equal([0, 0, 0, 0], color.CamMul);
        Assert.Equal([1, 1, 1, 0], color.PreMul);
        Assert.Equal([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], color.RgbCam);
    }

    [Theory]
    [InlineData(0u, 1)]
    [InlineData(90u, 6)]
    [InlineData(180u, 3)]
    [InlineData(270u, 8)]
    [InlineData(45u, 1)]
    public void The_header_states_the_orientation_in_degrees(uint rotation, int orientation)
    {
        X3fTestFile file = new X3fTestFile { Rotation = rotation }.Image(3, 0x1E, Shielded());

        using RawFrame frame = X3fTestFile.Read(file.Build());

        Assert.Equal(orientation, frame.Facts.Orientation);
    }

    // A header of version 4 says neither, and the file has no properties.
    [Fact]
    public void A_Quattro_has_its_name_and_orientation_in_the_preview()
    {
        byte[] exif =
        [
            .. "II*\0"u8,
            8,
            0,
            0,
            0,
            3,
            0,
            0x0F,
            1,
            2,
            0,
            6,
            0,
            0,
            0,
            50,
            0,
            0,
            0,
            0x10,
            1,
            2,
            0,
            11,
            0,
            0,
            0,
            56,
            0,
            0,
            0,
            0x12,
            1,
            3,
            0,
            1,
            0,
            0,
            0,
            8,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            .. "SIGMA\0sd Quattro\0"u8,
        ];
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE1, 0, (byte)(exif.Length + 8), .. "Exif\0\0"u8, .. exif, .. SmallJpeg.AsSpan(2)];
        X3fTestFile file = new X3fTestFile
        {
            Version = 0x4_0002,
            Rotation = 90,
            Properties = [],
        }
            .Image(2, 0x12, jpeg)
            .Image(3, 0x1E, Shielded());

        using RawFrame frame = X3fTestFile.Read(file.Build());
        RawPreview preview = Assert.Single(Previews(file));

        Assert.Equal(("Sigma", "sd Quattro"), (frame.Facts.Color.Make, frame.Facts.Color.Model));
        Assert.Equal(8, frame.Facts.Orientation);
        Assert.Equal((RawPreviewKind.Jpeg, 16, 8, 8), (preview.Kind, preview.Width, preview.Height, preview.Orientation));
    }

    [Fact]
    public void The_previews_are_the_JPEG_ones_and_the_rows_without_a_gap()
    {
        X3fTestFile file = new X3fTestFile()
            .Image(2, 3, new byte[60], 5, 4, 15)
            .Image(2, 3, new byte[64], 5, 4, 16)
            .Image(2, 11, new byte[64], 5, 4)
            .Image(2, 0x12, SmallJpeg)
            .Image(2, 0x19, SmallJpeg);

        IReadOnlyList<RawPreview> previews = Previews(file);

        Assert.Equal([RawPreviewKind.Rgb8, RawPreviewKind.Jpeg, RawPreviewKind.Jpeg], previews.Select(preview => preview.Kind));
        Assert.Equal((5, 4, 260L, 60L), (previews[0].Width, previews[0].Height, previews[0].Offset, previews[0].Length));
    }

    public static TheoryData<string> Refused => [.. s_refused.Keys];

    private static readonly Dictionary<string, (Type Failure, Func<byte[]> Make)> s_refused = new()
    {
        ["an unknown format"] = (typeof(UnsupportedFormatException), () => new X3fTestFile().Image(3, 0x20, Shielded()).Build()),
        ["no raw picture"] = (
            typeof(MalformedFileException),
            () => new X3fTestFile().Image(2, 3, new byte[60], 5, 4, 15).Build()
        ),
        ["a picture over the limits"] = (
            typeof(ImageLimitExceededException),
            () => new X3fTestFile().Image(3, 0x1E, Shielded(), 60_000, 60_000).Build()
        ),
        ["planes shorter than their codes"] = (
            typeof(MalformedFileException),
            () => new X3fTestFile().Image(1, 0x1E, Shielded(), 16_000, 16_000).Build()
        ),
        ["coded rows shorter than their codes"] = (
            typeof(MalformedFileException),
            () => new X3fTestFile().Image(3, 6, new byte[80_000], 16_000, 16_000).Build()
        ),
        ["packed rows shorter than the picture"] = (
            typeof(MalformedFileException),
            () => new X3fTestFile().Image(3, 5, new byte[80_000], 16_000, 16_000, 64_000).Build()
        ),
        ["packed rows that overlap"] = (
            typeof(MalformedFileException),
            () => new X3fTestFile().Image(3, 5, new byte[80_000], stride: 40).Build()
        ),
        ["planes that do not fit the picture"] = (
            typeof(MalformedFileException),
            () => new X3fTestFile().Image(1, 0x23, QuattroPlanes(Width / 2 - 1)).Build()
        ),
        ["no white level"] = (typeof(MalformedFileException), () => Made().Without("SaturationLevel").Build()),
        ["samples of 40 bits"] = (
            typeof(MalformedFileException),
            () => Made().With(X3fTestFile.Numbers("ImageDepth", [1], 40)).Build()
        ),
        ["65 sections"] = (typeof(ImageLimitExceededException), () => Changed(Made().Build(), DirectoryOf, 8, 65)),
        ["a section outside the file"] = (typeof(MalformedFileException), () => Changed(Made().Build(), DirectoryOf, 16, 9999)),
        ["no directory"] = (typeof(MalformedFileException), () => Changed(Made().Build(), DirectoryOf, 0, 0)),
        ["settings of an unknown type"] = (typeof(UnsupportedFormatException), () => Changed(Made().Build(), SettingsOf, 8, 7)),
        ["settings larger than their codes"] = (
            typeof(MalformedFileException),
            () => Changed(Changed(Made().Build(), SettingsOf, 8, 5), SettingsOf, 12, 0x7FFF_FFFF)
        ),
        ["another signature"] = (typeof(MalformedFileException), () => Changed(Made().Build(), _ => 0, 0, 0)),
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_refused_file_has_no_size_and_no_frame_is_rented(string name)
    {
        (Type failure, Func<byte[]> make) = s_refused[name];
        byte[] file = make();

        Assert.Throws(failure, () => new SigmaX3fReader().ReadSize(ByteSource.FromMemory(file), CameraStream.Context()));
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws(failure, () => X3fTestFile.Read(file));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, 64 * 1024);
    }

    [Theory]
    [InlineData("KeepImageArea")]
    [InlineData("no shield")]
    [InlineData("white below black")]
    public void Levels_that_cannot_be_known_are_refused(string name)
    {
        X3fTestFile file = Made();
        file = name switch
        {
            "KeepImageArea" => file.Without(name),
            "no shield" => file.Without("DarkShieldTop").Without("DarkShieldBottom").Without("DarkShieldColRange"),
            _ => file.With(X3fTestFile.Words("SaturationLevel", 4000, 128, 4000)),
        };

        Assert.Throws<MalformedFileException>(() => X3fTestFile.Read(file.Build()));
    }

    // Beside the frame there are windows of the file and the settings.
    [Fact]
    public void The_memory_beside_the_frame_counts()
    {
        const long FrameBytes = Width * Height * 6;
        IByteSource source = ByteSource.FromMemory(Made().Build());
        RawDecodeContext context = CameraStream.Context(
            limits: DecodeLimits.Default with
            {
                MaxDecompressedBytes = FrameBytes * 2,
            }
        );

        Assert.Throws<ImageLimitExceededException>(() => new SigmaX3fReader().ReadFrame(source, context));
    }

    [Fact]
    public void A_cancelled_decode_stops()
    {
        IByteSource source = ByteSource.FromMemory(Made().Build());
        var token = new CancellationToken(canceled: true);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new SigmaX3fReader().ReadFrame(source, CameraStream.Context(token: token))
        );
    }

    // The header of a grey picture of 16x8.
    private static byte[] SmallJpeg { get; } = CameraStream.Hex("FFD8 FFC0 000B 08 0008 0010 01 011100 FFD9");

    private static int DirectoryOf(byte[] file) => BitConverter.ToInt32(file.AsSpan(^4));

    // The section after the raw picture.
    private static int SettingsOf(byte[] file) => BitConverter.ToInt32(file.AsSpan(DirectoryOf(file) + 24));

    private static byte[] Changed(byte[] file, Func<byte[], int> part, int offset, uint value)
    {
        X3fTestFile.Put(file, part(file) + offset, value);
        return file;
    }

    private static X3fTestFile Made(string balance = "Auto") => new X3fTestFile { Balance = balance }.Image(3, 0x1E, Shielded());

    // 64, 128 and 192 where the shield is, and three times as much inside.
    private static byte[] Shielded()
    {
        int[][] planes =
        [
            .. Enumerable
                .Range(1, 3)
                .Select(channel =>
                    (int[])
                        [
                            .. Enumerable
                                .Range(0, Width * Height)
                                .Select(i =>
                                    channel * 64 * (i / Width is 0 or Height - 1 || i % Width is 0 or Width - 1 ? 1 : 3)
                                ),
                        ]
                ),
        ];
        return X3fTestFile.Planes(planes, [Width, Width, Width]);
    }

    private static byte[] QuattroPlanes(int lowerWidth)
    {
        int[] lower = Samples(1, lowerWidth, Height / 2);
        return X3fTestFile.Planes([lower, lower, Samples(3, Width, Height)], [lowerWidth, lowerWidth, Width], hasSizes: true);
    }

    private static (string, byte[])[] Balances(string prefix) =>
        [
            X3fTestFile.List(prefix + "WhiteBalanceGains", ("Overcast", "CloudGain"), ("Sunlight", "SunGain")),
            X3fTestFile.List(prefix + "WhiteBalanceColorCorrections", ("Overcast", "CloudMatrix")),
            X3fTestFile.Floats("CloudGain", [3], 4, 1, 4),
            X3fTestFile.Floats("SunGain", [3], 2, 1, 2),
            X3fTestFile.Floats("CloudMatrix", [3, 3], 0.5f, 0.5f, 0, 0, 1, 0, 0, 0, 1),
        ];

    private static RawCameraColor Color(X3fTestFile file) =>
        new SigmaX3fReader().ReadColor(ByteSource.FromMemory(file.Build()), CameraStream.Context());

    private static IReadOnlyList<RawPreview> Previews(X3fTestFile file) =>
        new SigmaX3fReader().ReadPreviews(ByteSource.FromMemory(file.Build()), CameraStream.Context());

    private static void AssertClose(float[] expected, ReadOnlySpan<float> actual, double tolerance)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i], tolerance);
    }

    private static int[] Samples(int seed, int width, int height)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, width * height).Select(_ => random.Next(3000))];
    }

    private static void AssertPlanes(RawFrame frame, Func<int, int, int, int> sample)
    {
        Assert.Equal((Width, Height, 3), (frame.Width, frame.Height, frame.Channels));
        for (int y = 0; y < Height; y++)
        {
            for (int i = 0; i < Width * 3; i++)
                Assert.True(sample(i / 3, y, i % 3) == frame.Row(y)[i], $"Sample {i} of row {y} is {frame.Row(y)[i]}.");
        }
    }

    private static void PutWords(byte[] data, int offset, params ReadOnlySpan<ushort> words)
    {
        foreach (ushort word in words)
        {
            data[offset++] = (byte)word;
            data[offset++] = (byte)(word >> 8);
        }
    }

    // The numbers 1, 2 and 3 are +5, -7 and +1000; their codes have 1, 2 and 14 bits. Row 5 has green below 0.
    private static byte[] CodedRows(bool lowest)
    {
        byte[] tables = new byte[2048 + 4096];
        PutWords(tables, 2, 5, unchecked((ushort)-7), 1000);
        X3fTestFile.Put(tables, 2048 + 4, 1u << 27);
        X3fTestFile.Put(tables, 2048 + 8, 2u << 27 | 0b10);
        X3fTestFile.Put(tables, 2048 + 12, 14u << 27 | 0b11_0000_0000_0001);
        const string Five = "0";
        const string Row = Five + "10 11000000000001" + Five + Five + "11000000000001" + Five + Five + "11000000000001";
        byte[] first = X3fTestFile.Pack(new string('0', 3 * Width));
        byte[] other = X3fTestFile.Pack(Row + new string('0', 3 * (Width - 3)));
        byte[] places = new byte[4 * Height];
        if (lowest)
            X3fTestFile.Put(places, 4 * 5, (uint)first.Length);
        return new X3fTestFile().Image(3, 6, [.. tables, .. first, .. other, .. new byte[2 * Width], .. places]).Build();
    }
}
