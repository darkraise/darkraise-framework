using Darkraise.Audio;
using Darkraise.Audio.Aac;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Tests.Media;
using static Darkraise.Tests.Audio.AudioTestFiles;

namespace Darkraise.Tests.Audio;

public sealed class AacDecoderTests
{
    private const int Length = 1024;

    [Fact]
    public void A_line_of_the_spectrum_is_a_wave_under_the_window()
    {
        const int Gain = 160;
        AudioPacketDecoder decoder = AacAudio.CreatePacketDecoder(Track());
        var heard = new List<float>();
        for (int i = 0; i < 2; i++)
        {
            Assert.True(decoder.TryDecode(Packet(i == 0 ? Gain : null), out ReadOnlySpan<float> samples));
            heard.AddRange(samples);
        }

        // ISO/IEC 14496-3, 4.6.11.3.1: the transform of one line, and the sine window.
        const int Whole = 2 * Length;
        double size = Math.Pow(2, (Gain - 100) / 4.0) * 2 / Whole / 32768;
        for (int n = 0; n < Whole; n++)
        {
            double wave = Math.Cos(2 * Math.PI / Whole * (n + (Length + 1) / 2.0) * 0.5),
                expected = size * wave * Math.Sin(Math.PI / Whole * (n + 0.5));
            Assert.InRange(heard[n], expected - 1e-6, expected + 1e-6);
        }
    }

    [Fact]
    public void AAC_is_heard_only_where_a_host_asks_for_it()
    {
        byte[] file = File(40);
        AudioDecoderRegistry plain = AudioDecoderRegistry.CreateDefault(),
            whole = plain.WithAac();

        Assert.Throws<UnsupportedFormatException>(() => plain.Open(ByteSource.FromMemory(file), ".aac"));
        Assert.Null(AudioPacketDecoder.TryCreate(Track()));
        using AudioStream stream = whole.Open(ByteSource.FromMemory(file), null);
        Assert.Equal(("AAC", 1, 8000), (stream.Info.Codec, stream.Info.Channels, stream.Info.SampleRate));
        Assert.Contains(whole.Decoders, decoder => decoder.Format.Extensions.Contains(".aac"));
        Assert.DoesNotContain(plain.Decoders, decoder => decoder.Format.Extensions.Contains(".aac"));
        Assert.Equal(plain.Decoders.Count, whole.Decoders.Count);
        Assert.Single(new AudioDecoderRegistry([]).WithAac().Decoders);
    }

