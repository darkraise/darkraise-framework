using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// D8's DecodeExtraChannels: every extra channel of a frame as a full-resolution Float32 gray buffer, described as
// ReadInfo describes it and cut to the request's region. Its samples are compared with the references by the area
// theories' runner.
public sealed class JxlExtraChannelTests
{
    private static readonly PixelFormat GrayFloat = new(ColorModel.Gray, SampleType.Float32);

    [Fact]
    public void Depth_and_thermal_come_as_described()
    {
        using var source = Source("synth-depth-thermal");
        var codec = new JpegXlCodec();
        var token = TestContext.Current.CancellationToken;
        var info = codec.ReadInfo(source, DecodeLimits.Default, token);
        var channels = codec.DecodeExtraChannels(source, new DecodeRequest(), token);
        try
        {
            Assert.Equal(info.ExtraChannels, channels.Select(channel => channel.Info));
            Assert.Equal(
                [JpegXlExtraChannelType.Depth, JpegXlExtraChannelType.Thermal],
                channels.Select(channel => channel.Info.Type)
            );
            foreach (var channel in channels)
            {
                Assert.Equal(GrayFloat, channel.Pixels.Format);
                Assert.Equal(info.Width, channel.Pixels.Width);
                Assert.Equal(info.Height, channel.Pixels.Height);
                Assert.Contains(Samples(channel), value => value > 0f);
                Assert.All(Samples(channel), value => Assert.InRange(value, 0f, 1f));
            }
        }
        finally
        {
            Dispose(channels);
        }
    }

    [Fact]
    public void A_region_cuts_every_channel()
    {
        using var source = Source("synth-depth-thermal");
        var codec = new JpegXlCodec();
        var token = TestContext.Current.CancellationToken;
        var whole = codec.DecodeExtraChannels(source, new DecodeRequest(), token);
        var region = new RectI(10, 5, 20, 7);
        var cut = codec.DecodeExtraChannels(source, new DecodeRequest { Region = region }, token);
        try
        {
            Assert.Equal(whole.Count, cut.Count);
            for (int ec = 0; ec < whole.Count; ec++)
            {
                Assert.Equal(region.Width, cut[ec].Pixels.Width);
                Assert.Equal(region.Height, cut[ec].Pixels.Height);
                for (int y = 0; y < region.Height; y++)
                {
                    Assert.Equal(Row(whole[ec], region.Y + y).Slice(region.X, region.Width).ToArray(), Row(cut[ec], y).ToArray());
                }
            }
        }
        finally
        {
            Dispose(whole);
            Dispose(cut);
        }
    }

    [Fact]
    public void An_image_without_extra_channels_gives_none()
    {
        using var source = Source("synth-mc-rgb8");
        var channels = new JpegXlCodec().DecodeExtraChannels(source, new DecodeRequest(), TestContext.Current.CancellationToken);
        Assert.Empty(channels);
    }

    [Fact]
    public void A_frame_past_the_last_is_refused()
    {
        using var source = Source("synth-depth-thermal");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new JpegXlCodec().DecodeExtraChannels(source, new DecodeRequest { Frame = 1 }, TestContext.Current.CancellationToken)
        );
    }

    private static IByteSource Source(string id)
    {
        var (corpus, row) = JxlCorpus.Find(id);
        var file = corpus.Read(row, "input.jxl");
        if (file.Data is null)
            Assert.Skip(file.SkipReason!);
        return ByteSource.FromMemory(file.Data);
    }

    private static ReadOnlySpan<float> Row(JpegXlExtraChannel channel, int y) =>
        MemoryMarshal.Cast<byte, float>(channel.Pixels.GetRow(0, y));

    private static float[] Samples(JpegXlExtraChannel channel) =>
        MemoryMarshal.Cast<byte, float>(channel.Pixels.GetPlane(0).Span).ToArray();

    private static void Dispose(IReadOnlyList<JpegXlExtraChannel> channels)
    {
        foreach (var channel in channels)
            channel.Dispose();
    }
}
