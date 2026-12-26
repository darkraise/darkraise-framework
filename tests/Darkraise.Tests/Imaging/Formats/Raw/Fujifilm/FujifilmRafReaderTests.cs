using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Fujifilm;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.Fujifilm;

public class FujifilmRafReaderTests
{
    private const string XT10 = "fujifilm-x-t10";
    private const string XPro1 = "fujifilm-x-pro1";
    private const string S5000 = "fujifilm-finepix-s5000";
    private const string S2Pro = "fujifilm-finepix-s2pro";
    private const string XT3 = "fujifilm-x-t3";
    private const string XT50 = "fujifilm-x-t50";

    private static readonly Dictionary<string, VendorCase> s_cases = VendorCase
        .Load("fujifilm")
        .Concat(VendorCase.Load("libraw").Where(item => item.Id is XT3 or XT50))
        .ToDictionary(item => item.Id);

    private static readonly FujifilmRafReader s_reader = new();

    [Theory]
    [InlineData(XT10, 1)]
    [InlineData(XT10, 8)]
    [InlineData(XPro1, 1)]
    [InlineData(XPro1, 8)]
    [InlineData(S5000, 1)]
    [InlineData(S5000, 8)]
    [InlineData(S2Pro, 1)]
    [InlineData(S2Pro, 8)]
    public void The_samples_are_LibRaws(string id, int workers)
    {
        using IByteSource source = s_cases[id].Open();
        using RawFrame frame = s_reader.ReadFrame(source, CameraStream.Context(workers));

        s_cases[id].AssertSamples(frame);
    }

    [Theory]
    [InlineData(XT10)]
    [InlineData(XPro1)]
    [InlineData(XT3)]
    [InlineData(XT50)]
    public void An_X_Trans_file_has_LibRaws_area_colours_and_levels(string id)
    {
        VendorCase item = s_cases[id];
        RawFrameFacts facts = Facts(item, out SizeI size);

        Assert.Equal(CutTo(item.Area("area"), size), facts.ActiveArea);
        Assert.Equal((6, 6), (facts.Mosaic!.Columns, facts.Mosaic.Rows));
        Assert.Equal(Numbers(item, "xtrans"), facts.Mosaic.Colors.Select(color => (double)color));
        Assert.Equal((6, 6), (facts.Levels.BlackColumns, facts.Levels.BlackRows));
        Assert.Equal(item.Black(6, 6), facts.Levels.Black.Select(level => (int)level));
        Assert.Equal([item.Facts.GetProperty("white").GetDouble()], facts.Levels.White);
        Assert.Equal(1, facts.Orientation);
        Assert.Empty(facts.LinearCorrections);
        Assert.Empty(facts.PictureCorrections);
    }

    // LibRaw states the size of the turned picture, so the places here are counted by hand from dcraw's mapping.
    [Theory]
    [InlineData(S5000, 24, 4, 1424, 2152, 2, new byte[] { 0, 2, 1, 1, 2, 0, 1, 1 }, new double[] { 1, 10, 0, 0, 10, 1, 0, 0 }, 1)]
    [InlineData(
        S2Pro,
        32,
        24,
        2880,
        2144,
        4,
        new byte[] { 0, 1, 2, 1, 2, 1, 0, 1 },
        new double[] { 119, 125, 118, 125, 118, 125, 119, 125 },
        6
    )]
    public void A_SuperCCD_keeps_the_stored_places(
        string id,
        int left,
        int top,
        int width,
        int height,
        int columns,
        byte[] colors,
        double[] black,
        int orientation
    )
    {
        VendorCase item = s_cases[id];
        RawFrameFacts facts = Facts(item, out _);

        double[] stated = Numbers(item, "superCcd");
        Assert.Equal(width, (int)stated[0] << (stated[1] == 0 ? 1 : 0));
        Assert.Equal(new RectI(left, top, width, height), facts.ActiveArea);
        Assert.Equal((columns, 8 / columns), (facts.Mosaic!.Columns, facts.Mosaic.Rows));
        Assert.Equal(colors, facts.Mosaic.Colors);
        Assert.Equal(orientation, facts.Orientation);
        Assert.IsType<SuperCcdDiamondCorrection>(Assert.Single(facts.LinearCorrections));
        Assert.IsType<SuperCcdTurnCorrection>(Assert.Single(facts.PictureCorrections));

        // dcraw's row of the S2 Pro has levels of its own.
        if (id == S2Pro && !HasLaterRows)
        {
            Assert.Equal([128.0], facts.Levels.Black);
            Assert.Equal([3861.0], facts.Levels.White);
            return;
        }

        Assert.Equal((columns, 8 / columns), (facts.Levels.BlackColumns, facts.Levels.BlackRows));
        Assert.Equal(black, facts.Levels.Black);
        Assert.Equal([item.Facts.GetProperty("white").GetDouble()], facts.Levels.White);
    }

