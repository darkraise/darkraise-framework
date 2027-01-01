using Darkraise.Audio;
using Darkraise.Audio.Opus;
using Darkraise.Imaging;
using Darkraise.Media;

namespace Darkraise.Tests.Audio;

public sealed class OpusTests
{
    // One frame of 20 ms: all of CELT, with one channel or two.
    private const byte Mono = 31 << 3,
        Stereo = Mono | 4;

    [Fact]
    public void Frames_are_found_in_every_kind_of_packet()
    {
        byte[] frame = [.. Enumerable.Range(1, 300).Select(i => (byte)i)];

        Assert.Equal([(1, 5)], Find([Mono, .. frame[..5]]));
        Assert.Equal([(1, 3), (4, 3)], Find([Mono | 1, .. frame[..6]]));
        Assert.Equal([(2, 2), (4, 5)], Find([Mono | 2, 2, .. frame[..7]]));
        // From 252 on, a length has a second byte, each of which counts four.
        Assert.Equal([(3, 254), (257, 6)], Find([Mono | 2, 254, 0, .. frame[..260]]));
        // Three frames as long as each other.
        Assert.Equal([(2, 2), (4, 2), (6, 2)], Find([Mono | 3, 3, .. frame[..6]]));
        // Three with their lengths, and four bytes of padding.
        Assert.Equal([(5, 1), (6, 0), (6, 3)], Find([Mono | 3, 0xC3, 4, 1, 0, .. frame[..4], 0, 0, 0, 0]));
        Assert.Equal([(1, 0)], Find([Mono]));
    }

    [Theory]
    [InlineData(16_909_318)]
    [InlineData(16_909_320)]
    public void Padding_that_is_too_large_for_a_number_is_refused(int count)
    {
        byte[] packet = [Mono | 3, 0x41, .. new byte[count], 0, .. new byte[200]];
        packet.AsSpan(2, count).Fill(byte.MaxValue);

        Assert.False(OpusPacket.TryRead(packet, false, new (int, int)[48], out _, out _));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { Mono | 1, 1, 2, 3 })]
    [InlineData(new byte[] { Mono | 2, 9, 1, 2 })]
    [InlineData(new byte[] { Mono | 3 })]
    [InlineData(new byte[] { Mono | 3, 0 })]
    [InlineData(new byte[] { Mono | 3, 7, 0, 0, 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { Mono | 3, 0x42, 9, 0 })]
    public void Damaged_packets_are_refused(byte[] packet)
    {
        Assert.Null(Find(packet));
        Assert.False(Create(1).TryDecode(packet, out ReadOnlySpan<float> samples));
        Assert.True(samples.IsEmpty);
    }

    [Fact]
    public void The_gain_of_the_head_is_applied()
    {
        byte[] packet = Noise(1, Mono);

        float[] plain = Decode(Create(1), packet),
            louder = Decode(Create(1, gain: 1541), packet);

        // 1541 parts of 256 to the decibel are 6.02 dB.
        Assert.Contains(plain, sample => Math.Abs(sample) > 0.001);
        Assert.Equal(960, plain.Length);
        for (int i = 0; i < plain.Length; i++)
            Assert.Equal(2 * plain[i], louder[i], 0.001 * Math.Abs(plain[i]) + 1e-9);
    }

    [Fact]
    public void Streams_go_to_the_channels_that_the_head_names()
    {
        byte[] pair = Noise(1, Stereo),
            single = Noise(2, Mono);
        float[] both = Decode(Create(2), pair),
            one = Decode(Create(1), single);
        // Two streams, of which the first has two channels: its right one, silence, the other stream, and its left one.
        AudioPacketDecoder decoder = Create(4, family: 255, map: [2, 1, 1, 255, 2, 0]);

        float[] all = Decode(decoder, [pair[0], (byte)(pair.Length - 1), .. pair[1..], .. single]);

        Assert.Equal(960 * 4, all.Length);
        for (int i = 0; i < 960; i++)
            Assert.Equal([both[2 * i + 1], 0, one[i], both[2 * i]], all[(4 * i)..(4 * i + 4)]);
    }

    [Fact]
    public void Six_channels_come_in_the_order_of_wave_files()
    {
        // The streams: left and right, back left and right, centre, low.
        byte[][] packets = [Noise(1, Stereo), Noise(2, Stereo), Noise(3, Mono), Noise(4, Mono)];
        float[][] alone = [.. packets.Select((packet, i) => Decode(Create(i < 2 ? 2 : 1), packet))];
        byte[] joined =
        [
            .. packets[..3].SelectMany(packet => (byte[])[packet[0], (byte)(packet.Length - 1), .. packet[1..]]),
            .. packets[3],
        ];

        float[] all = Decode(Create(6, family: 1, map: [4, 2, 0, 4, 1, 2, 3, 5]), joined);

        for (int i = 0; i < 960; i++)
            Assert.Equal(
                [alone[0][2 * i], alone[0][2 * i + 1], alone[2][i], alone[3][i], alone[1][2 * i], alone[1][2 * i + 1]],
                all[(6 * i)..(6 * i + 6)]
            );
    }

    [Fact]
    public void Heads_that_make_no_sense_are_refused()
    {
        Assert.Throws<MalformedFileException>(() => Create(3));
        Assert.Throws<MalformedFileException>(() => Create(3, family: 1, map: [1, 1, 0, 1]));
        Assert.Throws<MalformedFileException>(() => Create(3, family: 1, map: [1, 1, 0, 1, 2]));
        Assert.Throws<MalformedFileException>(() => Create(2, family: 1, map: [0, 0, 0, 1]));
        Assert.Throws<UnsupportedFormatException>(() => Create(3, family: 7, map: [2, 1, 0, 1, 2]));
        Assert.Throws<AudioLimitExceededException>(() =>
            AudioPacketDecoder.TryCreate(
                Track(2, 0, 0, []),
                new AudioDecodeOptions { Limits = new AudioLimits { MaxChannels = 1 } }
            )
        );
    }

    private static List<(int Start, int Length)>? Find(byte[] packet)
    {
        var frames = new (int, int)[OpusPacket.MostFrames];
        return OpusPacket.TryRead(packet, false, frames, out int count, out _) ? [.. frames[..count]] : null;
    }

    // Any bytes are a frame of CELT.
    private static byte[] Noise(int seed, byte kind)
    {
        byte[] packet = new byte[200];
        new Random(seed).NextBytes(packet);
        packet[0] = kind;
        // Not silence, which the first bits may say.
        packet[1] = 0x10;
        return packet;
    }

    private static float[] Decode(AudioPacketDecoder decoder, byte[] packet)
    {
        Assert.True(decoder.TryDecode(packet, out ReadOnlySpan<float> samples));
        return samples.ToArray();
    }

    private static AudioPacketDecoder Create(int channels, int gain = 0, int family = 0, byte[]? map = null) =>
        AudioPacketDecoder.TryCreate(Track(channels, gain, family, map ?? []))!;

    private static MediaTrack Track(int channels, int gain, int family, byte[] map) =>
        new()
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Opus,
            TimeBase = MediaTimeBase.PerSecond(48000),
            Channels = channels,
            SampleRate = 48000,
            CodecData = (byte[])
                [.. "OpusHead"u8, 1, (byte)channels, 0, 0, 0x80, 0xBB, 0, 0, (byte)gain, (byte)(gain >> 8), (byte)family, .. map],
        };
}
