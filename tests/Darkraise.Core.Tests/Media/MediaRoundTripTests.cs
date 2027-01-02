using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Mp4;

namespace Darkraise.Tests.Media;

public sealed class MediaRoundTripTests
{
    public static TheoryData<MediaFormat, bool, string> Held
    {
        get
        {
            var data = new TheoryData<MediaFormat, bool, string>();
            foreach (MediaFormat format in Enum.GetValues<MediaFormat>())
            {
                foreach (string codec in SampleTracks.Codecs)
                {
                    if (!MediaWriter.CanHold(format, SampleTracks.Create(codec).Track))
                        continue;
                    data.Add(format, false, codec);
                    if (format == MediaFormat.Mp4 && !codec.StartsWith("pcm", StringComparison.Ordinal))
                        data.Add(format, true, codec);
                }
            }

            return data;
        }
    }

    [Fact]
    public void Each_container_holds_the_codecs_that_it_is_made_for()
    {
        string[] held =
        [
            .. Enum.GetValues<MediaFormat>()
                .Select(format =>
                    $"{format}: "
                    + string.Join(
                        ' ',
                        SampleTracks.Codecs.Where(codec => !MediaWriter.CanHold(format, SampleTracks.Create(codec).Track))
                    )
                ),
        ];

        Assert.Equal(
            [
                "Mp4: subrip ass",
                "Matroska: mov_text",
                "MpegTs: av1 vp8 vp9 mjpeg vorbis flac alac pcm_le pcm_be pcm_float subrip webvtt ass mov_text",
                "Ogg: h264 hevc av1 vp8 vp9 mpeg4 mpeg2video mjpeg aac mp3 alac ac3 eac3 pcm_le pcm_be pcm_float subrip webvtt ass "
                    + "mov_text",
                "Ivf: h264 hevc mpeg4 mpeg2video mjpeg aac mp3 opus vorbis flac alac ac3 eac3 pcm_le pcm_be pcm_float subrip webvtt "
                    + "ass mov_text",
                "Adts: " + string.Join(' ', SampleTracks.Codecs),
            ],
            held
        );
    }