    [Theory]
    [InlineData(XT10, "X-T10", true)]
    [InlineData(XPro1, "X-Pro1", true)]
    [InlineData(S5000, "S5000", true)]
    [InlineData(S2Pro, "S2Pro", false)]
    [InlineData(XT3, "X-T3", false)]
    [InlineData(XT50, "X-T50", false)]
    public void The_colours_are_LibRaws(string id, string model, bool isInDcrawsTable)
    {
        VendorCase item = s_cases[id];
        using IByteSource source = item.Open();
        RawCameraColor color = s_reader.ReadColor(source, CameraStream.Context());

        Assert.Equal(("Fujifilm", model), (color.Make, color.Model));
        Assert.Equal(Numbers(item, "camMul")[..3], color.CamMul[..3].Select(gain => (double)gain));
        if (!isInDcrawsTable && !HasLaterRows)
            return;
        Close(Numbers(item, "preMul"), color.PreMul);
        Close(Numbers(item, "rgbCam"), color.RgbCam);
    }

    // The numbers of the directory less the area's corner, and at the first two only the rows the cut has. Those of the two
    // SuperCCDs, 8 columns and 16 rows inside the area and 16 columns and 8 rows, are turned with the picture.
    [Theory]
    [InlineData(XT10, 18, 16, 4896, 8)]
    [InlineData(XPro1, 28, 12, 4896, 12)]
    [InlineData(S5000, 12, 12, 1990, 1498)]
    [InlineData(S2Pro, 12, 12, 2013, 3008)]
    public void The_crop_is_the_cameras(string id, int left, int top, int width, int height)
    {
        VendorCase item = s_cases[id];
        Assert.Equal(new RectI(left, top, width, height), Facts(item, out _).Crop);

        using IByteSource source = item.Open();
        Assert.Equal(new SizeI(width, height), s_reader.ReadSize(source, CameraStream.Context()));
    }

    // Without the decoder of the compressed form, which a build may leave out, it is refused by name.
    [Theory]
    [InlineData(XT3)]
    [InlineData(XT50)]
    public void A_compressed_file_goes_to_its_decoder(string id)
    {
        using IByteSource source = s_cases[id].Open();
        if (!HasLaterRows)
        {
            var failure = Assert.Throws<UnsupportedFormatException>(() => s_reader.ReadFrame(source, CameraStream.Context()));
            Assert.Contains("compressed Fujifilm RAF", failure.Message, StringComparison.Ordinal);
            return;
        }

        using RawFrame frame = s_reader.ReadFrame(source, CameraStream.Context());
        s_cases[id].AssertSamples(frame);
    }

    [Theory]
    [InlineData(XT10)]
    [InlineData(XPro1)]
    [InlineData(S5000)]
    [InlineData(S2Pro)]
    public void A_file_cut_at_any_eighth_fails_as_documented(string id)
    {
        using IByteSource whole = s_cases[id].Open();
        long end = s_cases[id].Ranges[^1].Offset + s_cases[id].Ranges[^1].Length;
        for (int eighth = 0; eighth < 8; eighth++)
            Attempt(new DamagedSource(whole, end * eighth / 8));

        Assert.Throws<MalformedFileException>(() => s_reader.ReadFrame(new DamagedSource(whole, 0), CameraStream.Context()));
        Assert.Throws<MalformedFileException>(() =>
            s_reader.ReadFrame(new DamagedSource(whole, end * 3 / 8), CameraStream.Context())
        );
    }

