using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.Encoders;
using Darkraise.Video.H264;
using Darkraise.Video.Hevc;

namespace Darkraise.Tests.Video.Encoders;

public sealed class ColorAndKeyTests
{
    // The packets of VP9 have no room for primaries and curves.
    [Theory]
    [InlineData(MediaFormat.Mp4)]
    [InlineData(MediaFormat.Matroska)]
    public void A_file_tells_the_colours_that_packets_do_not(MediaFormat format)
    {
        var color = new CicpColour(9, 16, 9, false);
        var options = new Vp9EncoderOptions
        {
            Effort = VideoEncodeEffort.Fast,
            BitDepth = 10,
            Color = color,
        };
        List<MediaPacket> packets = EncodedVideo.Encode(options, 32, 32, 3, out MediaTrack track, 10);
        using var file = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(file, format))
        {
            writer.AddTrack(track);
            foreach (MediaPacket packet in packets)
                writer.Write(packet);
            writer.Finish();
        }

        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(file.ToArray()));
        Assert.True(reader.TryRead(out VideoFrame? frame));
        using (frame)
            Assert.Equal(color, frame.Color);
    }

    // Pictures do not always begin at the multiples exactly, and one before must not become a key too.
    [Theory]
    [InlineData(24_000 / 1_001.0)]
    [InlineData(30_000 / 1_001.0)]
    public void There_is_one_key_for_each_time_that_is_asked_for(double rate)
    {
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(
            new Vp9EncoderOptions
            {
                Effort = VideoEncodeEffort.Fast,
                KeyEvery = TimeSpan.FromSeconds(2),
                KeyInterval = TimeSpan.FromSeconds(2),
            },
            64,
            64
        );
        for (int i = 0; i < 200; i++)
        {
            using VideoFrame frame = MovingPictures.MakeFrame(64, 64, i, rate);
            encoder.Write(frame);
        }

        encoder.Finish();

        double[] keys =
        [
            .. EncodedVideo.Take(encoder).Where(packet => packet.IsKey).Select(packet => Math.Round(packet.Time * rate / 90_000)),
        ];
        double[] wanted =
        [
            .. Enumerable.Range(0, 5).Select(i => Math.Ceiling(2 * i * rate - 0.05)).Where(number => number < 200),
        ];
        Assert.Equal(wanted, keys);
    }

    // A container can say anything, and the pictures can be shown all the same.
    [Theory]
    [InlineData(1000, 70_000, 2, 2)]
    [InlineData(9, 16, 9, 16)]
    public void Numbers_that_cannot_be_are_not_known(int primaries, int transfer, int known, int curve)
    {
        MediaColor? color = MediaColor.Of(primaries, transfer, 1, false);

        Assert.Equal(new MediaColor(known, curve, 1, false), color);
        Assert.Null(MediaColor.Of(-1, 256, long.MaxValue, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MediaColor(256, 1, 1, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => color! with { Matrix = -1 });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(14)]
    public void Pictures_are_shown_when_the_container_names_a_mixture_that_nobody_can_undo(int matrix)
    {
        List<MediaPacket> packets = EncodedVideo.Encode(
            new Av1EncoderOptions { Effort = VideoEncodeEffort.Fast },
            32,
            32,
            1,
            out MediaTrack track
        );
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(
            track with
            {
                Codec = track.Codec,
                Color = new MediaColor(1, 1, matrix, false),
            }
        )!;
        Assert.True(decoder.TryDecode(packets[0]));
        decoder.Finish();
        Assert.True(decoder.TryTake(out VideoFrame? frame));
        using (frame)
        using (frame.ToPixels())
            Assert.NotEqual(matrix, frame.Color?.Matrix);
    }

    // Videos of several sizes can then be cut at the same places, wherever their scenes begin.
    [Theory]
    [InlineData(nameof(Vp9EncoderOptions))]
    [InlineData(nameof(Av1EncoderOptions))]
    [InlineData(nameof(H264EncoderOptions))]
    [InlineData(nameof(HevcEncoderOptions))]
    public void Decoding_can_begin_at_the_multiples_of_a_time(string codec)
    {
        const double Rate = 24_000 / 1_001.0;
        VideoEncoderOptions options = codec switch
        {
            nameof(Vp9EncoderOptions) => new Vp9EncoderOptions(),
            nameof(Av1EncoderOptions) => new Av1EncoderOptions(),
            nameof(H264EncoderOptions) => new H264EncoderOptions(),
            _ => new HevcEncoderOptions(),
        };
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(
            options with
            {
                Effort = VideoEncodeEffort.Fast,
                KeyEvery = TimeSpan.FromSeconds(1),
                KeyInterval = TimeSpan.FromSeconds(9),
            },
            32,
            32
        );
        for (int i = 0; i < 80; i++)
        {
            using VideoFrame frame = MovingPictures.MakeFrame(32, 32, i, Rate, scene: i < 37 ? 0 : 1);
            encoder.Write(frame);
        }

        encoder.Finish();
        double[] keys =
        [
            .. EncodedVideo.Take(encoder).Where(packet => packet.IsKey).Select(packet => Math.Round(packet.Time * Rate / 90_000)),
        ];
        // The first pictures at 1, 2 and 3 seconds or behind them are numbers 24, 48 and 72.
        Assert.Superset(new HashSet<double> { 0, 24, 48, 72 }, keys.ToHashSet());
        Assert.InRange(keys.Length, 4, 5);
    }
}
