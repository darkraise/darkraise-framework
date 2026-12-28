using System.Buffers.Binary;
using Darkraise.Audio;
using Darkraise.Audio.Vorbis;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using static Darkraise.Tests.Audio.AudioTestFiles;

namespace Darkraise.Tests.Audio;

public sealed class MediaAudioTests
{
    private const int Rate = 8000;

    [Theory]
    [InlineData(MediaFormat.Mp4, 0)]
    [InlineData(MediaFormat.Ogg, 0)]
    [InlineData(MediaFormat.Matroska, 8)]
    public void Vorbis_sounds_the_same_in_every_container(MediaFormat format, int slack)
    {
        byte[] ogg = VorbisEncoder.Encode(Tones(2, 20_000));
        float[] expected = ReadAll(new VorbisDecoder().Open(ByteSource.FromMemory(ogg), AudioDecodeOptions.Default));

        using AudioStream stream = Open(Copy(ogg, format));
        float[] all = ReadAll(stream);

        Assert.Equal("Vorbis", stream.Info.Codec);
        Assert.Equal(stream.Info.FrameCount * 2, all.Length);
        // Matroska rounds times to thousandths of a second, and so where the sound ends.
        Assert.InRange(all.Length, expected.Length - 2 * slack, expected.Length + 2 * slack);
        int length = Math.Min(all.Length, expected.Length);
        Assert.Equal(expected[..length], all[..length]);
        foreach (int frame in (int[])[15_000, 0, 700, 9_999])
        {
            stream.Seek(frame);
            float[] part = new float[500];
            Assert.Equal(250, stream.Read(part));
            Assert.Contains(
                Enumerable.Range(-slack, 2 * slack + 1).Where(shift => frame + shift >= 0),
                shift => part.AsSpan().SequenceEqual(all.AsSpan(2 * (frame + shift), 500))
            );
        }
    }

    [Fact]
    public void Files_behind_each_other_are_one_sound()
    {
        byte[] one = VorbisEncoder.Encode(Tones(1, 5000)),
            two = VorbisEncoder.Encode(Tones(1, 9000), new VorbisEncoderOptions { Quality = 0.9f });
        float[] expected = [.. ReadAll(Open(one)), .. ReadAll(Open(two)), .. ReadAll(Open(one))];

        using AudioStream stream = Open([.. one, .. two, .. one]);

        Assert.Equal(19_000, stream.Info.FrameCount);
        Assert.Equal(expected, ReadAll(stream));
        foreach (int frame in (int[])[18_000, 4_900, 5_000, 13_990, 100])
        {
            stream.Seek(frame);
            Assert.Equal(expected[frame..], ReadAll(stream));
        }
    }

    [Fact]
    public void Channels_keep_their_places_in_Vorbis()
    {
        for (int channels = 3; channels <= 8; channels++)
        {
            AudioClip clip = Tones(channels, 6000);

            float[] read = ReadAll(Open(VorbisEncoder.Encode(clip, new VorbisEncoderOptions { Quality = 1 })));

            Assert.Equal(clip.FrameCount * channels, read.Length);
            for (int c = 0; c < channels; c++)
            {
                double apart = Enumerable
                    .Range(1000, 4000)
                    .Max(i => Math.Abs(read[i * channels + c] - clip.Samples[i * channels + c]));
                Assert.True(apart < 0.1, $"Channel {c} of {channels} is {apart} apart.");
            }
        }
    }

    [Theory]
    [InlineData(MediaCodecs.PcmLittleEndian, 8, new byte[] { 128, 0, 255, 192 }, new[] { 0f, -1, 127 / 128f, 0.5f })]
    [InlineData(MediaCodecs.PcmLittleEndian, 16, new byte[] { 0, 0x80, 0, 0x40 }, new[] { -1f, 0.5f })]
    [InlineData(MediaCodecs.PcmBigEndian, 16, new byte[] { 0x80, 0, 0x40, 0 }, new[] { -1f, 0.5f })]
    [InlineData(MediaCodecs.PcmLittleEndian, 24, new byte[] { 0, 0, 0xC0, 1, 0, 0 }, new[] { -0.5f, 1f / (1 << 23) })]
    [InlineData(MediaCodecs.PcmBigEndian, 24, new byte[] { 0xC0, 0, 0, 0, 0, 1 }, new[] { -0.5f, 1f / (1 << 23) })]
    [InlineData(MediaCodecs.PcmLittleEndian, 32, new byte[] { 0, 0, 0, 0x20 }, new[] { 0.25f })]
    [InlineData(MediaCodecs.PcmBigEndian, 32, new byte[] { 0x20, 0, 0, 0 }, new[] { 0.25f })]
    [InlineData(MediaCodecs.PcmFloat, 32, new byte[] { 0, 0, 0xC0, 0x3F }, new[] { 1.5f })]
    [InlineData(MediaCodecs.PcmFloat, 64, new byte[] { 0, 0, 0, 0, 0, 0, 0xF8, 0x3F }, new[] { 1.5f })]
    public void Uncompressed_samples_are_read(string codec, int bits, byte[] packet, float[] expected)
    {
        AudioPacketDecoder decoder = AudioPacketDecoder.TryCreate(Pcm(1) with { Codec = codec, BitsPerSample = bits })!;

        Assert.True(decoder.TryDecode(packet, out ReadOnlySpan<float> samples));

        Assert.Equal(expected, samples.ToArray());
    }