    [Theory]
    [InlineData(XT10)]
    [InlineData(XPro1)]
    [InlineData(S5000)]
    [InlineData(XT3)]
    public void A_file_with_changed_bytes_fails_only_as_documented(string id)
    {
        const int Mutations = 200;
        using IByteSource whole = s_cases[id].Open();
        byte[] header = new byte[0x94];
        whole.ReadAt(0, header);
        int jpeg = Offset(header, 0x54);
        int directory = Offset(header, 0x5C);
        int data = Offset(header, 0x64);
        (int Start, int Length)[] places =
        [
            (0, header.Length),
            (jpeg, 400),
            (directory, 400),
            (data, 400),
            (0x54, 0x28),
            (directory, 60),
        ];
        var random = new Random(20);
        for (int i = 0; i < Mutations; i++)
        {
            (int start, int length) = places[i % places.Length];
            var damaged = new DamagedSource(whole, whole.Length);
            for (int change = random.Next(1, 4); change > 0; change--)
                damaged.Changes[start + random.Next(length)] = (byte)random.Next(256);
            Attempt(damaged);
        }
    }

    [Fact]
    public void A_header_of_60000_by_60000_allocates_nothing()
    {
        byte[] words = new RafTestFile { Data = new byte[4096] }
            .Entry(0x100, 60_000, 60_000)
            .Build();
        byte[] packed = new RafTestFile { Data = new byte[4096] }
            .Picture(0xF001, 60_000)
            .Picture(0xF002, 60_000)
            .Picture(0xF003, 12)
            .Build();
        var limits = new DecodeLimits { MaxPixels = long.MaxValue, MaxDecompressedBytes = long.MaxValue };

        foreach (byte[] file in (byte[][])[words, packed])
        {
            Assert.InRange(Requested<ImageLimitExceededException>(file, DecodeLimits.Default), 0, 100_000);
            Assert.InRange(Requested<MalformedFileException>(file, limits), 0, 100_000);
        }
    }

    [Fact]
    public void Fourteen_bits_can_be_packed_in_units_of_four_bytes()
    {
        const int Width = 32;
        const int Height = 6;
        var random = new Random(4);
        ushort[] samples = [.. Enumerable.Range(0, Width * Height).Select(_ => (ushort)random.Next(1 << 14))];
        string bits = string.Concat(samples.Select(sample => Convert.ToString(sample, 2).PadLeft(14, '0')));
        byte[] data =
        [
            .. bits.Chunk(32).SelectMany(unit => unit.Chunk(8).Reverse()).Select(value => Convert.ToByte(new string(value), 2)),
        ];
        byte[] file = new RafTestFile { Data = data }
            .Picture(0xF001, Width)
            .Picture(0xF002, Height)
            .Picture(0xF003, 14)
            .Picture(0xF008, (uint)data.Length)
            .Build();

        using RawFrame frame = Read(file);

        Assert.Equal(samples, Samples(frame));
    }

    // Sensors with two kinds of places: 1 and 2 stand for the sensitive ones, 9 for the others.
    [Fact]
    public void The_second_picture_between_the_rows_of_the_first_is_left_out()
    {
        const int Width = 16;
        ushort[] data = [.. Enumerable.Range(0, 24 * Width * 2).Select(i => (ushort)(i % (2 * Width) < Width ? 1 + i % 2 : 9))];
        byte[] file = new RafTestFile { HasSecondPicture = true, Data = MemoryMarshal.AsBytes(data.AsSpan()).ToArray() }
            .Entry(0x100, 24, Width)
            .Entry(0x121, 12, 2 * Width)
            .Bytes(0x130, 0x80, 0x81, 0x82, 0x83)
            .Build();

        using RawFrame frame = Read(file);

        Assert.Equal((Width, 24), (frame.Width, frame.Height));
        Assert.Equal([1, 2], Samples(frame).Distinct().Select(sample => (int)sample).Order());
    }

    // Every sample holds the number of its colour: a wrong place in the stored pattern, in the turned mosaic or in the crop
    // would mix them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_flat_SuperCCD_picture_comes_out_flat(bool hasShiftedRows)
    {
        const int White = 15872;
        using IByteSource source = CameraStream.Source(FlatSuperCcd(hasShiftedRows));
        SizeI size = s_reader.ReadSize(source, CameraStream.Context());
        Assert.InRange(size.Width, 66, 68);
        Assert.InRange(size.Height, 66, 68);

        byte[] one = Picture(1);
        Assert.Equal(one, Picture(8));
        ushort[] expected = [.. new[] { 3000, 2000, 1000 }.Select(level => (ushort)Math.Round(level * 65535.0 / White)), 65535];
        ReadOnlySpan<ushort> picture = MemoryMarshal.Cast<byte, ushort>(one);
        Assert.Equal(size.Width * size.Height * 4, picture.Length);
        for (int i = 0; i < picture.Length; i++)
            Assert.InRange(picture[i], expected[i % 4] - 1, expected[i % 4] + 1);

        byte[] Picture(int workers)
        {
            var sink = new RowsSink();
            RawPipeline.Run(s_reader, source, sink, CameraStream.Context(workers));
            return sink.Rows.ToArray();
        }
    }

