using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Compression;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

// The two decoders of a CR2 on hand-made streams, for what the cameras' cuts do not show.
public class CanonDecoderTests
{
    [Fact]
    public void Slices_follow_each_other_whatever_the_rows_of_the_stream_are()
    {
        // Two rows of six samples, 1 to 12, for a picture of four columns and three rows.
        using RawFrame frame = Decode(Stream([.. Enumerable.Range(1, 12)], 6), new CanonSlices(1, 1, 3), 4, 3);

        Assert.Equal([1, 4, 5, 6], frame.Row(0).ToArray());
        Assert.Equal([2, 7, 8, 9], frame.Row(1).ToArray());
        Assert.Equal([3, 10, 11, 12], frame.Row(2).ToArray());
    }

    [Fact]
    public void A_slice_past_the_right_edge_goes_on_in_the_next_row()
    {
        using RawFrame frame = Decode(Stream([.. Enumerable.Range(1, 12)], 6), new CanonSlices(1, 3, 3), 4, 3);

        Assert.Equal([1, 2, 3, 10], frame.Row(0).ToArray());
        Assert.Equal([11, 12, 6, 0], frame.Row(1).ToArray());
        Assert.Equal([7, 8, 9, 0], frame.Row(2).ToArray());
    }

    [Theory]
    [InlineData(1, 0, 4)]
    [InlineData(1, 2, 0)]
    public void A_slice_without_a_width_is_refused(int count, int width, int lastWidth) =>
        Assert.Throws<MalformedFileException>(() =>
            Decode(Stream([.. Enumerable.Range(1, 12)], 6), new CanonSlices(count, width, lastWidth), 4, 3)
        );

    // dcraw's identify, and the size the maker note states when it has as many samples as the frame.
    [Theory]
    [InlineData(1944, 1296, 1944, 1296, 1944)]
    [InlineData(3344, 2178, 3344, 2178, 3272)]
    [InlineData(3872, 2574, 3872, 2574, 3866)]
    [InlineData(2592, 3888, 3888, 2592, 3888)]
    [InlineData(7200, 3888, 6480, 4320, 6480)]
    [InlineData(5000, 1000, 2500, 2000, 2500)]
    public void A_small_raw_has_the_size_of_its_picture(int across, int down, int width, int height, int litWidth)
    {
        var camera = new CanonCamera { Model = "", Sensor = new CanonSensor(2500, 2000, new RectI(0, 0, 2500, 2000), default) };

        var size = CanonCr2Reader.Stream.SmallRawSize(new JpegFrame(true, across, down, 15, 3), camera);

        Assert.Equal((width, height, litWidth), size);
    }

    [Fact]
    public void Too_few_samples_are_refused() =>
        Assert.Throws<MalformedFileException>(() => Decode(Stream([.. Enumerable.Range(1, 12)], 6), default, 4, 4));

    // The two first samples of a row are the last ones of the row above.
    [Fact]
    public void A_sensor_of_3984_columns_starts_two_samples_late()
    {
        int[] samples = [.. Enumerable.Range(0, 2 * 3984).Select(i => i * 7 % 251 + 1)];
        using RawFrame frame = Decode(Stream(samples, 3984), new CanonSlices(1, 1992, 1992), 3984, 2);

        ushort[] first = frame.Row(0).ToArray();
        ushort[] second = frame.Row(1).ToArray();
        Assert.Equal([samples[2], samples[3]], [first[0], first[1]]);
        Assert.Equal([samples[5975], samples[1992], samples[1993]], [first[3981], first[3982], first[3983]]);
        Assert.Equal((samples[1994], 0, 0), (second[0], second[3982], second[3983]));
    }

