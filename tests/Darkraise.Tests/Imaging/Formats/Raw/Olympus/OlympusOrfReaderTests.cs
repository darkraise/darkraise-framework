using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Olympus;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;
using static Darkraise.Tests.Imaging.Formats.Raw.CompactMakers;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Olympus;

public class OlympusOrfReaderTests
{
    // dcraw's rule of apply_tiff, with the first strip's bytes, 12 bits where the file says 16.
    [Theory]
    [InlineData(12, 1, 150, "rows 150, unit 4")]
    [InlineData(12, 1, 148, "rows 150, unit 1")]
    [InlineData(12, 2, 150, "rows 150, unit 1, odd from 2148")]
    [InlineData(12, 1, 160, "rows 160, unit 3, a byte after ten, swap 1")]
    [InlineData(16, 1, 160, "rows 160, unit 3, a byte after ten, swap 1")]
    [InlineData(16, 1, 100, "compressed")]
    [InlineData(16, 1, 14, "rows 200, shift 4")]
    public void The_form_is_told_by_the_first_strip(int bits, int photometric, int rowBytes, string expected)
    {
        const int Width = 100;
        const int Height = 20;
        VendorTiff tiff = Open(page =>
            page.Long(256, Width)
                .Long(257, Height)
                .Short(258, bits)
                .Short(259, 1)
                .Short(262, photometric)
                .Long(273, 100)
                .Long(279, (uint)(rowBytes * Height))
        );

        OlympusForm form = OlympusForm.Find(tiff, tiff.Directories[0], Width, Height, 0);

        Assert.Equal(12, form.Bits);
        Assert.Equal(expected, Describe(form.Packed));
    }

    // 1,500 bytes of even rows, and the odd ones from the next multiple of 2,048 on.
    private static string Describe(PackedLayout? layout)
    {
        if (layout is null)
            return "compressed";
        Assert.Equal(100, layout.Offset);
        string text = string.Create(CultureInfo.InvariantCulture, $"rows {layout.RowBytes}");
        text += layout.IsWords ? $", shift {layout.WordShift}" : $", unit {layout.UnitBytes}";
        if (layout.OddRowsOffset is { } odd)
            text += $", odd from {odd}";
        if (layout.ByteAfterTenSamples)
            text += ", a byte after ten";
        return layout.ColumnSwap == 0 ? text : $"{text}, swap {layout.ColumnSwap}";
    }

    [Theory]
    [InlineData(10, 6)]
    [InlineData(12, 4)]
    [InlineData(0, 4)]
    public void Words_hold_their_valid_bits_at_the_top(int validBits, int shift)
    {
        VendorTiff tiff = Open(page =>
            page.Long(256, 100).Long(257, 20).Short(258, 16).Short(259, 1).Long(273, 100, 200).Long(279, 200, 200)
        );

        OlympusForm form = OlympusForm.Find(tiff, tiff.Directories[0], 100, 20, validBits);

        Assert.Equal(shift, form.Packed!.WordShift);
        Assert.Equal(16 - shift, form.Bits);
    }

    // The C-5060 states 1,949 rows of 1,950.
    [Fact]
    public void An_odd_number_of_rows_lacks_the_last_one()
    {
        VendorCase item = Case("olympus-c5060wz");
        byte[] file = Bytes("olympus-c5060wz");
        Patch(file, 257, 31, 273);
        using IByteSource source = Source(file);

        using RawFrame frame = ReaderOf(source).ReadFrame(source, Context());

        item.AssertSamples(frame);
    }

    // An OM-3 states black for 12 bits and holds 14; its coder is another one.
    [Fact]
    public void A_file_of_14_bits_has_its_black_scaled_and_its_own_decoder()
    {
        byte[] file = Bytes("olympus-e-pm2");
        const int ImageProcessing = 3264 + 1356;
        PatchNote(file, ImageProcessing, 0x611, 14);
        PatchNote(file, ImageProcessing, 0x600, 254, 254, 254, 254);
        using IByteSource source = Source(file);

        VendorPicture picture = OlympusOrfReader.Read(source, Context(), out _, out OlympusForm form, out OlympusNote note);

        Assert.Equal([1016.0, 1016, 1016, 1016], picture.Facts.Levels.Black);
        Assert.Equal([16383.0], picture.Facts.Levels.White);
        Assert.Equal((14, null), (form.Bits, form.Packed));
        Assert.NotNull(note.ImageProcessing);
    }