    // The stored picture takes 16,384 bytes, the turned one of 128x127 places 32,512, and its three channels 97,536 more.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_turned_SuperCCD_picture_counts_against_the_memory_limit(bool hasShiftedRows)
    {
        const long Held = 130_048;
        using IByteSource source = CameraStream.Source(FlatSuperCcd(hasShiftedRows));

        Assert.Contains($"128x127 holds {Held} bytes", Refusal(Held - 1), StringComparison.Ordinal);
        Assert.Contains($"beside the {Held} the decode holds", Refusal(Held), StringComparison.Ordinal);

        string Refusal(long limit) =>
            Assert
                .Throws<ImageLimitExceededException>(() =>
                    RawPipeline.Run(
                        s_reader,
                        source,
                        new RowsSink(),
                        CameraStream.Context(limits: DecodeLimits.Default with { MaxDecompressedBytes = limit })
                    )
                )
                .Message;
    }

    // 64x128 or 128x64 samples of 16 bits.
    private static byte[] FlatSuperCcd(bool hasShiftedRows)
    {
        ushort[] levels = [1000, 2000, 3000];
        byte[] colors = hasShiftedRows ? [0, 2, 1, 1, 2, 0, 1, 1] : [0, 1, 2, 1, 2, 1, 0, 1];
        int columns = hasShiftedRows ? 2 : 4;
        (int width, int height) = hasShiftedRows ? (64, 128) : (128, 64);
        ushort[] data =
        [
            .. Enumerable
                .Range(0, width * height)
                .Select(i => levels[colors[i / width % (8 / columns) * columns + i % width % columns]]),
        ];
        return new RafTestFile { Model = "FinePix Test", Data = MemoryMarshal.AsBytes(data.AsSpan()).ToArray() }
            .Entry(0x100, (ushort)height, (ushort)width)
            .Entry(0x110, 8, 16)
            .Entry(0x111, 48, 96)
            .Entry(0x121, 64, 128)
            .Bytes(0x130, (byte)(hasShiftedRows ? 0x80 : 0), 0, 0, 0)
            .Build();
    }

    // dcraw's margins and patterns by the size of the lit part.
    [Theory]
    [InlineData("X", 4096, 3000, 4000, 2990, 48, 4, 4000, 2990, false)]
    [InlineData("X", 4096, 3000, 4032, 3000, 0, 0, 4032, 3000, false)]
    [InlineData("X", 4992, 3290, 4936, 3290, 4, 0, 4936, 3290, false)]
    [InlineData("X", 3400, 2500, 3328, 2500, 34, 0, 3262, 2500, false)]
    [InlineData("X", 2900, 2200, 2848, 2136, 26, 32, 2848, 2136, true)]
    [InlineData("HS50EXR", 4000, 3000, 3900, 3000, 0, 0, 3902, 3000, true)]
    public void The_lit_part_lies_where_dcraw_has_it(
        string model,
        int storedWidth,
        int storedHeight,
        int litWidth,
        int litHeight,
        int left,
        int top,
        int width,
        int height,
        bool isBlueFirst
    )
    {
        byte[] file = new RafTestFile { Model = model }
            .Entry(0x100, (ushort)storedHeight, (ushort)storedWidth)
            .Entry(0x121, (ushort)litHeight, (ushort)litWidth)
            .Bytes(0x130, 0x0A, 0x0B, 0x09, 0x08)
            .Build();
        using IByteSource source = CameraStream.Source(file);

        RawFrameFacts facts = RafFile.Open(source, CameraStream.Context()).ReadFacts();

        Assert.Equal(new RectI(left, top, width, height), facts.ActiveArea);
        Assert.Equal(new RectI(0, 0, width, height), facts.Crop);
        Assert.Equal(isBlueFirst ? [2, 1, 1, 0] : [0, 1, 1, 2], facts.Mosaic!.Colors.Select(color => (int)color));
    }

