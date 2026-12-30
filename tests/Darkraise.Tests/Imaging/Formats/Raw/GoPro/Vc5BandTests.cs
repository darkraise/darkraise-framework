using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.GoPro;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.GoPro;

// Bands written bit by bit with the codes of the origin's table17.inc; a sign bit follows each magnitude.
public class Vc5BandTests
{
    private const string One = "10";
    private const string Two = "111";
    private const string Run12 = "1101001";
    private const string Run20 = "11010001";
    private const string End = "11000100010100101110100011";

    [Theory]
    [InlineData(1, 0x0, 0)]
    [InlineData(2, 0x2, 1)]
    [InlineData(7, 0x6B, 7)]
    [InlineData(8, 0xD1, -20)]
    [InlineData(9, 0x18A, -32)]
    [InlineData(10, 0x343, -60)]
    [InlineData(11, 0x685, -100)]
    [InlineData(13, 0x188B, 30)]
    [InlineData(13, 0x18BF, -180)]
    [InlineData(13, 0x1BA5, -320)]
    [InlineData(15, 0x6E87, 46)]
    [InlineData(15, 0x6228, 41)]
    [InlineData(16, 0xC453, 48)]
    [InlineData(17, 0x1AA95, 57)]
    [InlineData(21, 0x1BA12E, 90)]
    [InlineData(24, 0xC452B8, 108)]
    [InlineData(25, 0x188A573, 238)]
    [InlineData(25, 0x188A5D0, 255)]
    [InlineData(26, 0x3114BA2, 116)]
    [InlineData(26, 0x3114BA3, Vc5Codebook.End)]
    public void A_code_gives_its_symbol_and_takes_its_own_bits(int length, int code, int symbol)
    {
        string bits = Convert.ToString(code, 2).PadLeft(length, '0') + One;
        using var reader = new RawBitReader(Source(Bytes(bits)), 0, 8, RawBitOrder.Bytes, false, Context());

        Assert.Equal(symbol, Vc5Codebook.Instance.Next(reader));
        Assert.Equal(1, Vc5Codebook.Instance.Next(reader));
    }

    [Fact]
    public void A_run_of_zeros_goes_on_in_the_next_rows() =>
        Assert.Equal(
            [
                [3, 0, 0, 0, 0],
                [0, 0, 0, 0, 0],
                [0, 0, 0, -6, 0],
            ],
            Highpass(One + "0" + Run12 + Two + "1" + "0" + End, 5, 3, quantization: 3)
        );

    // The encoder's curve takes 0-1023 to 0-255: 100 stands for 146 and 255 for 1023.
    [Theory]
    [InlineData(22, 0x37437D, 1, 146)]
    [InlineData(22, 0x37437D, 24, 3504)]
    [InlineData(25, 0x188A5D0, 1, 1023)]
    public void A_magnitude_is_expanded_then_quantized(int length, int code, int quantization, int expected)
    {
        string bits = Convert.ToString(code, 2).PadLeft(length, '0');

        Assert.Equal(
            [
                [(short)expected, (short)-expected],
            ],
            Highpass(bits + "0" + bits + "1" + End, 2, 1, quantization)
        );
    }

    [Theory]
    [InlineData(Run20 + End)] // more zeros than the band has left
    [InlineData(One + "0" + End)] // an end too early
    [InlineData(Run12 + "000" + One + "0" + End)] // no end after the last one
    public void A_band_of_another_size_than_its_coefficients_is_refused(string bits) =>
        Assert.Throws<MalformedFileException>(() => Highpass(bits, 5, 3, quantization: 1));

    [Theory]
    [InlineData(12, "0010 02FF F800 0000", new short[] { 1, 2, 4095, 2048 })]
    [InlineData(16, "0001 7FFF 8000 FFFF", new short[] { 1, 32767, -32768, -1 })]
    public void Lowpass_coefficients_have_the_stated_bits(int precision, string stream, short[] expected)
    {
        byte[] bytes = Hex(stream);
        using var band = new Vc5Lowpass(Source(bytes), new Vc5Subband(0, bytes.Length, 0, precision), Context());
        short[] row = new short[4];

        band.Read(row);

        Assert.Equal(expected, row);
    }

    // The reference's DecoderLogCurve at 0, 1000, 2048, 3268 and 4095 is 0, 1271, 5638, 24866 and 65535.
    [Fact]
    public void Components_become_samples_of_the_curves_highest_bits()
    {
        ushort[] green = [0, 1000, 2048, 3268, 4095];
        ushort[] none = [2048, 2048, 2048, 2048, 2048];
        ushort[] upper = new ushort[10];
        ushort[] lower = new ushort[10];

        new Vc5Samples(isRedFirst: true, 14).Convert(green, none, none, none, upper, lower);

        Assert.Equal([0, 0, 317, 317, 1409, 1409, 6216, 6216, 16383, 16383], upper);
        Assert.Equal(upper, lower);
    }

    // The mean of the greens is 2048; red lies 2 * 500 above it, blue 2 * 600 below it, and the greens 610 on either side. The
    // curve gives 1197 for red, 60 for blue and 750 and 155 for the greens.
    [Theory]
    [InlineData(true, new ushort[] { 1197, 750 }, new ushort[] { 155, 60 })]
    [InlineData(false, new ushort[] { 750, 60 }, new ushort[] { 1197, 155 })]
    public void Each_component_reaches_its_places_of_the_pattern(bool isRedFirst, ushort[] top, ushort[] bottom)
    {
        ushort[] upper = new ushort[2];
        ushort[] lower = new ushort[2];

        new Vc5Samples(isRedFirst, 12).Convert([2048], [2548], [1448], [2658], upper, lower);

        Assert.Equal(top, upper);
        Assert.Equal(bottom, lower);
    }

    private static short[][] Highpass(string bits, int width, int height, int quantization)
    {
        byte[] bytes = Bytes(bits);
        using var band = new Vc5Highpass(
            Source(bytes),
            new Vc5Subband(0, bytes.Length, quantization, 0),
            width * height,
            Context()
        );
        short[][] rows = new short[height][];
        for (int y = 0; y < height; y++)
            band.Read(rows[y] = new short[width]);
        return rows;
    }

    private static byte[] Bytes(string bits)
    {
        byte[] bytes = new byte[(bits.Length + 31) / 32 * 4 + 4];
        for (int i = 0; i < bits.Length; i++)
            bytes[i / 8] |= (byte)((bits[i] - '0') << (7 - i % 8));
        return bytes;
    }
}
