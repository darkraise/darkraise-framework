using System.Buffers.Binary;
using Darkraise.Audio;
using Darkraise.Audio.Encoders;
using Darkraise.Audio.Metadata.Ogg;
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

    [Theory]
    [InlineData(MediaFormat.Matroska)]
    [InlineData(MediaFormat.Ogg)]
    [InlineData(MediaFormat.MpegTs)]
    public void What_an_encoder_adds_at_the_end_of_Opus_is_not_heard(MediaFormat format)
    {
        const int Frames = 48_100;
        AudioPacketEncoder encoder = AudioPacketEncoder.Create(new OpusEncoderOptions(), 48_000, 1);
        encoder.Write(new float[Frames]);
        encoder.Finish();
        using var file = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(file, format))
        {
            writer.AddTrack(encoder.Track);
            while (encoder.TryTake(out MediaPacket packet))
                writer.Write(packet);
            writer.Finish();
        }

        Assert.Equal(Frames, FramesOf(file.ToArray()));
        // Copied once more, the end stays where it is.
        Assert.Equal(Frames, FramesOf(Copy(file.ToArray(), format)));

        static int FramesOf(byte[] file)
        {
            using AudioStream stream = new MediaAudioDecoder().Open(ByteSource.FromMemory(file), AudioDecodeOptions.Default);
            return ReadAll(stream).Length;
        }
    }

    // The last page of an Ogg file can cut off more than one packet.
    [Theory]
    [InlineData(MediaCodecs.Opus, 1400, MediaFormat.Ogg, false)]
    [InlineData(MediaCodecs.Opus, 1400, MediaFormat.Matroska, false)]
    [InlineData(MediaCodecs.Opus, 1400, MediaFormat.MpegTs, false)]
    [InlineData(MediaCodecs.Opus, 1400, MediaFormat.Mp4, false)]
    [InlineData(MediaCodecs.Opus, 1400, MediaFormat.Mp4, true)]
    [InlineData(MediaCodecs.Opus, 3000, MediaFormat.Ogg, false)]
    [InlineData(MediaCodecs.Opus, 3000, MediaFormat.Mp4, false)]
    [InlineData(MediaCodecs.Vorbis, 3000, MediaFormat.Ogg, false)]
    [InlineData(MediaCodecs.Vorbis, 3000, MediaFormat.Matroska, false)]
    [InlineData(MediaCodecs.Vorbis, 3000, MediaFormat.Mp4, false)]
    [InlineData(MediaCodecs.Flac, 6000, MediaFormat.Ogg, false)]
    [InlineData(MediaCodecs.Flac, 6000, MediaFormat.Matroska, false)]
    [InlineData(MediaCodecs.Flac, 6000, MediaFormat.Mp4, true)]
    public void Packets_that_are_cut_off_as_a_whole_are_not_heard_in_a_copy(
        string codec,
        int cut,
        MediaFormat format,
        bool isFragmented
    )
    {
        const int Frames = 60_000;
        AudioEncoderOptions options = codec switch
        {
            MediaCodecs.Opus => new OpusEncoderOptions(),
            MediaCodecs.Vorbis => new VorbisEncoderOptions(),
            _ => new FlacEncoderOptions(),
        };
        AudioPacketEncoder encoder = AudioPacketEncoder.Create(options, 48_000, 1);
        encoder.Write(new float[Frames]);
        encoder.Finish();
        using var written = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(written, MediaFormat.Ogg))
        {
            writer.AddTrack(encoder.Track);
            while (encoder.TryTake(out MediaPacket packet))
                writer.Write(packet);
            writer.Finish();
        }

        byte[] file = written.ToArray();
        int at = file.AsSpan().LastIndexOf("OggS"u8);
        Span<byte> last = file.AsSpan(at);
        BinaryPrimitives.WriteInt64LittleEndian(last[6..], BinaryPrimitives.ReadInt64LittleEndian(last[6..]) - cut);
        BinaryPrimitives.WriteUInt32LittleEndian(last[22..], OggPages.Crc(last));

        var fragmented = new MediaWriteOptions { IsFragmented = isFragmented };
        byte[] copy = Copy(file, format, fragmented);

        Assert.Equal((Frames - cut, 0L), HeardIn(file));
        Assert.Equal((Frames - cut, 0L), HeardIn(copy));
        Assert.Equal((Frames - cut, 0L), HeardIn(Copy(copy, MediaFormat.Ogg)));

        static (int Frames, long Late) HeardIn(byte[] file)
        {
            using AudioStream stream = new MediaAudioDecoder().Open(ByteSource.FromMemory(file), AudioDecodeOptions.Default);
            using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
            int frames = ReadAll(stream).Length;
            // How many thousandths of a second the file claims to last longer than it is heard; transport streams do not tell it.
            long late =
                reader.Format == MediaFormat.MpegTs
                    ? 0
                    : (long)Math.Round((reader.Duration!.Value.TotalSeconds - frames / 48_000.0) * 500);
            return (frames, late);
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
        // Sound for 1 s, again at 3 s, and once more from 3.5 s to 4.5 s.
        byte[] file = PcmFile([(0, 0.25f), (24_000, 0.5f), (28_000, -0.5f)]);

        using AudioStream stream = Open(file);
        float[] all = ReadAll(stream);

        Assert.Equal(36_000, stream.Info.FrameCount);
        Assert.Equal(
            [
                .. Enumerable.Repeat(0.25f, 8000),
                .. Enumerable.Repeat(0f, 16_000),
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
    public void A_seek_to_the_end_stops_there()
    {
        foreach (byte[] file in (byte[][])[PcmFile([(0, 0.25f), (Rate, 0.5f)]), Copy(PcmFile([(0, 0.25f)]), MediaFormat.Mp4)])
        {
            using AudioStream stream = Open(file);

            stream.Seek(long.MaxValue);

            Assert.Equal(stream.Info.FrameCount, stream.Position);
            Assert.Equal(0, stream.Read(new float[10]));
        }
    }

    [Fact]
    public void Sound_cut_out_of_a_longer_one_begins_at_once()
    {
        using AudioStream stream = Open(PcmFile([(5000L * Rate, 0.25f), (5001L * Rate, 0.5f), (5003L * Rate, 0.75f)]));

        float[] all = ReadAll(stream);

        Assert.Equal((4L * Rate, 4 * Rate), (stream.Info.FrameCount!.Value, all.Length));
        Assert.Equal((0.25f, 0.5f, 0, 0.75f), (all[0], all[Rate], all[2 * Rate], all[3 * Rate]));
        stream.Seek(3 * Rate);
        Assert.Equal(all[(3 * Rate)..], ReadAll(stream));
    }

    [Fact]
    public void What_Matroska_cuts_off_the_last_packet_is_told_to_the_sample()
    {
        using var output = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(output, MediaFormat.Matroska))
        {
            writer.AddTrack(
                Pcm(1) with
                {
                    Codec = MediaCodecs.Opus,
                    SampleRate = 48000,
                    TimeBase = MediaTimeBase.PerSecond(48000),
                    BitsPerSample = 0,
                    CodecData = (byte[])[.. "OpusHead"u8, 1, 1, 0, 0, 0x80, 0xBB, 0, 0, 0, 0, 0],
                }
            );
            // In thousandths of a second the last ten samples would be none.
            for (int i = 0; i < 5; i++)
                writer.Write(new MediaPacket(0, i * 960, i * 960, i == 4 ? 10 : 960, true, new byte[] { 0xF8, 1, 2, 3 }));
            writer.Finish();
        }

        using AudioStream stream = Open(output.ToArray());

        Assert.Equal(4 * 960 + 10, stream.Info.FrameCount);
        Assert.Equal(4 * 960 + 10, ReadAll(stream).Length);
    }

    [Fact]
    public void What_was_decoded_before_a_failure_is_returned_first()
    {
        using AudioStream stream = Open(PcmFile([(0, 0.25f), (4000L * Rate, 0.5f)]));
        float[] samples = new float[2 * Rate];

        Assert.Equal(Rate, stream.Read(samples));
        Assert.Equal(Rate, stream.Position);
        Assert.Throws<MalformedFileException>(() => stream.Read(samples));
        stream.Seek(0);
        Assert.Equal(10, stream.Read(samples.AsSpan(0, 10)));
    }

    [Theory]
    [InlineData("flac")]
    [InlineData("vorbis.ogg")]
    [InlineData("opus.ogg")]
    [InlineData("opus.mka")]
    [InlineData("opus.mp4")]
    [InlineData("opus.ts")]
    public void Reading_goes_on_at_the_position_behind_a_seek_that_was_cancelled(string kind)
    {
        const int Often = 48_000;
        // A sweep sounds nowhere as it does elsewhere.
        float[] sweep = new float[15 * Often],
            read = new float[Often / 10];
        for (int i = 0; i < sweep.Length; i++)
            sweep[i] = 0.4f * (float)Math.Sin(Math.Tau * (200 + 40.0 * i / Often) * i / Often);
        byte[] file = Encode(new AudioClip(Often, 1, sweep), kind);
        AudioDecoderRegistry decoders = AudioDecoderRegistry.CreateDefault();
        using AudioStream whole = decoders.Open(ByteSource.FromMemory(file), Path.GetExtension(kind));
        float[] all = ReadAll(whole);
        int cancelled = 0;
        for (int reads = 1; reads <= 30; reads++)
        {
            foreach ((int from, int to) in ((int, int)[])[(0, 12 * Often), (9 * Often, 2000)])
            {
                using var cancellation = new CancellationTokenSource();
                using var source = new CountingSource(file);
                using AudioStream stream = decoders.Open(source, Path.GetExtension(kind));
                stream.Seek(from);
                stream.Read(read);
                long position = stream.Position;
                source.CancelAfter(reads, cancellation);
                try
                {
                    stream.Seek(to, cancellation.Token);
                    position = to;
                }
                catch (OperationCanceledException)
                {
                    cancelled++;
                }

                Assert.Equal(position, stream.Position);
                Assert.Equal(read.Length, stream.Read(read));
                Assert.Equal(position + read.Length, stream.Position);
                for (int i = 0; i < read.Length; i++)
                    Assert.Equal(all[position + i], read[i], 1e-4f);
            }
        }

        Assert.True(cancelled > 0, "No seek was cancelled.");
    }

    [Fact]
    public void Packets_larger_than_the_limit_of_sound_are_refused()
    {
        byte[] file = PcmFile([(0, 0.25f)]);
        var options = new AudioDecodeOptions { Limits = new AudioLimits { MaxPacketBytes = 2 * Rate - 1 } };

        Assert.Throws<AudioLimitExceededException>(() =>
            ReadAll(new MediaAudioDecoder().Open(ByteSource.FromMemory(file), options))
        );
    }

    [Fact]
    public void Frames_of_MPEG_audio_get_the_channels_of_their_track()
    {
        byte[] one = new byte[417],
            two = new byte[417];
        ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0xC0]).CopyTo(one);
        ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0]).CopyTo(two);
        for (int channels = 1; channels <= 6; channels++)
        {
            AudioPacketDecoder decoder = AudioPacketDecoder.TryCreate(
                Pcm(channels) with
                {
                    Codec = MediaCodecs.Mp3,
                    SampleRate = 44100,
                }
            )!;
            foreach (byte[] packet in (byte[][])[one, two])
            {
                Assert.True(decoder.TryDecode(packet, out ReadOnlySpan<float> samples));
                Assert.Equal(1152 * Math.Min(channels, 2), samples.Length);
            }
        }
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

    private static byte[] Copy(byte[] file, MediaFormat format, MediaWriteOptions? options = null)
    {
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        using var output = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(output, format, options);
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
        return new AudioClip(Rate, channels, samples);
    }

    private static byte[] Encode(AudioClip clip, string kind)
    {
        using var output = new MemoryStream();
        (MediaFormat? format, AudioEncoderOptions options) = kind switch
        {
            "flac" => ((MediaFormat?)null, (AudioEncoderOptions)new FlacEncoderOptions()),
            "vorbis.ogg" => (MediaFormat.Ogg, new VorbisEncoderOptions()),
            "opus.ogg" => (MediaFormat.Ogg, new OpusEncoderOptions()),
            "opus.mka" => (MediaFormat.Matroska, new OpusEncoderOptions()),
            "opus.mp4" => (MediaFormat.Mp4, new OpusEncoderOptions()),
            _ => (MediaFormat.MpegTs, new OpusEncoderOptions()),
        };
        using (var writer = AudioFileWriter.Create(output, format, options, clip.SampleRate, clip.Channels))
        {
            writer.Write(clip.Samples);
            writer.Finish();
        }

        return output.ToArray();
    }

    private static AudioStream Open(byte[] file) => AudioDecoderRegistry.CreateDefault().Open(ByteSource.FromMemory(file), null);

    private sealed class CountingSource(byte[] file) : IByteSource
    {
        private CancellationTokenSource? _cancellation;
        private int _left;

        public long Length => file.Length;

        public void CancelAfter(int reads, CancellationTokenSource cancellation) =>
            (_left, _cancellation) = (reads, cancellation);

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (--_left == 0)
                _cancellation?.Cancel();
            if (offset >= file.Length)
                return 0;
            int count = (int)Math.Min(destination.Length, file.Length - offset);
            file.AsSpan((int)offset, count).CopyTo(destination);
            return count;
        }

        public void Dispose() { }
    }
}