    // The areas LibRaw gives for whole files of an X-T10, X-S20, X-T3, X-T50, GFX 50S II and GFX100 II.
    [Theory]
    [InlineData(4992, 3296, 4936, 3296, 6, 0, 4934, 3296)]
    [InlineData(6336, 4182, 6252, 4182, 0, 6, 6252, 4176)]
    [InlineData(6384, 4182, 6252, 4182, 0, 6, 6246, 4170)]
    [InlineData(7872, 5196, 7752, 5184, 0, 6, 7752, 5178)]
    [InlineData(8472, 6210, 8280, 6210, 0, 0, 8280, 6208)]
    [InlineData(11808, 8754, 11664, 8750, 0, 2, 11662, 8746)]
    public void The_lit_part_of_some_sensors_goes_by_the_stored_size(
        int storedWidth,
        int storedHeight,
        int litWidth,
        int litHeight,
        int left,
        int top,
        int width,
        int height
    )
    {
        byte[] file = new RafTestFile()
            .Entry(0x100, (ushort)storedHeight, (ushort)storedWidth)
            .Entry(0x121, (ushort)litHeight, (ushort)litWidth)
            .Bytes(0x130, 0x0A, 0x0B, 0x09, 0x08)
            .Build();
        using IByteSource source = CameraStream.Source(file);
        var limits = new DecodeLimits { MaxPixels = 200_000_000 };

        RawFrameFacts facts = RafFile.Open(source, CameraStream.Context(limits: limits)).ReadFacts();

        Assert.Equal(new RectI(left, top, width, height), facts.ActiveArea);
    }

    // The balances of an S7000 and an F700, whose gains LibRaw gives as 150, 80, 105 and 131, 80, 97.
    [Theory]
    [InlineData("FinePix S7000", 80, 167, 119, 150, 105)]
    [InlineData("FinePixS2Pro", 80, 163, 125, 146, 110)]
    [InlineData("FinePix S5000", 80, 163, 125, 146, 110)]
    [InlineData("FinePix S20Pro", 80, 163, 125, 146, 110)]
    [InlineData("FinePix F700", 80, 146, 110, 131, 97)]
    [InlineData("FinePixS3Pro", 80, 163, 125, 163, 125)]
    public void Five_cameras_state_red_and_blue_too_high(
        string model,
        int green,
        int statedRed,
        int statedBlue,
        int red,
        int blue
    )
    {
        byte[] file = new RafTestFile { Model = model }
            .Entry(0x100, 100, 100)
            .Entry(0x2FF0, (ushort)green, (ushort)statedRed, (ushort)green, (ushort)statedBlue)
            .Build();
        using IByteSource source = CameraStream.Source(file);

        Assert.Equal([red, green, blue, 0], s_reader.ReadColor(source, CameraStream.Context()).CamMul);
    }

    [Fact]
    public void The_as_shot_gains_can_be_missing()
    {
        using IByteSource source = CameraStream.Source(new RafTestFile().Entry(0x100, 100, 100).Build());

        Assert.Equal([0, 0, 0, 0], s_reader.ReadColor(source, CameraStream.Context()).CamMul);
    }

    [Theory]
    [InlineData(XT10, 2)]
    [InlineData(S5000, 2)]
    [InlineData(S2Pro, 2)]
    public void The_cameras_JPEG_and_its_thumbnail_are_the_previews(string id, int count)
    {
        using IByteSource source = s_cases[id].Open();
        byte[] header = new byte[0x94];
        source.ReadAt(0, header);

        IReadOnlyList<RawPreview> previews = s_reader.ReadPreviews(source, CameraStream.Context());

        Assert.Equal(count, previews.Count);
        Assert.All(previews, preview => Assert.Equal(RawPreviewKind.Jpeg, preview.Kind));
        Assert.All(previews, preview => Assert.Equal(id == S2Pro ? 6 : 1, preview.Orientation));
        Assert.Equal(((long)Offset(header, 0x54), (long)Offset(header, 0x58)), (previews[0].Offset, previews[0].Length));
        Assert.True(previews[0].Width > previews[1].Width);
    }

    [Fact]
    public void A_file_without_a_sound_JPEG_has_no_previews()
    {
        using IByteSource source = CameraStream.Source(new RafTestFile().Entry(0x100, 100, 100).Build());

        Assert.Empty(s_reader.ReadPreviews(source, CameraStream.Context()));
    }