    [Fact]
    public void A_gap_is_silent_and_what_overlaps_is_left_out()
    {
        // Sound at 1 s for 1 s, again at 3 s, and once more from 3.5 s to 4.5 s.
        byte[] file = PcmFile([(8000, 0.25f), (24_000, 0.5f), (28_000, -0.5f)]);

        using AudioStream stream = Open(file);
        float[] all = ReadAll(stream);

        Assert.Equal(36_000, stream.Info.FrameCount);
        Assert.Equal(
            [
                .. Enumerable.Repeat(0f, 8000),
                .. Enumerable.Repeat(0.25f, 8000),
                .. Enumerable.Repeat(0f, 8000),
                .. Enumerable.Repeat(0.5f, 8000),
                .. Enumerable.Repeat(-0.5f, 4000),
            ],
            all
        );
        stream.Seek(20_000);
        Assert.Equal(all[20_000..], ReadAll(stream));
    }

    [Fact]
    public void Hours_of_silence_are_not_made()
    {
        using AudioStream stream = Open(PcmFile([(0, 0.25f), (4000L * Rate, 0.5f)]));

        Assert.Throws<MalformedFileException>(() => ReadAll(stream));
    }

    [Fact]
    public void Files_without_sound_that_can_be_decoded_are_refused()
    {
        using var output = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(output, MediaFormat.Matroska))
        {
            writer.AddTrack(Pcm(1) with { Codec = MediaCodecs.Ac3, BitsPerSample = 0 });
            writer.Write(new MediaPacket(0, 0, 0, 256, true, new byte[] { 0x0B, 0x77, 0, 0, 0, 0, 0, 0 }));
            writer.Finish();
        }

        var thrown = Assert.Throws<UnsupportedFormatException>(() => Open(output.ToArray()));

        Assert.Contains("ac3", thrown.Message, StringComparison.Ordinal);
        Assert.Null(AudioPacketDecoder.TryCreate(Pcm(1) with { IsEncrypted = true }));
        Assert.Throws<AudioLimitExceededException>(() =>
            new MediaAudioDecoder().Open(
                ByteSource.FromMemory(PcmFile([(0, 0.5f)])),
                new AudioDecodeOptions { Limits = new AudioLimits { MaxFrames = 7999 } }
            )
        );
    }

    [Fact]
    public void Packets_longer_than_a_frame_of_MPEG_audio_are_cut_or_refused()
    {
        AudioPacketDecoder decoder = AudioPacketDecoder.TryCreate(Pcm(2) with { Codec = MediaCodecs.Mp3, SampleRate = 44100 })!;
        byte[] packet = new byte[100_000];
        ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0]).CopyTo(packet);

        Assert.True(decoder.TryDecode(packet, out ReadOnlySpan<float> samples));
        Assert.Equal(1152 * 2, samples.Length);
        // A frame that does not tell its bit rate has the length of its packet.
        packet[2] = 0;
        Assert.False(decoder.TryDecode(packet, out _));
        Assert.True(decoder.TryDecode(packet.AsSpan(0, 1000), out _));
    }

    [Fact]
    public void Packets_can_be_decoded_one_by_one()
    {
        byte[] ogg = VorbisEncoder.Encode(Tones(2, 6000));
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(ogg));
        AudioPacketDecoder decoder = AudioPacketDecoder.TryCreate(reader.Tracks[0])!;

        var all = new List<float>();
        while (reader.TryRead(out MediaPacket packet))
        {
            Assert.True(decoder.TryDecode(packet.Data.Span, out ReadOnlySpan<float> samples));
            all.AddRange(samples);
        }

        Assert.Equal((Rate, 2, "Vorbis"), (decoder.SampleRate, decoder.Channels, decoder.Codec));
        Assert.Equal(ReadAll(Open(ogg)), all[..12_000]);
    }

    // Packets of a second, each of one value, at a place told in samples.
    private static byte[] PcmFile((long Time, float Value)[] packets)
    {
        using var output = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(output, MediaFormat.Matroska))
        {
            writer.AddTrack(Pcm(1));
            foreach ((long time, float value) in packets)
            {
                byte[] data = new byte[Rate * 2];
                for (int i = 0; i < Rate; i++)
                    BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2 * i), (short)(value * 32768));
                writer.Write(new MediaPacket(0, time, time, Rate, true, data));
            }

            writer.Finish();
        }

        return output.ToArray();
    }

    private static MediaTrack Pcm(int channels) =>
        new()
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.PcmLittleEndian,
            TimeBase = MediaTimeBase.PerSecond(Rate),
            SampleRate = Rate,
            Channels = channels,
            BitsPerSample = 16,
        };

    private static byte[] Copy(byte[] file, MediaFormat format)
    {
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        using var output = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(output, format);
        Assert.Empty(writer.CopyFrom(reader));
        writer.Finish();
        return output.ToArray();
    }

    // A tone for each channel.
    private static AudioClip Tones(int channels, int frames)
    {
        float[] samples = new float[channels * frames];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = 0.4f * MathF.Sin(MathF.Tau * (200 + 150 * (i % channels)) * (i / channels) / Rate);
        return new AudioClip(samples, channels, Rate);
    }

    private static AudioStream Open(byte[] file) => AudioDecoderRegistry.CreateDefault().Open(ByteSource.FromMemory(file), null);
}