    [Theory]
    [InlineData(MediaFormat.Mp4)]
    [InlineData(MediaFormat.Matroska)]
    [InlineData(MediaFormat.MpegTs)]
    public void AAC_sounds_the_same_in_every_container_and_after_a_seek(MediaFormat format)
    {
        byte[] file = File(40);
        float[] expected = ReadAll(Open(file));
        using var output = new MemoryStream();
        using (MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file)))
        using (MediaWriter writer = MediaWriter.Create(output, format))
        {
            writer.CopyFrom(reader);
            writer.Finish();
        }

        using AudioStream stream = Open(output.ToArray(), format == MediaFormat.MpegTs ? ".ts" : null);

        Assert.Equal(40 * Length, expected.Length);
        Assert.Contains(expected, sample => sample > 0.001f);
        Assert.Equal(expected, ReadAll(stream));
        foreach (int frame in (int[])[20_000, 1, 1023, 1024, 40_000, 0])
        {
            stream.Seek(frame);
            Assert.Equal(expected[frame..], ReadAll(stream));
        }
    }

    [Fact]
    public void Parts_that_only_fill_a_packet_are_no_high_frequencies()
    {
        using AudioStream stream = Open(File(12, isFilled: true));

        Assert.Equal((8000, 12L * Length), (stream.Info.SampleRate, stream.Info.FrameCount));
        Assert.Equal(ReadAll(Open(File(12))), ReadAll(stream));
    }

    [Fact]
    public void Sound_that_begins_after_the_pictures_is_heard_late()
    {
        const int Late = 4000;
        SampleTrack video = SampleTracks.Create(MediaCodecs.Vp8);
        using var output = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(output, MediaFormat.Matroska))
        {
            writer.AddTrack(video.Track);
            writer.AddTrack(Track());
            foreach (
                MediaPacket packet in video
                    .Packets.Concat(
                        Enumerable
                            .Range(0, 14)
                            .Select(i => new MediaPacket(1, Late + i * Length, Late + i * Length, Length, true, Packet(188)))
                    )
                    .OrderBy(packet => (packet.Track == 0 ? video.Track : Track()).TimeBase.ToTimeSpan(packet.DecodeTime))
            )
                writer.Write(packet);
            writer.Finish();
        }

        float[] samples = ReadAll(Open(output.ToArray()));

        Assert.InRange(Array.FindIndex(samples, sample => sample != 0), Late - 8, Late + 8);
        Assert.InRange(samples.Length, Late + 14 * Length - 8, Late + 14 * Length + 8);
    }

    [Fact]
    public void Damaged_packets_do_no_harm()
    {
        var random = new Random(2026);
        AudioPacketDecoder mono = AacAudio.CreatePacketDecoder(Track()),
            high = AacAudio.CreatePacketDecoder(Track() with { SampleRate = 16000, Channels = 2 });
        byte[] whole = Packet(150);
        for (int i = 0; i < 20_000; i++)
        {
            byte[] packet = i % 2 == 0 ? [.. whole] : new byte[random.Next(1, 200)];
            if (i % 2 == 0)
                packet[random.Next(packet.Length)] = (byte)random.Next(256);
            else
                random.NextBytes(packet);
            // Half of them begin as a channel does.
            if (i % 4 == 1)
                packet[0] &= 0x1F;
            foreach (AudioPacketDecoder decoder in (AudioPacketDecoder[])[mono, high])
            {
                if (decoder.TryDecode(packet, out ReadOnlySpan<float> samples))
                    Assert.True(!samples.ContainsAnyExceptInRange(float.MinValue, float.MaxValue), $"packet {i} is not finite");
                else
                    Assert.True(samples.IsEmpty);
            }
        }

        Assert.False(mono.TryDecode([], out _));
    }

    [Fact]
    public void What_is_not_supported_is_refused()
    {
        // The main profile, 960 samples a packet, and none.
        Assert.Throws<UnsupportedFormatException>(() =>
            AacAudio.CreatePacketDecoder(Track() with { CodecData = new byte[] { 0x0D, 0x88 } })
        );
        Assert.Throws<UnsupportedFormatException>(() =>
            AacAudio.CreatePacketDecoder(Track() with { CodecData = new byte[] { 0x15, 0x8C } })
        );
        Assert.ThrowsAny<FileFormatException>(() => AacAudio.CreatePacketDecoder(Track() with { CodecData = default }));
        Assert.Throws<ArgumentException>(() => AacAudio.CreatePacketDecoder(Track() with { Codec = MediaCodecs.Mp3 }));
        Assert.Throws<ArgumentException>(() => AacAudio.CreatePacketDecoder(Track() with { IsEncrypted = true }));
        Assert.Throws<AudioLimitExceededException>(() =>
            AacAudio.CreatePacketDecoder(Track(), new AudioDecodeOptions { Limits = new AudioLimits { MaxSampleRate = 4000 } })
        );
    }

    private static AudioStream Open(byte[] file, string? extension = null) =>
        AudioDecoderRegistry.CreateDefault().WithAac().Open(ByteSource.FromMemory(file), extension);

    // Low complexity, 8,000 samples a second, one channel.
    private static MediaTrack Track() =>
        new()
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Aac,
            CodecData = new byte[] { 0x15, 0x88 },
            SampleRate = 8000,
            Channels = 1,
            TimeBase = MediaTimeBase.PerSecond(8000),
        };

    private static byte[] File(int packets, bool isFilled = false) =>
        [
            .. Enumerable
                .Range(0, packets)
                .SelectMany(i =>
                {
                    byte[] packet = Packet(180 + i % 9, isFilled);
                    int length = 7 + packet.Length;
                    return (byte[])
                        [
                            0xFF,
                            0xF1,
                            0x6C,
                            (byte)(0x40 | length >> 11),
                            (byte)(length >> 3),
                            (byte)(length << 5 | 0x1F),
                            0xFC,
                            .. packet,
                        ];
                }),
        ];

    /// <summary>One channel, whose lowest line is 1 at a gain, or which is silent.</summary>
    private static byte[] Packet(int? gain, bool isFilled = false)
    {
        // The channel, a gain, a long block with the sine window, and how many bands it has.
        string bits = "000" + "0000" + Bits(gain ?? 0, 8) + "0" + "00" + "0" + Bits(gain is null ? 0 : 1, 6) + "0";
        // The seventh code for the one band of twelve lines, whose gain is that of all; 1 and 0, and nothing five times.
        if (gain is not null)
            bits += "0111" + Bits(1, 5) + "0";
        bits += "000";
        if (gain is not null)
            bits += "1000" + "00000";
        // A part that fills, and has nothing.
        bits += (isFilled ? "1100000" : "") + "111";
        bits = bits.PadRight((bits.Length + 7) / 8 * 8, '0');
        return [.. Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(8 * i, 8), 2))];
    }

    private static string Bits(int value, int count) => Convert.ToString(value, 2).PadLeft(count, '0');
}
