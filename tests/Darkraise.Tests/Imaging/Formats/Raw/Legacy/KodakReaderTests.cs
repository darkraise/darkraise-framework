using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Legacy;

public class KodakReaderTests
{
    private const int Width = 32;
    private const int Height = 4;
    private const int Kodak65000 = 65000;
    private const int Mosaic = 32803;

    [Theory]
    [InlineData(Kodak65000, 2, "RGB or YCbCr")]
    [InlineData(Kodak65000, 6, "RGB or YCbCr")]
    [InlineData(262, Mosaic, "262")]
    [InlineData(1, Mosaic, "compression 1 ")]
    public void A_form_that_is_not_read_is_refused_by_name(int compression, int photometric, string named)
    {
        byte[] file = Dcs("DCS720C", compression, photometric);

        var refusal = Assert.Throws<UnsupportedFormatException>(() => Read(file));

        Assert.Contains(named, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sensor_of_cyan_magenta_and_yellow_is_refused_by_name()
    {
        byte[] file = Dcs("DCS620X", Kodak65000, Mosaic);

        var refusal = Assert.Throws<UnsupportedFormatException>(() => Read(file));

        Assert.Contains("DCS620X", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DCS760M", 0)]
    [InlineData("DCS660M", 214)]
    public void A_monochrome_camera_has_no_mosaic(string model, double black)
    {
        using RawFrame frame = Read(Dcs(model, Kodak65000, Mosaic));

        Assert.Null(frame.Facts.Mosaic);
        Assert.Equal([black], frame.Facts.Levels.Black);
    }

    [Fact]
    public void A_file_without_a_pattern_starts_with_green_and_red()
    {
        using RawFrame frame = Read(Dcs("DCS760C", Kodak65000, Mosaic));

        Assert.Equal([1, 0, 2, 1], frame.Facts.Mosaic!.Colors);
    }

    [Fact]
    public void The_last_value_of_a_short_table_counts_for_the_rest_and_is_the_white_level()
    {
        using RawFrame frame = Read(Dcs("DCS760C", Kodak65000, Mosaic, own => own.Short(2317, 7, 900)));

        Assert.Equal([900], frame.Facts.Levels.White);
        Assert.Equal(7, frame.Row(0)[0]);
    }

    [Fact]
    public void The_gains_set_in_software_count_before_the_camera_s()
    {
        byte[] settings = new byte[72];
        Hex("0400 0800 0200").CopyTo(settings, 40);

        Assert.Equal([2, 1, 4, 0], Gains(own => own.Short(1020, 0).Bytes(1021, 1, settings).Short(2120, 100, 100, 100)));
    }

    [Fact]
    public void The_gains_of_a_light_follow_from_the_sensor_s_answers_to_it()
    {
        float[] gains = Gains(own => own.Short(1020, 3).Short(2123, 2000, 1000, 250));

        Assert.Equal([0.5f, 4], [gains[0] / gains[1], gains[2] / gains[1]]);
    }

    // 1,024, 24 + 10 * 50 and 50 * 50 at 5,000 K, times 1, 2 and 4.
    [Fact]
    public void The_gains_of_a_temperature_are_a_polynomial_of_it()
    {
        float[] gains = Gains(own =>
            own.Short(1020, 1).Short(2118, 5000).Short(2131, 1, 2, 4).Short(2141, 1024, 0, 0, 0, 24, 10, 0, 0, 0, 0, 1, 0)
        );

        Assert.Equal([2, 1.9541985f, 0.2048f, 0], gains);
    }

    [Theory]
    [InlineData(1, 64040)]
    [InlineData(6, 64042)]
    public void An_EasyShare_file_names_its_light_by_a_number(byte light, ushort tag)
    {
        Assert.Equal([9, 4, 5, 0], Gains(own => own.Bytes(64013, 1, [light]).Long(tag, 9, 4, 5)));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(200)]
    public void A_light_without_gains_leaves_them_out(byte light)
    {
        Assert.Equal([0, 0, 0, 0], Gains(own => own.Bytes(64013, 1, [light]).Long(64037, 9, 4, 5)));
    }

    // The P-series states where its samples are in two parts; the later cameras have them at one of two places.
    [Theory]
    [InlineData("P712", 3000, 72, 3072)]
    [InlineData("EasyShare Z990", 3000, 72, 0x15000)]
    [InlineData("EASYSHARE Z1015", 0x15000, 0, 0x17000)]
    public void The_samples_of_an_EasyShare_file_start_where_the_reference_finds_them(string model, int first, int more, int at)
    {
        uint[] places = new uint[13];
        (places[4], places[12]) = ((uint)first, (uint)more);
        var tiff = new TiffTestFile();
        TiffTestDirectory sensor = tiff.NewDirectory().Short(259, 1).Long(64772, places).Bytes(64777, 1, [2, 1, 1, 0]);
        tiff.Add(tiff.NewDirectory())
            .Ascii(271, "EASTMAN KODAK COMPANY")
            .Ascii(272, $"KODAK {model} ZOOM DIGITAL CAMERA")
            .Pointer(330, sensor)
            .Pointer(65024, tiff.NewDirectory().Short(64019, Width).Short(64020, Height - 1));
        byte[] file = tiff.Build();
        Array.Resize(ref file, at + Width * 3 / 2 * Height);
        Hex("123456").CopyTo(file, at);

        using RawFrame frame = Read(file);

        Assert.Equal((Width, Height), (frame.Width, frame.Height));
        Assert.Equal([0x123, 0x456, 0], frame.Row(0)[..3].ToArray());
        Assert.Equal([2, 1, 1, 0], frame.Facts.Mosaic!.Colors);
    }

    [Fact]
    public void An_EasyShare_file_without_its_own_directory_is_damaged()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.NewDirectory())
            .Ascii(271, "EASTMAN KODAK COMPANY")
            .Pointer(330, tiff.NewDirectory().Long(64772, new uint[13]));

        Assert.Throws<MalformedFileException>(() => Read(tiff.Build()));
    }

    private static float[] Gains(Action<TiffTestDirectory> change)
    {
        using IByteSource source = ByteSource.FromMemory(Dcs("DCS760C", Kodak65000, Mosaic, change));
        return new KodakReader().ReadColor(source, Context()).CamMul;
    }

    private static RawFrame Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new KodakReader().ReadFrame(source, Context());
    }

    // Lengths of 0: every sample is 0.
    private static byte[] Dcs(string model, int compression, int photometric, Action<TiffTestDirectory>? change = null)
    {
        var tiff = new TiffTestFile(little: false);
        TiffTestDirectory own = tiff.NewDirectory().Short(1002, 0);
        change?.Invoke(own);
        tiff.Add(tiff.NewDirectory())
            .Long(256, Width)
            .Long(257, Height)
            .Short(258, 12)
            .Short(259, compression)
            .Short(262, photometric)
            .Short(277, 1)
            .Ascii(271, "Kodak")
            .Ascii(272, model)
            .Pointer(33424, own)
            .Strip(new byte[Width / 2 * Height]);
        return tiff.Build();
    }
}
