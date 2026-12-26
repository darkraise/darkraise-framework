using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Compression;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Legacy;

public class LeafMosReaderTests
{
    private const int LeafJpeg = 99;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Words_come_from_strips_and_from_tiles(bool isTiled)
    {
        byte[] first = Hex("0001 0002 0003 0004 0005 0006 0007 0008");
        byte[] second = Hex("0009 000A 3FFF 000C");
        TiffTestFile tiff = Tiff(4, 3, 1);
        TiffTestDirectory raw = tiff.Chain[0].Segments([first, isTiled ? [.. second, .. new byte[8]] : second], isTiled);
        if (isTiled)
            raw.Short(322, 4).Short(323, 2);
        else
            raw.Short(278, 2);

        using RawFrame frame = Read(tiff);

        Assert.Equal([1, 2, 3, 4], frame.Row(0).ToArray());
        Assert.Equal([5, 6, 7, 8], frame.Row(1).ToArray());
        Assert.Equal([9, 10, 0x3FFF, 12], frame.Row(2).ToArray());
        Assert.Equal([0x3FFF], frame.Facts.Levels.White);
    }

    [Theory]
    [InlineData(15, 0x1FFF)]
    [InlineData(16, 0x3FFF)]
    public void A_stream_of_15_bits_has_half_the_white_level(int bits, double white)
    {
        TiffTestFile tiff = Tiff(4, 2, LeafJpeg);
        LosslessJpegStream stream = new LosslessJpegStream
        {
            Width = 4,
            Height = 2,
            Precision = (byte)bits,
        }.Units(1, 1, 100 - (1 << (bits - 1)), 1, 1, 1, 100, 1, 1, 1);
        tiff.Chain[0].Strip(stream.ToArray());

        using RawFrame frame = Read(tiff);

        Assert.Equal([200, 201, 202, 203], frame.Row(1).ToArray());
        Assert.Equal([white], frame.Facts.Levels.White);
    }

    // The turn of the stored samples, and the place of the 1, which is red's; places go around the four.
    [Theory]
    [InlineData(0, "1 3 2 0", 0, 1, 1, 2)]
    [InlineData(0, "0 1 2 3", 1, 0, 2, 1)]
    [InlineData(0, "0 2 1 3", 1, 2, 0, 1)]
    [InlineData(0, "0 2 3 1", 2, 1, 1, 0)]
    [InlineData(90, "1 3 2 0", 1, 0, 2, 1)]
    [InlineData(180, "1 3 2 0", 2, 1, 1, 0)]
    [InlineData(270, "0 1 2 3", 0, 1, 1, 2)]
    public void The_mosaic_follows_from_the_place_of_red_and_the_turn(int turn, string places, int a, int b, int c, int d)
    {
        using RawFrame frame = Read(
            Tiff(4, 2, 1, Record("CaptProf_raw_data_rotation", $"{turn}"), Record("CaptProf_mosaic_pattern", places))
        );

        Assert.Equal([(byte)a, (byte)b, (byte)c, (byte)d], frame.Facts.Mosaic!.Colors);
    }

    [Theory]
    [InlineData(null, "90", 6)]
    [InlineData("90", "360", 8)]
    [InlineData("180", null, 3)]
    [InlineData("0", "-90", 8)]
    [InlineData("0", "0", 1)]
    [InlineData(null, null, 5)]
    public void The_orientation_is_the_angle_less_the_turn_of_the_stored_samples(string? stored, string? angle, int expected)
    {
        TiffTestFile tiff = Tiff(
            4,
            2,
            1,
            stored is null ? [] : Record("CaptProf_raw_data_rotation", stored),
            angle is null ? [] : Record("ImgProf_rotation_angle", angle)
        );
        tiff.Chain[0].Short(274, 5);

        using RawFrame frame = Read(tiff);

        Assert.Equal(expected, frame.Facts.Orientation);
    }

    // The table lists no Volare, so the file's matrix counts: here the one to ROMM is the unit.
    [Fact]
    public void A_back_the_table_does_not_list_has_the_file_s_matrix()
    {
        using RawFrame frame = Read(
            Tiff(
                4,
                2,
                1,
                Record("NeutObj_neutrals", "1000\n500\n1000\n250"),
                Record("NeutObj_neutrals", "1 1 1 1"),
                Record("ShootObj_back_type", "2"),
                Record("CaptProf_color_matrix", "1 0 0 0 1 0 0 0 1")
            )
        );

        RawCameraColor color = frame.Facts.Color;
        Assert.Equal(("Leaf", "Volare"), (color.Make, color.Model));
        Assert.Equal([2, 1, 4, 0], color.CamMul);
        // The matrix is from balanced samples.
        Assert.Equal([2, 1, 4, 0], color.PreMul);
        Assert.Equal(
            [2.034193f, -0.72742f, -0.306766f, 0, -0.228811f, 1.231729f, -0.002922f, 0, -0.008565f, -0.153273f, 1.161839f, 0],
            color.RgbCam
        );
    }