    [Theory]
    [MemberData(nameof(Held))]
    public void A_track_is_read_as_it_was_written(MediaFormat format, bool isFragmented, string codec)
    {
        SampleTrack sample = SampleTracks.Create(codec);
        byte[] file = SampleTracks.Write(format, new MediaWriteOptions { IsFragmented = isFragmented }, sample);

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));

        Assert.Equal(format, reader.Format);
        MediaTrack track = Assert.Single(reader.Tracks);
        Assert.Equal((sample.Track.Kind, codec), (track.Kind, track.Codec));
        Assert.Equal((sample.Track.Width, sample.Track.Height), (track.Width, track.Height));
        Assert.Equal((sample.Track.SampleRate, sample.Track.Channels), (track.SampleRate, track.Channels));
        List<MediaPacket> packets = ReadAll(reader);
        if (codec is not (MediaCodecs.PcmLittleEndian or MediaCodecs.PcmBigEndian or MediaCodecs.PcmFloat))
            AssertSame(sample, track, packets, format);
        else
            Assert.Equal(Join(sample.Packets), Join(packets));
    }

    [Theory]
    [InlineData(MediaFormat.Mp4, false)]
    [InlineData(MediaFormat.Mp4, true)]
    [InlineData(MediaFormat.Matroska, false)]
    [InlineData(MediaFormat.MpegTs, false)]
    public void Tracks_keep_their_times_beside_each_other(MediaFormat format, bool isFragmented)
    {
        SampleTrack[] samples = [SampleTracks.Create(MediaCodecs.H264, 5), SampleTracks.Create(MediaCodecs.Aac, 5)];
        byte[] file = SampleTracks.Write(format, new MediaWriteOptions { IsFragmented = isFragmented }, samples);

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        List<MediaPacket> packets = ReadAll(reader);

        Assert.Equal(samples.Select(sample => sample.Track.Codec), reader.Tracks.Select(track => track.Codec));
        for (int i = 0; i < samples.Length; i++)
            AssertSame(samples[i], reader.Tracks[i], [.. packets.Where(packet => packet.Track == i)], format);
        Assert.InRange(reader.Duration!.Value.TotalSeconds, 4.9, 5.3);
    }

    // The last picture that is decoded is not the last one that is shown.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_lasts_until_its_last_picture_has_been_shown(bool isFragmented)
    {
        SampleTrack sample = SampleTracks.Create(MediaCodecs.Hevc, 2.8);
        byte[] file = SampleTracks.Write(MediaFormat.Mp4, new MediaWriteOptions { IsFragmented = isFragmented }, sample);

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));

        TimeSpan end = sample.Track.TimeBase.ToTimeSpan(sample.Packets.Max(packet => packet.Time + packet.Duration));
        Assert.InRange((reader.Duration!.Value - end).TotalSeconds, -0.001, 0.001);
    }

    [Theory]
    [InlineData(MediaCodecs.H264, false)]
    [InlineData(MediaCodecs.H264, true)]
    [InlineData(MediaCodecs.Vp9, false)]
    [InlineData(MediaCodecs.Vp9, true)]
    public void A_pause_belongs_to_the_picture_that_is_shown_before_it(string codec, bool isFragmented)
    {
        const int Pictures = 30,
            Usual = 40,
            Pause = 10_000;
        for (int pause = 1; pause <= Pictures; pause++)
        {
            SampleTrack sample = Pausing(SampleTracks.Create(codec, 1.2), pause, Usual, Pause);
            Assert.Equal(Pictures, sample.Packets.Count);
            byte[] file = SampleTracks.Write(MediaFormat.Mp4, new MediaWriteOptions { IsFragmented = isFragmented }, sample);

            using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
            List<MediaPacket> packets = [.. ReadAll(reader).OrderBy(packet => packet.Time)];

            string where = $"The pause stands before picture {pause}.";
            long[] times = [.. packets.Select(packet => packet.Time)],
                ends = [.. packets.Select(packet => packet.Time + packet.Duration)];
            // Fragments do not tell of a picture that is shown last how long it lasts, unless it is decoded last.
            if (!isFragmented || codec == MediaCodecs.Vp9)
                Assert.True(times[1..].Append(Usual * Pictures + Pause - Usual).SequenceEqual(ends), where);
            else
                Assert.True(times[1..].Zip(ends).All(pair => pair.Second <= pair.First), where);
            if (isFragmented && pause == Pictures && codec == MediaCodecs.H264)
                continue;
            Assert.True(ends[^1] == Usual * Pictures + Pause - Usual, $"{where} The last picture ends at {ends[^1]}.");
            Assert.True(
                Math.Abs((reader.Duration!.Value - reader.Tracks[0].TimeBase.ToTimeSpan(ends[^1])).TotalSeconds) < 0.002,
                $"{where} The file lasts {reader.Duration}."
            );
        }
    }

    [Theory]
    [InlineData(MediaCodecs.H264, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Hevc, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.H264, MediaFormat.Matroska)]
    [InlineData(MediaCodecs.Vp9, MediaFormat.Mp4)]
    public void The_samples_of_a_fragment_last_until_the_next_one_begins(string codec, MediaFormat format)
    {
        SampleTrack video = Uneven(SampleTracks.Create(codec, 4)),
            sound = SampleTracks.Create(MediaCodecs.Opus, 4);
        // Sound with pauses, of which some stand between two fragments. Matroska does not tell of a pause before it has passed.
        if (format == MediaFormat.Mp4)
            sound = sound with { Packets = [.. sound.Packets.Where((_, i) => i % 5 != 3)] };
        using MediaReader source = MediaReader.Open(ByteSource.FromMemory(SampleTracks.Write(format, null, video, sound)));
        using var output = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(
            output,
            MediaFormat.Mp4,
            new MediaWriteOptions { IsFragmented = true, FragmentDuration = TimeSpan.FromSeconds(0.3) }
        );
        writer.CopyFrom(source);
        writer.Finish();

        byte[] file = output.ToArray();
        AssertAddsUp(file, 1, video.Packets.Count);
        AssertAddsUp(file, 2, sound.Packets.Count);
        using MediaReader copy = MediaReader.Open(ByteSource.FromMemory(file));
        copy.SelectTracks(0);
        Assert.Equal(
            video.Packets.Select(packet => (packet.Time, packet.IsKey, packet.Data.Length)),
            ReadAll(copy).Select(packet => (packet.Time, packet.IsKey, packet.Data.Length))
        );
    }

    /// <summary>Checks that each fragment of a track begins where the samples of the one before it end.</summary>
    internal static void AssertAddsUp(byte[] file, uint track, int samples)
    {
        long? end = null;
        int fragments = 0,
            count = 0;
        var defaults = new Dictionary<uint, Mp4FragmentDefaults>();
        var boxes = new Mp4Boxes(file);
        while (boxes.TryRead(out string type, out ReadOnlySpan<byte> content))
        {
            if (type != "moof" || Mp4Fragment.Read(content, 0, defaults).Find(run => run.Track == track) is not { } own)
                continue;
            if (end is not null)
                Assert.True(end == own.Start, $"Fragment {fragments} of track {track} begins at {own.Start}, not at {end}.");
            end = own.Start + own.Samples[^1].DecodeTime + own.Samples[^1].Duration;
            fragments++;
            count += own.Samples.Count;
        }

        Assert.InRange(fragments, 2, int.MaxValue);
        Assert.Equal(samples, count);
    }

    /// <summary>Each picture of the track is shown for another time than the one before it.</summary>
    internal static SampleTrack Uneven(SampleTrack sample)
    {
        const long Usual = 40;
        int depth = sample.Packets.Max(packet => (int)((packet.Time - packet.DecodeTime) / Usual)) > 0 ? 2 : 0;
        return sample with
        {
            Packets =
            [
                .. sample.Packets.Select(
                    (packet, i) =>
                    {
                        long place = packet.Time / Usual;
                        return packet with
                        {
                            Time = TimeOf(place),
                            DecodeTime = i < depth ? (i - depth) * Usual : TimeOf(i - depth),
                            Duration = TimeOf(place + 1) - TimeOf(place),
                        };
                    }
                ),
            ],
        };

        static long TimeOf(long place) => place * Usual + (place == 0 ? 0 : place * place % 7 * 5);
    }

    // One picture of the track is shown much longer than the others. They are decoded as encoders do it: when a picture is shown
    // that stands a fixed number of places before.
    private static SampleTrack Pausing(SampleTrack sample, int pause, long usual, long longer)
    {
        int depth = sample.Packets.Max(packet => (int)((packet.Time - packet.DecodeTime) / usual)) > 0 ? 1 : 0;
        return sample with
        {
            Packets =
            [
                .. sample.Packets.Select(
                    (packet, i) =>
                    {
                        long place = packet.Time / usual;
                        return packet with
                        {
                            Time = TimeOf(place),
                            DecodeTime = i < depth ? (i - depth) * usual : TimeOf(i - depth),
                            Duration = TimeOf(place + 1) - TimeOf(place),
                        };
                    }
                ),
            ],
        };

        long TimeOf(long place) => place * usual + (place >= pause ? longer - usual : 0);
    }

    [Theory]
    [InlineData(MediaFormat.Mp4)]
    [InlineData(MediaFormat.Matroska)]
    public void What_is_said_of_a_track_is_kept(MediaFormat format)
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264),
            sound = SampleTracks.Create(MediaCodecs.Aac);
        byte[] file = SampleTracks.Write(
            format,
            null,
            video with
            {
                Track = video.Track with { Rotation = 90, Color = new MediaColor(9, 16, 9, true) },
            },
            sound with
            {
                Track = sound.Track with { Language = "vie", Name = "L\u1EDDi b\u00ECnh", IsDefault = false },
            }
        );

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));

        Assert.Equal(90, reader.Tracks[0].Rotation);
        Assert.Equal(new MediaColor(9, 16, 9, true), reader.Tracks[0].Color);
        Assert.Null(reader.Tracks[1].Color);
        Assert.Equal(
            ("vie", "L\u1EDDi b\u00ECnh", false),
            (reader.Tracks[1].Language, reader.Tracks[1].Name, reader.Tracks[1].IsDefault)
        );
    }

    [Theory]
    [InlineData(MediaFormat.Mp4)]
    [InlineData(MediaFormat.Matroska)]
    [InlineData(MediaFormat.MpegTs)]
    public void A_file_is_copied_through_every_container_and_stays_the_same(MediaFormat format)
    {
        byte[] file = SampleTracks.Write(
            MediaFormat.Matroska,
            null,
            SampleTracks.Create(MediaCodecs.Hevc),
            SampleTracks.Create(MediaCodecs.Ac3),
            SampleTracks.Create(MediaCodecs.Ass)
        );
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        using var stream = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(stream, format))
        {
            IReadOnlyList<MediaTrack> left = writer.CopyFrom(reader);
            writer.Finish();
            Assert.Equal(format == MediaFormat.Matroska ? [] : [MediaCodecs.Ass], left.Select(track => track.Codec));
        }

        using MediaReader copy = MediaReader.Open(ByteSource.FromMemory(stream.ToArray()));
        List<MediaPacket> packets = ReadAll(copy);
        AssertSame(
            SampleTracks.Create(MediaCodecs.Hevc),
            copy.Tracks[0],
            [.. packets.Where(packet => packet.Track == 0)],
            format
        );
        AssertSame(SampleTracks.Create(MediaCodecs.Ac3), copy.Tracks[1], [.. packets.Where(packet => packet.Track == 1)], format);
    }

    [Fact]
    public void Fragments_need_no_stream_that_can_seek()
    {
        using var stream = new OneWayStream();
        using (MediaWriter writer = MediaWriter.Create(stream, MediaFormat.Mp4, new MediaWriteOptions { IsFragmented = true }))
        {
            SampleTrack sample = SampleTracks.Create(MediaCodecs.H264, 6);
            writer.AddTrack(sample.Track);
            foreach (MediaPacket packet in sample.Packets)
                writer.Write(packet);
            Assert.True(stream.Written > 0, "Nothing was written before the end.");
            writer.Finish();
        }

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(stream.ToArray()));
        Assert.Equal(150, ReadAll(reader).Count);
        Assert.Throws<ArgumentException>(() => MediaWriter.Create(stream, MediaFormat.Mp4));
    }

    internal static List<MediaPacket> ReadAll(MediaReader reader)
    {
        var packets = new List<MediaPacket>();
        while (reader.TryRead(out MediaPacket packet))
            packets.Add(packet);
        return packets;
    }

    internal static void AssertSame(SampleTrack sample, MediaTrack track, IReadOnlyList<MediaPacket> packets, MediaFormat format)
    {
        // Matroska tells times in thousandths of a second, and a transport stream in 90,000 parts.
        double most = format == MediaFormat.Matroska ? 1.001 : 0.012;
        Assert.Equal(sample.Packets.Count, packets.Count);
        for (int i = 0; i < packets.Count; i++)
        {
            MediaPacket expected = sample.Packets[i],
                packet = packets[i];
            string where = $"{sample.Track.Codec} in {format}, packet {i}";
            AssertNear(expected.Time, packet.Time, "is shown", i);
            // The order is found again, but not how much earlier than needed something was decoded.
            if (format != MediaFormat.Matroska)
                AssertNear(expected.DecodeTime, packet.DecodeTime, "is decoded", i);
            Assert.True(packet.DecodeTime <= packet.Time, where);
            if (packet.Duration != 0 || sample.Track.Kind != MediaKind.Video)
                AssertNear(expected.Duration, packet.Duration, "lasts", i);
            Assert.True(expected.IsKey == packet.IsKey, $"{where}: is a key {packet.IsKey}");
            ReadOnlySpan<byte> data = packet.Data.Span;
            // A transport stream repeats before a key what a decoder needs.
            if (format == MediaFormat.MpegTs && expected.IsKey && sample.Track.Kind == MediaKind.Video)
                data = data[^expected.Data.Length..];
            Assert.True(expected.Data.Span.SequenceEqual(data), $"{where}: has other bytes");
        }

        void AssertNear(long one, long other, string what, int i)
        {
            double expected = sample.Track.TimeBase.ToTimeSpan(one).TotalMilliseconds,
                found = track.TimeBase.ToTimeSpan(other).TotalMilliseconds;
            Assert.True(
                Math.Abs(expected - found) <= most,
                $"{sample.Track.Codec} in {format}, packet {i} {what} {found} ms and not {expected}"
            );
        }
    }

    private static byte[] Join(IReadOnlyList<MediaPacket> packets) => [.. packets.SelectMany(packet => packet.Data.ToArray())];

    private sealed class OneWayStream : MemoryStream
    {
        internal long Written => base.Length;

        public override bool CanSeek => false;

        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
    }
}