    [Theory]
    [InlineData("E-300", 3360, 2504, 3340, 2504)]
    [InlineData("E-330", 3360, 2504, 3330, 2504)]
    [InlineData("E-30", 4100, 3084, 4096, 3084)]
    [InlineData("E-P3", 4080, 3040, 4056, 3040)]
    [InlineData("E-M5MarkII", 9280, 6938, 9274, 6932)]
    [InlineData("TG-4", 4640, 3472, 4624, 3472)]
    [InlineData("E-500", 3360, 2504, 3340, 2504)]
    [InlineData("TG-5", 4040, 3016, 4014, 3016)]
    [InlineData("TG-6", 4040, 3016, 4014, 3016)]
    [InlineData("TG-7", 4040, 3016, 4014, 3016)]
    [InlineData("STYLUS1", 4000, 2992, 3984, 2992)]
    [InlineData("STYLUS1,1s", 4000, 2992, 3984, 2992)]
    [InlineData("E-M1", 4640, 3472, 4640, 3472)]
    public void Covered_columns_lie_at_the_right(string model, int width, int height, int across, int down)
    {
        using IByteSource source = Source(
            Build(page =>
                page.Long(256, (uint)width)
                    .Long(257, (uint)height)
                    .Short(258, 16)
                    .Short(259, 1)
                    .Long(273, 100)
                    .Long(279, 1000)
                    .Ascii(271, "OLYMPUS")
                    .Ascii(272, model)
            )
        );

        VendorPicture picture = OlympusOrfReader.Read(source, Context(), out _, out _, out _);

        Assert.Equal(new RectI(0, 0, across, down), picture.Facts.ActiveArea);
    }

    // Of uncompressed words, dcraw's: the first two cameras state a black that is none, and all three end below 12 bits.
    [Theory]
    [InlineData("E-300", 14, 0, 4035)]
    [InlineData("E-500", 14, 0, 4035)]
    [InlineData("E-330", 14, 64, 3961)]
    [InlineData("E-300", 150, 64, 4095)]
    public void Three_cameras_have_levels_of_their_own_in_words(string model, int rowBytes, int black, int white)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory exif = tiff.NewDirectory()
            .Bytes(37500, 7, [.. "OLYMP\0\x1\0"u8, .. Hex("0100 1210 0300 04000000 00000000")]);
        tiff.Add(
            tiff.NewDirectory()
                .Long(256, 100)
                .Long(257, 20)
                .Short(258, rowBytes == 14 ? 16 : 12)
                .Short(259, 1)
                .Long(273, 100)
                .Long(279, (uint)(rowBytes * 20))
                .Ascii(271, "OLYMPUS")
                .Ascii(272, model)
                .Pointer(34665, exif)
        );
        byte[] file = [.. tiff.Build(), .. Hex("4000 4000 4000 4000")];
        "RO"u8.CopyTo(file.AsSpan(2));

        // The four blacks lie at the file's end.
        int entry = file.AsSpan().IndexOf(Hex("1210 0300 04000000"));
        BitConverter.GetBytes(file.Length - 8).CopyTo(file, entry + 8);
        using IByteSource source = Source(file);

        RawLevels levels = OlympusOrfReader.Read(source, Context(), out _, out _, out _).Facts.Levels;