    [Fact]
    public void A_matrix_may_be_stored_as_numbers()
    {
        byte[] unit = Hex("3F800000 00000000 00000000 00000000 3F800000 00000000 00000000 00000000 3F800000");

        using RawFrame frame = Read(Tiff(4, 2, 1, Record("icc_camera_to_tone_matrix", unit)));

        Assert.Equal(1.231729f, frame.Facts.Color.RgbCam[5]);
    }

    [Fact]
    public void The_matrix_of_the_table_counts_before_the_file_s()
    {
        using RawFrame frame = Read(
            Tiff(4, 2, 1, Record("ShootObj_back_type", "14"), Record("CaptProf_color_matrix", "1 0 0 0 1 0 0 0 1"))
        );

        Assert.Equal("Aptus 65", frame.Facts.Color.Model);
        Assert.NotEqual(1.231729f, frame.Facts.Color.RgbCam[5]);
    }

    [Theory]
    [InlineData(2116, 80, 55, 30, 2006, 20, 1)]
    [InlineData(3171, 80, 24, 24, 3123, 32, 2)]
    public void The_borders_of_a_Valeo_6_are_covered(int width, int height, int x, int y, int litWidth, int litHeight, int first)
    {
        using RawFrame frame = Read(Tiff(width, height, 1));

        Assert.Equal(new RectI(x, y, litWidth, litHeight), frame.Facts.ActiveArea);
        Assert.Equal(first, frame.Facts.Mosaic!.Colors[0]);
        Assert.Equal("Valeo 6", frame.Facts.Color.Model);
    }

    [Fact]
    public void Several_shots_in_one_file_are_refused_by_name()
    {
        TiffTestFile samples = Tiff(4, 2, 1);
        samples.Chain[0].Remove(277).Short(277, 3);

        foreach (TiffTestFile tiff in (TiffTestFile[])[samples, Tiff(4, 2, 1, Record("CaptProf_number_of_planes", "3"))])
        {
            var refusal = Assert.Throws<UnsupportedFormatException>(() => Read(tiff));
            Assert.Contains("several shots", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(2048, 2048)]
    [InlineData(3144, 2060)]
    public void The_multi_shot_backs_are_refused_by_name(int width, int height)
    {
        var refusal = Assert.Throws<UnsupportedFormatException>(() => Read(Tiff(width, height, 1)));

        Assert.Contains("CatchLight", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_compression_is_refused_by_name()
    {
        var refusal = Assert.Throws<UnsupportedFormatException>(() => Read(Tiff(4, 2, 7)));

        Assert.Contains("compression 7 ", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void More_records_than_a_camera_writes_are_over_the_limit()
    {
        byte[] records = [.. Enumerable.Repeat(Record("CamProf_name", ""), 4097).SelectMany(record => record)];

        Assert.Throws<ImageLimitExceededException>(() => Read(Tiff(4, 2, 1, records)));
    }

    // Each record holds the next one; those too deep are not looked at, and the file is read without them.
    [Fact]
    public void Records_in_records_are_followed_to_a_depth()
    {
        byte[] nested = Record("ShootObj_back_type", "14");
        for (int depth = 0; depth < 2000; depth++)
            nested = Record("camera_profile", nested);

        using RawFrame frame = Read(Tiff(4, 2, 1, nested));

        Assert.Equal("", frame.Facts.Color.Model);
    }

    [Fact]
    public void A_record_longer_than_its_place_ends_with_it()
    {
        byte[] record = Record("ShootObj_back_type", "14");
        record.AsSpan(48, 4).Fill(0xFF);

        using RawFrame frame = Read(Tiff(4, 2, 1, record));

        Assert.Equal("Aptus 65", frame.Facts.Color.Model);
    }

    private static RawFrame Read(TiffTestFile tiff)
    {
        using IByteSource source = ByteSource.FromMemory(tiff.Build());
        return new LeafMosReader().ReadFrame(source, Context());
    }

    private static TiffTestFile Tiff(int width, int height, int compression, params byte[][] records)
    {
        var tiff = new TiffTestFile(little: false);
        byte[] all = [.. records.SelectMany(record => record), 0, 0, 0, 0, 0];
        tiff.Add(tiff.NewDirectory())
            .Long(256, (uint)width)
            .Long(257, (uint)height)
            .Short(258, 16)
            .Short(259, compression)
            .Short(277, 1)
            .Bytes(34310, 2, all)
            .Strip(new byte[width * height * 2]);
        return tiff;
    }

    private static byte[] Record(string name, string text) => Record(name, [.. Encoding.ASCII.GetBytes(text), 0]);

    private static byte[] Record(string name, byte[] value)
    {
        byte[] record = new byte[52 + value.Length];
        "PKTS\0\0\0\u0001"u8.CopyTo(record);
        Encoding.ASCII.GetBytes(name, record.AsSpan(8));
        BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(48), value.Length);
        value.CopyTo(record, 52);
        return record;
    }
}
