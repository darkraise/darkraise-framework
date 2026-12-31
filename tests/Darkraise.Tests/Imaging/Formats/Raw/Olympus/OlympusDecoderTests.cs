using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Olympus;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Olympus;

public class OlympusDecoderTests
{
    // Seven bytes nobody reads, then a sample: sign and two bits, zeros up to a one, and low bits, four at a row's start.
    //   (0,0): 0 01 | 1 | 0101        5 -> 5 * 4 + 1 = 21; the mean becomes 15 >> 5 = 0
    //   (0,1): 1 10 | 01 | 0011       1 * 16 + 3 = 19 -> ~19 = -20 -> -80 + 2 = -78; the mean -60 >> 5 = -2, the run ends
    //   (0,2): 0 00 | 1 | 0000        0 -> 21; still four bits, for the run is 1
    //   (0,3): 0 11 | 1 | 0010        2 and the mean of -2 -> 0 -> -78 + 3 = -75; 19 has five bits, less two, so still four
    [Fact]
    public void A_sample_is_its_prediction_and_a_coded_difference()
    {
        string bits = "0 01 1 0101" + "1 10 01 0011" + "0 00 1 0000" + "0 11 1 0010";
        using IByteSource source = Source([1, .. new byte[7], .. Pack(bits)]);
        using RawFrame frame = Frame(4, 1);

        OlympusDecoder.Decode(source, new RawStream(1, 100, 12), frame, Context());

        Assert.Equal([21, 65536 - 78, 21, 65536 - 75], frame.Row(0).ToArray());
    }

    // Twelve zeros: fifteen bits less the low ones follow, and one that is dropped.
    [Fact]
    public void A_large_difference_is_written_out()
    {
        string bits = "0 00 000000000000 00000010001 1 0110" + "0 00 1 0000";
        using IByteSource source = Source([.. new byte[7], .. Pack(bits)]);
        using RawFrame frame = Frame(2, 1);

        OlympusDecoder.Decode(source, new RawStream(0, 100, 12), frame, Context());

        Assert.Equal([(17 * 16 + 6) * 4, 0], frame.Row(0).ToArray());
    }

    [Fact]
    public void A_short_stream_is_refused()
    {
        using IByteSource source = Source(new byte[64]);
        using RawFrame frame = Frame(64, 64);

        Assert.Throws<MalformedFileException>(() => OlympusDecoder.Decode(source, new RawStream(0, 64, 12), frame, Context()));
    }

    private static byte[] Pack(string bits)
    {
        string plain = string.Concat(bits.Where(char.IsAsciiDigit));
        plain = plain.PadRight((plain.Length + 7) / 8 * 8, '0');
        return [.. Enumerable.Range(0, plain.Length / 8).Select(i => Convert.ToByte(plain.Substring(i * 8, 8), 2))];
    }
}