    [Fact]
    public void Damaged_directories_are_refused()
    {
        byte[] sound = new RafTestFile { Data = new byte[20_000] }
            .Entry(0x100, 100, 100)
            .Build();
        Read(sound).Dispose();

        Refused(new RafTestFile { Data = new byte[20_000] });
        Refused(new RafTestFile { Data = new byte[20_000] }.Entry(0x100, 0, 100));
        Refused(new RafTestFile { Data = new byte[9_000] }.Entry(0x100, 100, 100));
        Refused(
            new RafTestFile { Data = new byte[20_000] }
                .Entry(0x100, 100, 100)
                .Bytes(0x131, [.. Enumerable.Repeat((byte)3, 36)])
        );
        Refused(
            new RafTestFile { Data = new byte[20_000] }
                .Picture(0xF001, 100)
                .Picture(0xF002, 100)
                .Picture(0xF003, 14)
                .Picture(0xF008, 9_000)
        );

        byte[] crowded = [.. sound];
        crowded[0x100 + 2] = 1;
        Assert.Throws<MalformedFileException>(() => Read(crowded));

        static void Refused(RafTestFile file) => Assert.Throws<MalformedFileException>(() => Read(file.Build()));
    }

    [Fact]
    public void A_digital_back_and_odd_depths_are_refused_by_name()
    {
        byte[] back = new RafTestFile { Model = "DBP for GX680" }
            .Entry(0x100, 100, 100)
            .Build();
        byte[] odd = new RafTestFile().Picture(0xF001, 100).Picture(0xF002, 100).Picture(0xF003, 10).Build();

        Assert.Contains("DBP", Assert.Throws<UnsupportedFormatException>(() => Read(back)).Message, StringComparison.Ordinal);
        Assert.Contains("10 bits", Assert.Throws<UnsupportedFormatException>(() => Read(odd)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cancelled_decode_stops()
    {
        using IByteSource source = s_cases[S5000].Open();
        var context = CameraStream.Context(token: new CancellationToken(canceled: true));

        Assert.ThrowsAny<OperationCanceledException>(() => s_reader.ReadFrame(source, context));
    }

    // Whether this build has the files that come from LibRaw: the rows that only its table has, and the compressed form's decoder.
    private static bool HasLaterRows => CameraTable.TryFind("Fujifilm", "X-T5", out _);

    private static RawFrameFacts Facts(VendorCase item, out SizeI size)
    {
        using IByteSource source = item.Open();
        var file = RafFile.Open(source, CameraStream.Context());
        size = file.Size;
        return file.ReadFacts();
    }

    private static RawFrame Read(byte[] file)
    {
        using IByteSource source = CameraStream.Source(file);
        return s_reader.ReadFrame(source, CameraStream.Context());
    }

    private static void Attempt(IByteSource source)
    {
        try
        {
            s_reader.ReadPreviews(source, CameraStream.Context());
        }
        catch (FileFormatException)
        {
            // What a damaged file may do.
        }

        try
        {
            s_reader.ReadSize(source, CameraStream.Context());
            s_reader.ReadFrame(source, CameraStream.Context()).Dispose();
        }
        catch (FileFormatException)
        {
            // Likewise.
        }
    }

    private static long Requested<T>(byte[] file, DecodeLimits limits)
        where T : Exception
    {
        using IByteSource source = CameraStream.Source(file);
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<T>(() => s_reader.ReadFrame(source, CameraStream.Context(limits: limits)));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requested;
    }

    private static ushort[] Samples(RawFrame frame) =>
        [.. Enumerable.Range(0, frame.Height).SelectMany(y => frame.Row(y).ToArray())];

    private static RectI CutTo(RectI area, SizeI size) => RectI.Intersect(area, new RectI(0, 0, size.Width, size.Height));

    private static double[] Numbers(VendorCase item, string name) =>
        [.. item.Facts.GetProperty(name).EnumerateArray().Select((JsonElement value) => value.GetDouble())];

    // LibRaw's numbers are printed with nine digits, and its floats differ from ours in the last ones.
    private static void Close(double[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i], 1e-5);
    }

    private static int Offset(byte[] header, int at) =>
        System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(at));

    private sealed class DamagedSource(IByteSource source, long length) : IByteSource
    {
        public Dictionary<long, byte> Changes { get; } = [];

        public long Length => length;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            int count = source.ReadAt(offset, buffer[..(int)Math.Clamp(length - offset, 0, buffer.Length)]);
            foreach ((long at, byte value) in Changes)
            {
                if (at >= offset && at < offset + count)
                    buffer[(int)(at - offset)] = value;
            }

            return count;
        }

        public void Dispose() { }
    }

    private sealed class RowsSink : IPixelSink
    {
        public List<byte> Rows { get; } = [];

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) => Rows.AddRange(rows);
    }
}