    // Four pixels of luma 1000, 1100, 1200, 1300 with chroma of blue 100 and 300, of red -200 and 0; the second pixel gets the
    // mean of both, the last the one before it. Worked out by hand from dcraw's formulas.
    [Theory]
    [InlineData(0x8000_0285u, 0, new int[] { 800, 1081, 1100, 1000, 1112, 1300, 1200, 1143, 1500, 1300, 1243, 1600 })]
    [InlineData(0x8000_0190u, 0, new int[] { 288, 569, 588, 488, 600, 788, 688, 631, 988, 788, 731, 1088 })]
    public void Chroma_is_a_difference_before_the_5D_Mark_II_and_after_the_60D(uint id, int firmware, int[] pixels)
    {
        using RawFrame frame = Small(id, firmware, [1024, 1024, 1024]);

        Assert.Equal(pixels, Array.ConvertAll(frame.Row(0).ToArray(), sample => (int)sample));
    }

    // The first pixel; the offset of the chroma is 8 or 2.
    [Theory]
    [InlineData(0x8000_0250u, 0, 1427, 1728)]
    [InlineData(0x8000_0287u, 0, 1433, 1717)]
    [InlineData(0x8000_0218u, 1_000_006, 1427, 1728)]
    [InlineData(0x8000_0218u, 1_000_007, 1433, 1717)]
    public void Five_cameras_have_a_matrix_whose_offset_changed_with_the_firmware(uint id, int firmware, int green, int blue)
    {
        using RawFrame frame = Small(id, firmware, [1024, 1024, 1024]);

        Assert.Equal([0, green, blue], Array.ConvertAll(frame.Row(0)[..3].ToArray(), sample => (int)sample));
    }

    [Fact]
    public void The_largest_gain_counts_for_every_channel()
    {
        using RawFrame frame = Small(0x8000_0285, 0, [2048, 1024, 512]);

        Assert.Equal([3200, 2162, 1100], Array.ConvertAll(frame.Row(0)[..3].ToArray(), sample => (int)sample));
    }

    [Fact]
    public void Columns_without_a_picture_are_black()
    {
        using RawFrame frame = Small(0x8000_0285, 0, [1024, 1024, 1024], litWidth: 2);

        // The second pixel is the last one now and takes the chroma of the first.
        Assert.Equal(
            [800, 1081, 1100, 900, 1181, 1200, 0, 0, 0, 0, 0, 0],
            Array.ConvertAll(frame.Row(0).ToArray(), sample => (int)sample)
        );
    }

    [Fact]
    public void A_small_raw_without_gains_is_refused_by_its_cameras_name() =>
        Assert.Contains("EOS X", Assert.Throws<UnsupportedFormatException>(() => Small(0, 0, [])).Message);

    private static RawFrame Small(uint id, int firmware, int[] gains, int litWidth = 4)
    {
        byte[] stream = new LosslessJpegStream
        {
            Width = 4,
            Height = 1,
            Precision = 15,
            Components = 3,
            FirstFactors = 0x21,
        }
            .Units(2, 4, 1000 - 16_384, 100, 100, -200, 100, 100, 200, 200)
            .ToArray();
        var camera = new CanonCamera
        {
            Id = id,
            Model = "EOS X",
            Firmware = firmware,
            SmallRawGains = gains,
        };
        RawDecodeContext context = CameraStream.Context();
        using RawFrame facts = CameraStream.Frame(4, 1);
        RawFrame frame = RawFrame.Create(4, 1, 3, false, facts.Facts, DecodeLimits.Default);
        CanonSmallRawDecoder.Decode(CameraStream.Source(stream), 0, stream.Length, default, camera, litWidth, frame, context);
        return frame;
    }

    private static RawFrame Decode(byte[] stream, CanonSlices slices, int width, int height)
    {
        RawFrame frame = CameraStream.Frame(width, height);
        using IByteSource source = CameraStream.Source(stream);
        CanonLosslessDecoder.Decode(source, 0, stream.Length, slices, frame, CameraStream.Context());
        return frame;
    }

    private static byte[] Stream(int[] samples, int width)
    {
        const int Middle = 1 << 11;
        var stream = new LosslessJpegStream
        {
            Width = width,
            Height = samples.Length / width,
            Precision = 12,
        };
        for (int i = 0; i < samples.Length; i++)
        {
            int before =
                i == 0 ? Middle
                : i % width == 0 ? samples[i - width]
                : samples[i - 1];
            stream.Difference(0, samples[i] - before);
        }

        return stream.ToArray();
    }
}
