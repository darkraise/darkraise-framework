using Darkraise.Audio;
using Darkraise.Audio.Aac;
using Darkraise.Audio.Encoders;
using Darkraise.Audio.Vorbis;
using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.Tests.Audio;

/// <summary>The encoders that leave out what is not heard: AAC, Opus and Vorbis.</summary>
public sealed class SoundEncoderTests
{
    public static TheoryData<string, int, int> Forms
    {
        get
        {
            var forms = new TheoryData<string, int, int>();
            foreach (string codec in (string[])["aac", "opus", "vorbis"])
            {
                foreach (int rate in (int[])[8000, 22_050, 44_100, 48_000, 96_000])
                    forms.Add(codec, 2, rate);
                foreach (int channels in (int[])[1, 3, 4, 5, 6, 7, 8])
                {
                    if (codec != "aac" || channels is not (4 or 7))
                        forms.Add(codec, channels, 48_000);
                }
            }

            forms.Add("opus", 1, 37_800);
            forms.Add("aac", 1, 37_800);
            forms.Add("aac", 2, 7000);
            forms.Add("vorbis", 10, 32_000);
            return forms;
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void Each_channel_keeps_its_sound(string codec, int channels, int rate)
    {
        // The low tones are the fourth of six channels and more, and only those below 120 Hz are heard there.
        float[] samples = Tones(channels, rate / 2, rate);

        AudioClip read = Read(
            Encode(OptionsOf(codec), samples, channels, rate, codec == "aac" ? MediaFormat.Mp4 : MediaFormat.Matroska)
        );

        Assert.Equal(channels, read.Channels);
        if (codec == "opus" || rate is 37_800 or 7000)
            samples = Tones(channels, read.SampleRate / 2, read.SampleRate);
        else
            Assert.Equal(rate, read.SampleRate);
        // Matroska rounds times to thousandths of a second.
        Assert.InRange(read.FrameCount, samples.Length / channels - 96, samples.Length / channels + 1024);
        for (int c = 0; c < channels; c++)
            Assert.True(
                Distance(samples, read.Samples, channels, c) > 18,
                $"Channel {c} is {Distance(samples, read.Samples, channels, c)} dB apart."
            );
    }

    [Theory]
    [InlineData("aac", MediaFormat.Mp4)]
    [InlineData("opus", MediaFormat.Ogg)]
    [InlineData("opus", MediaFormat.Mp4)]
    [InlineData("opus", MediaFormat.Matroska)]
    [InlineData("vorbis", MediaFormat.Ogg)]
    public void The_length_is_exact(string codec, MediaFormat format)
    {
        foreach (int frames in (int[])[1, 119, 120, 121, 810, 839, 840, 841, 960, 1023, 1024, 1025, 2048, 5000])
        {
            float[] samples = Tones(2, frames, 48_000);

            AudioClip read = Read(Encode(OptionsOf(codec), samples, 2, 48_000, format));

            Assert.Equal(frames, read.FrameCount);
        }
    }

    [Theory]
    [InlineData("aac")]
    [InlineData("opus")]
    [InlineData("vorbis")]
    public void Nothing_and_silence_can_be_encoded(string codec)
    {
        foreach (AudioPacketEncoder encoder in (AudioPacketEncoder[])[Make(codec), Make(codec)])
        {
            encoder.Finish();
            Assert.False(encoder.TryTake(out _));
        }

        AudioClip read = Read(Encode(OptionsOf(codec), new float[96_000], 2, 48_000, MediaFormat.Matroska));
        Assert.All(read.Samples.ToArray(), sample => Assert.InRange(sample, -1e-4f, 1e-4f));

        static AudioPacketEncoder Make(string codec) => AudioPacketEncoder.Create(OptionsOf(codec), 44_100, 2);
    }

    [Theory]
    [InlineData("aac")]
    [InlineData("opus")]
    [InlineData("vorbis")]
    public void How_the_samples_are_cut_makes_no_difference(string codec)
    {
        float[] samples = Bursts(2, 30_000);
        List<byte[]> whole = Packets([samples]),
            pieces = Packets(samples.Chunk(2 * 777));

        Assert.Equal(whole.Count, pieces.Count);
        for (int i = 0; i < whole.Count; i++)
            Assert.Equal(whole[i], pieces[i]);

        List<byte[]> Packets(IEnumerable<float[]> parts)
        {
            var encoder = AudioPacketEncoder.Create(OptionsOf(codec), 44_100, 2);
            foreach (float[] part in parts)
                encoder.Write(part);
            encoder.Finish();
            var packets = new List<byte[]>();
            while (encoder.TryTake(out MediaPacket packet))
                packets.Add(packet.Data.ToArray());
            return packets;
        }
    }

    [Theory]
    [InlineData("aac")]
    [InlineData("opus")]
    [InlineData("vorbis")]
    public void Wild_samples_are_encoded_and_decoded(string codec)
    {
        var random = new Random(4);
        float[] samples = new float[40_000];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (i / 4000) switch
            {
                0 => random.NextSingle() * 2 - 1,
                1 => i % 2 == 0 ? 1e30f : -1e30f,
                2 => float.NaN,
                3 => i % 2 == 0 ? float.PositiveInfinity : float.NegativeInfinity,
                4 => 1e-38f,
                5 => random.Next(500) == 0 ? 2 : 0,
                6 => i % 400 < 200 ? 1 : -1,
                _ => (random.NextSingle() - .5f) * MathF.Pow(10, -(i % 4000) / 500f),
            };
        }

        foreach (int channels in (int[])[1, 2])
        {
            AudioClip read = Read(Encode(OptionsOf(codec), samples, channels, 48_000, MediaFormat.Matroska));

            Assert.InRange(read.FrameCount, samples.Length / channels - 96, samples.Length / channels + 1024);
            Assert.All(read.Samples.ToArray(), sample => Assert.InRange(sample, -8, 8));
        }
    }

    [Theory]
    [InlineData("aac", 64_000)]
    [InlineData("aac", 160_000)]
    [InlineData("opus", 64_000)]
    [InlineData("opus", 160_000)]
    public void The_bit_rate_is_what_was_asked_for(string codec, int rate)
    {
        const int Seconds = 8;
        var random = new Random(9);
        float[] samples = Bursts(2, Seconds * 48_000);
        for (int i = 0; i < samples.Length; i++)
            samples[i] += (random.NextSingle() - .5f) * .05f;

        byte[] file = Encode(OptionsOf(codec, rate), samples, 2, 48_000, MediaFormat.Matroska);

        Assert.InRange(file.Length * 8 / Seconds, rate * .8, rate * 1.25);
    }

    [Theory]
    [InlineData("aac")]
    [InlineData("opus")]
    [InlineData("vorbis")]
    public void A_sudden_sound_is_not_heard_before_it_begins(string codec)
    {
        const int Start = 24_300;
        float[] samples = new float[48_000];
        var random = new Random(2);
        for (int i = Start; i < samples.Length; i++)
            samples[i] = (random.NextSingle() - .5f) * MathF.Exp((Start - i) / 2000f);

        AudioClip read = Read(
            Encode(OptionsOf(codec), samples, 1, 48_000, codec == "aac" ? MediaFormat.Mp4 : MediaFormat.Matroska)
        );

        // A long window would spread its noise over 20 ms and more; 6 ms before the sound there is none.
        float before = 0;
        foreach (float sample in read.Samples.Slice(Start - 3000, 3000 - 288))
            before = Math.Max(before, Math.Abs(sample));
        Assert.True(before < .002f, $"{before}");
    }

    [Fact]
    public void The_pairs_of_channels_have_numbers_of_their_own()
    {
        var encoder = AudioPacketEncoder.Create(new AacEncoderOptions(), 48_000, 8);
        encoder.Write(new float[8 * 4096]);

        Assert.True(encoder.TryTake(out MediaPacket packet));

        Assert.Equal("000000010800000000230000000004A0000000018000001C", Convert.ToHexString(packet.Data.Span));
    }

    [Theory]
    [InlineData("aac")]
    [InlineData("opus")]
    [InlineData("vorbis")]
    public void Clean_tones_are_kept_in_every_frame(string codec)
    {
        const int Rate = 48_000,
            Frames = Rate,
            Part = 1024;
        // Few frequencies take few bits, and what is left must not be spent on steps too fine to tell loud tones with.
        foreach (int kind in (int[])[0, 1, 2, 3, 4])
        {
            float[] samples = new float[2 * Frames];
            for (int i = 0; i < samples.Length; i++)
            {
                double at = Math.Tau * (i / 2) / Rate;
                samples[i] = (float)(
                    kind switch
                    {
                        0 => .5 * Math.Sin(440 * at),
                        1 => .9 * Math.Sin(1000 * at),
                        2 => .05 * Math.Sin(440 * at),
                        3 => .2 * (Math.Sin(261.6 * at) + Math.Sin(329.6 * at) + Math.Sin(392 * at)),
                        _ => Math.Sin(440 * at) + 1e-4 * Math.Sin(5000 * at),
                    }
                );
            }

            foreach (int bitRate in (int[])[64_000, 128_000, 256_000, 512_000])
            {
                byte[] file = Encode(
                    OptionsOf(codec, bitRate),
                    samples,
                    2,
                    Rate,
                    codec == "aac" ? MediaFormat.Mp4 : MediaFormat.Ogg
                );
                ReadOnlySpan<float> read = Read(file).Samples;
                for (int from = 2 * Part; from < Frames - 3 * Part; from += Part)
                {
                    double sound = 0,
                        noise = 0;
                    for (int i = 2 * from; i < 2 * (from + Part); i++)
                    {
                        sound += samples[i] * samples[i];
                        noise += Math.Pow(samples[i] - read[i], 2);
                    }

                    Assert.True(
                        noise < sound / 100,
                        $"Tone {kind} at {bitRate}: a frame at {from} has {noise / sound} of noise."
                    );
                }
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(8)]
    public void No_AAC_frame_is_greater_than_the_buffer_of_a_player(int channels)
    {
        var random = new Random(3);
        float[] samples = new float[channels * 40_000];
        for (int i = 0; i < samples.Length; i++)
            samples[i] =
                i / channels % 5000 < 2500 ? random.NextSingle() * 2 - 1
                : i / channels % 700 == 0 ? 1
                : 0;
        var encoder = AudioPacketEncoder.Create(
            new AacEncoderOptions { BitRate = channels * AacEncoderOptions.MostBitRatePerChannel },
            48_000,
            channels
        );
        encoder.Write(samples);
        encoder.Finish();

        // The channel for low tones does not count.
        int most = 6144 * (channels >= 6 ? channels - 1 : channels);
        while (encoder.TryTake(out MediaPacket packet))
            Assert.InRange(8 * packet.Data.Length, 1, most);
    }

    [Fact]
    public void A_file_that_could_not_be_written_is_not_finished()
    {
        foreach (MediaFormat? format in (MediaFormat?[])[null, MediaFormat.Mp4, MediaFormat.Matroska])
        {
            var output = new FullStream();
            using var writer = AudioFileWriter.Create(output, format, new FlacEncoderOptions(), 48_000, 2);
            writer.Write(new float[2 * 10_000]);
            output.IsFull = true;
            Assert.Throws<IOException>(() =>
            {
                // Matroska keeps some seconds before it writes.
                var random = new Random(1);
                float[] noise = new float[2 * 480_000];
                for (int i = 0; i < noise.Length; i++)
                    noise[i] = random.NextSingle() - .5f;
                writer.Write(noise);
            });
            output.IsFull = false;

            Assert.Throws<InvalidOperationException>(() => writer.Write(new float[2]));
            Assert.Throws<InvalidOperationException>(writer.Finish);
            Assert.Throws<InvalidOperationException>(writer.Finish);
        }
    }

    private sealed class FullStream : MemoryStream
    {
        internal bool IsFull { get; set; }

        // Spans come here too.
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (IsFull)
                throw new IOException("The disk is full.");
            base.Write(buffer, offset, count);
        }
    }

    [Fact]
    public void Quality_makes_vorbis_nearer_to_the_sound()
    {
        float[] samples = Bursts(2, 48_000);
        double before = 0;
        int size = 0;
        foreach (float quality in (float[])[0, .3f, .6f, 1])
        {
            byte[] file = VorbisEncoder.Encode(new AudioClip(48_000, 2, samples), new VorbisEncoderOptions { Quality = quality });
            double distance = Distance(samples, Read(file).Samples, 2, 0);
            Assert.True(distance > before + 2 && file.Length > size, $"{quality}: {distance} dB, {file.Length} bytes");
            (before, size) = (distance, file.Length);
        }
    }

    [Fact]
    public void Vorbis_has_codes_for_the_greatest_values()
    {
        var residue = new VorbisResidueWriter(128, 1);
        for (int value = -VorbisResidueWriter.Most; value <= VorbisResidueWriter.Most; value++)
        {
            residue.Values(0).AsSpan().Fill(value);

            Assert.True(residue.Choose(0) > 0);
        }
    }

    [Fact]
    public void What_a_codec_does_not_have_is_refused()
    {
        foreach (
            (AudioEncoderOptions options, int channels) in (ReadOnlySpan<(AudioEncoderOptions, int)>)
                [
                    (new AacEncoderOptions(), 4),
                    (new AacEncoderOptions(), 7),
                    (new AacEncoderOptions(), 9),
                    (new OpusEncoderOptions(), 9),
                    (new VorbisEncoderOptions(), 256),
                    (new VorbisEncoderOptions { Quality = -0.1f }, 2),
                    (new VorbisEncoderOptions { Quality = 50 }, 2),
                    (new VorbisEncoderOptions { Quality = float.NaN }, 2),
                    (new AacEncoderOptions { BitRate = 20_000 }, 2),
                    (new AacEncoderOptions { BitRate = 600_000 }, 2),
                    (new OpusEncoderOptions { BitRate = 20_000 }, 2),
                    (new OpusEncoderOptions { BitRate = 600_000 }, 2),
                ]
        )
            Assert.Throws<ArgumentOutOfRangeException>(() => AudioPacketEncoder.Create(options, 48_000, channels));
    }

    private static AudioEncoderOptions OptionsOf(string codec, int? rate = null) =>
        codec switch
        {
            "aac" => new AacEncoderOptions { BitRate = rate },
            "opus" => new OpusEncoderOptions { BitRate = rate },
            _ => new VorbisEncoderOptions(),
        };

    private static float[] Tones(int channels, int frames, int rate)
    {
        float[] samples = new float[channels * frames];
        for (int i = 0; i < samples.Length; i++)
        {
            int channel = i % channels,
                hertz = channel == 3 && channels >= 6 ? 60 : 300 + 210 * channel;
            samples[i] = .3f * (float)Math.Sin(Math.Tau * hertz * (i / channels) / rate);
        }

        return samples;
    }

    // Tones that begin suddenly and fade.
    private static float[] Bursts(int channels, int frames)
    {
        float[] samples = new float[channels * frames];
        for (int i = 0; i < samples.Length; i++)
        {
            int at = i / channels,
                part = at / 7000;
            samples[i] =
                .4f * MathF.Exp(-(at % 7000) / 2500f) * (float)Math.Sin(at * (.03 + part % 5 * .021) * (1 + i % channels * .5));
        }

        return samples;
    }

    // How far the difference is below the sound, without the edges, in decibels.
    private static double Distance(ReadOnlySpan<float> expected, ReadOnlySpan<float> read, int channels, int channel)
    {
        double sound = 0,
            noise = 0;
        for (int i = 1500 * channels + channel; i < Math.Min(expected.Length, read.Length) - 1500 * channels; i += channels)
        {
            sound += expected[i] * expected[i];
            noise += Math.Pow(expected[i] - read[i], 2);
        }

        return 10 * Math.Log10(sound / noise);
    }

    private static byte[] Encode(AudioEncoderOptions options, float[] samples, int channels, int rate, MediaFormat format)
    {
        using var stream = new MemoryStream();
        using (var writer = AudioFileWriter.Create(stream, format, options, rate, channels))
        {
            writer.Write(samples);
            writer.Finish();
        }

        return stream.ToArray();
    }

    private static AudioClip Read(byte[] file)
    {
        using AudioStream stream = AudioDecoderRegistry.CreateDefault().WithAac().Open(ByteSource.FromMemory(file), null);
        var samples = new List<float>();
        float[] part = new float[4096 * stream.Info.Channels];
        int count;
        while ((count = stream.Read(part)) > 0)
            samples.AddRange(part.AsSpan(0, count * stream.Info.Channels));
        return new AudioClip(stream.Info.SampleRate, stream.Info.Channels, [.. samples]);
    }
}
