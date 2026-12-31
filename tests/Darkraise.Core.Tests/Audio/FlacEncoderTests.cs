using System.Security.Cryptography;
using Darkraise.Audio;
using Darkraise.Audio.Encoders;
using Darkraise.Audio.Flac;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Tests.Audio;

public sealed class FlacEncoderTests
{
    private const int BlockFrames = 4096;

    public static TheoryData<int, int, int> Shapes
    {
        get
        {
            var shapes = new TheoryData<int, int, int>();
            foreach (int bits in (int[])[8, 12, 13, 16, 20, 24])
                shapes.Add(bits, 2, 5000);
            foreach (int channels in (int[])[1, 3, 4, 5, 6, 7, 8])
                shapes.Add(16, channels, 4500);
            foreach (
                int frames in (int[])
                    [0, 1, 2, 5, 16, 23, 24, 25, 1153, BlockFrames - 1, BlockFrames, BlockFrames + 1, 3 * BlockFrames]
            )
                shapes.Add(16, 2, frames);
            return shapes;
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void What_is_encoded_comes_back(int bits, int channels, int frames)
    {
        foreach (int[] samples in Sounds(bits, channels, frames))
        {
            float scale = 1f / (1 << (bits - 1));
            float[] sound = [.. samples.Select(sample => sample * scale)];
            byte[] file = Encode(sound, bits, 44_100, channels);

            using AudioStream stream = new FlacDecoder().Open(ByteSource.FromMemory(file), AudioDecodeOptions.Default);
            Assert.Equal((44_100, channels, bits), (stream.Info.SampleRate, stream.Info.Channels, stream.Info.BitsPerSample));
            Assert.Equal(frames, stream.Info.FrameCount ?? 0);
            Assert.Equal(sound, AudioClip.Read(stream).Samples.ToArray());
            Assert.Equal(SumOf(samples, bits), FlacConfig.StreamInfoOf(file)[18..].ToArray());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8000)]
    [InlineData(35_467)]
    [InlineData(88_200)]
    [InlineData(192_000)]
    [InlineData(255_000)]
    [InlineData(384_000)]
    [InlineData(655_350)]
    [InlineData(655_351)]
    [InlineData((1 << 20) - 1)]
    public void Each_rate_is_told(int rate)
    {
        AudioPacketEncoder encoder = AudioPacketEncoder.Create(new FlacEncoderOptions(), rate, 1);
        encoder.Write([0.5f, 0.25f]);
        encoder.Finish();

        Assert.Equal(rate, FlacConfig.Describe(encoder.Track.CodecData.Span).SampleRate);
        Assert.True(encoder.TryTake(out MediaPacket packet));
        FlacFrameHeader? header = FlacFrameHeader.Read(packet.Data.Span);
        Assert.NotNull(header);
        Assert.Equal((2, 1), (header.Value.Samples, header.Value.Channels));
        Assert.Contains(header.Value.SampleRate, new[] { rate, rate > ushort.MaxValue ? 0 : rate });
    }

    [Fact]
    public void Samples_are_cut_off_at_full_scale_and_what_is_no_number_is_silent()
    {
        byte[] file = Encode([2, -2, float.NaN, float.PositiveInfinity, 1, -1], 16, 48_000, 1);
        using AudioStream stream = new FlacDecoder().Open(ByteSource.FromMemory(file), AudioDecodeOptions.Default);

        const float Most = 32_767 / 32_768f;
        Assert.Equal([Most, -1, 0, 0, Most, -1], AudioClip.Read(stream).Samples.ToArray());
    }

    [Fact]
    public void Music_and_what_is_alike_take_little()
    {
        const int Frames = 5 * BlockFrames;
        float[] tone = new float[2 * Frames];
        for (int i = 0; i < Frames; i++)
            tone[2 * i] = tone[2 * i + 1] = 0.4f * MathF.Sin(i * 0.05f) + 0.2f * MathF.Sin(i * 0.031f);

        Assert.InRange(Encode(tone, 16, 48_000, 2).Length, 1, Frames * 4 / 7);
        Assert.InRange(Encode(new float[2 * Frames], 16, 48_000, 2).Length, 1, 150);
    }

    [Fact]
    public void Only_what_flac_has_is_taken()
    {
        var options = new FlacEncoderOptions();
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioPacketEncoder.Create(options, 44_100, 9));
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioPacketEncoder.Create(options, 1 << 20, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioPacketEncoder.Create(options, 0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FlacEncoderOptions { BitsPerSample = 7 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FlacEncoderOptions { BitsPerSample = 25 });
    }

    // Silence, a tone, noise, steps between the ends, short clicks, a tone with zeros at the ends of its samples, and what guesses
    // from the samples before get as wrong as they can.
    private static IEnumerable<int[]> Sounds(int bits, int channels, int frames)
    {
        int most = (1 << (bits - 1)) - 1;
        var random = new Random(bits * 100 + channels);
        Func<int, int, int>[] makers =
        [
            (_, _) => 0,
            (i, c) => (int)(most * 0.7 * Math.Sin(i * 0.03 * (c + 1))),
            (_, _) => random.Next(-most - 1, most + 1),
            (i, _) => i / 50 % 2 == 0 ? most : -most - 1,
            (i, c) => i % 700 == 13 * c ? most : 0,
            (i, _) => (int)(most * 0.7 * Math.Sin(i * 0.03)) & ~7,
            (i, c) => (i + c) % 2 == 0 ? most : -most - 1,
        ];
        foreach (Func<int, int, int> make in makers)
            yield return [.. Enumerable.Range(0, frames * channels).Select(i => make(i / channels, i % channels))];
    }

    private static byte[] Encode(float[] samples, int bits, int rate, int channels)
    {
        using var stream = new MemoryStream();
        using (var writer = AudioFileWriter.Create(stream, null, new FlacEncoderOptions { BitsPerSample = bits }, rate, channels))
        {
            // In pieces of other lengths than the blocks.
            const int Piece = 1777;
            for (int at = 0; at < samples.Length; at += Piece * channels)
                writer.Write(samples.AsSpan(at, Math.Min(Piece * channels, samples.Length - at)));
            writer.Finish();
        }

        return stream.ToArray();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "FLAC files have an MD5 sum of their samples."
    )]
    private static byte[] SumOf(int[] samples, int bits)
    {
        int size = (bits + 7) / 8;
        return MD5.HashData([.. samples.SelectMany(sample => Enumerable.Range(0, size).Select(i => (byte)(sample >> 8 * i)))]);
    }
}