        Assert.All(levels.Black, level => Assert.Equal(black, level));
        Assert.All(levels.White, level => Assert.Equal(white, level));
    }

    // The C-7070's: in the directory of the raw development, since it has none of the image processing.
    [Fact]
    public void The_crop_of_older_cameras_is_with_the_raw_development()
    {
        // Entry 0x3000 of the note points to a directory of four shorts behind it.
        byte[] note =
        [
            .. "OLYMP\0\x1\0"u8,
            .. Hex("0100 0030 0D00 01000000 1A000000 00000000"),
            .. Hex("0400 1206 0300 01000000 06000000 1306 0300 01000000 03000000"),
            .. Hex("1406 0300 01000000 000C0000 1506 0300 01000000 00090000 00000000"),
        ];
        var crop = new OlympusNote(MakerNote.Open(Source(note), 0, note.Length, 0, true, "Olympus", Context())).Crop();

        Assert.Equal(new RectI(6, 3, 3072, 2304), crop);
    }

    // One tag each, as the generations of cameras have it.
    [Theory]
    [InlineData(0x1017, 3, "8001 4000", 0x1018, 3, "9601 4000", 1.5, 1.5859375)]
    [InlineData(0x2011, 3, "01B4 0120", 0, 0, "", 1.703125, 1.125)]
    [InlineData(0xF00, 7, "614@176:01C0 0140", 0, 0, "", 1.75, 1.25)]
    [InlineData(0xF00, 7, "734@148:01C0 0140", 0, 0, "", 1.75, 1.25)]
    [InlineData(0xF00, 7, "494@148:01C0 0140", 0, 0, "", 0, 0)]
    [InlineData(0xE80, 7, "256@48:0001 0001", 0, 0, "", 2.13915625, 1.7503359375)]
    public void The_gains_of_older_cameras(
        int tag,
        int type,
        string value,
        int other,
        int otherType,
        string otherValue,
        double red,
        double blue
    )
    {
        var note = new OlympusNote(Note([(tag, type, value), .. other == 0 ? [] : new[] { (other, otherType, otherValue) }]));

        Assert.Equal(red == 0 ? [] : [red, 1, blue], note.Gains());
    }

    [Fact]
    public void The_previews_of_the_note_are_found()
    {
        const int Thumbnail = 20960;
        const int Preview = 3264 + 48960;
        byte[] file = Bytes("olympus-e-pm2");
        byte[] jpeg = Hex("FFD8 FFC0 000B 08 0078 00A0 01 011100 FFD9");
        jpeg.CopyTo(file, Thumbnail);
        jpeg.CopyTo(file, Preview);
        using IByteSource source = Source(file);

        IReadOnlyList<RawPreview> previews = ReaderOf(source).ReadPreviews(source, Context());

        Assert.Equal(
            [(Thumbnail, 9653), (Preview, 911472)],
            previews.Select(preview => ((int)preview.Offset, (int)preview.Length))
        );
    }

    private static VendorTiff Open(Action<TiffTestDirectory> fill) => VendorTiff.Open(Source(Build(fill)), 0, Context());

    private static byte[] Build(Action<TiffTestDirectory> fill)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory page = tiff.NewDirectory();
        fill(page);
        tiff.Add(page);
        byte[] file = tiff.Build();
        "RO"u8.CopyTo(file.AsSpan(2));
        return file;
    }

    // The shorts of an entry of a little-endian maker note.
    private static void PatchNote(byte[] file, int directory, int tag, params ushort[] values)
    {
        int count = BitConverter.ToUInt16(file, directory);
        int entry = Enumerable
            .Range(0, count)
            .Select(i => directory + 2 + 12 * i)
            .Single(at => BitConverter.ToUInt16(file, at) == tag);
        int place = BitConverter.ToInt32(file, entry + 4) <= 2 ? entry + 8 : 3264 + BitConverter.ToInt32(file, entry + 8);
        for (int i = 0; i < values.Length; i++)
            BitConverter.GetBytes(values[i]).CopyTo(file, place + 2 * i);
    }

    // A little-endian note with the signature of the older cameras. A value is hexadecimal, or as many zeros with two numbers
    // in them: length@place:number.
    private static MakerNote? Note(params (int Tag, int Type, string Value)[] entries)
    {
        List<byte> note = [.. "OLYMP\0\x1\0"u8, .. BitConverter.GetBytes((ushort)entries.Length)];
        int free = note.Count + 12 * entries.Length + 4;
        var values = new List<byte>();
        foreach ((int tag, int type, string text) in entries)
        {
            byte[] value = Value(text);
            note.AddRange(BitConverter.GetBytes((ushort)tag));
            note.AddRange(BitConverter.GetBytes((ushort)type));
            note.AddRange(BitConverter.GetBytes(value.Length / (type == 3 ? 2 : 1)));
            if (value.Length == 4)
            {
                note.AddRange(value);
                continue;
            }

            note.AddRange(BitConverter.GetBytes(free + values.Count));
            values.AddRange(value);
        }

        byte[] bytes = [.. note, 0, 0, 0, 0, .. values];
        return MakerNote.Open(Source(bytes), 0, bytes.Length, 0, true, "Olympus", Context());
    }

    private static byte[] Value(string text)
    {
        if (text.Split('@', ':') is not [var length, var place, var numbers])
            return Hex(text);

        byte[] value = new byte[int.Parse(length, CultureInfo.InvariantCulture)];
        Hex(numbers).CopyTo(value, int.Parse(place, CultureInfo.InvariantCulture));
        return value;
    }
}
