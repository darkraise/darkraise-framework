using Darkraise.Transcoding;

namespace Darkraise.Tests.Transcoding;

public sealed class ChannelMixTests
{
    // The arrangement 4 of AAC has the voices in the middle.
    [Fact]
    public void The_centre_of_four_channels_goes_to_both_sides()
    {
        float[] voice = [0, 0, 1, 0],
            target = new float[2];

        ChannelMix.Mix(voice, ChannelMix.SidesOf(4, isCross: true), target, 2);

        Assert.True(target[0] > 0.3f);
        Assert.Equal(target[0], target[1]);
    }

    [Fact]
    public void Every_layout_has_its_channels_and_nothing_becomes_too_loud()
    {
        for (int channels = 1; channels <= 10; channels++)
        {
            Assert.Equal(channels, ChannelMix.SidesOf(channels).Length);
            float[] loud = [.. Enumerable.Repeat(1f, channels)],
                stereo = new float[2],
                mono = new float[1];
            ChannelMix.Mix(loud, ChannelMix.SidesOf(channels), stereo, 2);
            ChannelMix.Mix(loud, ChannelMix.SidesOf(channels), mono, 1);
            Assert.All([.. stereo, .. mono], sample => Assert.InRange(sample, 0.75f, 1.00001f));
        }
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(2, 0.7071, 0.7071)]
    [InlineData(3, 0, 0)]
    [InlineData(4, 0.7071, 0)]
    [InlineData(5, 0, 0.7071)]
    public void Each_channel_of_six_goes_to_its_side(int channel, double left, double right)
    {
        const double Most = 1 + 0.7071 + 0.7071;
        float[] frames = new float[12];
        frames[6 + channel] = 1;
        float[] target = new float[4];

        ChannelMix.Mix(frames, ChannelMix.SidesOf(6), target, 2);

        Assert.Equal([0, 0], target[..2]);
        Assert.Equal(left / Most, target[2], 4);
        Assert.Equal(right / Most, target[3], 4);
    }
}
