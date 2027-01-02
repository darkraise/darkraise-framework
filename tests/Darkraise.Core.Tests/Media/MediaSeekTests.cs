using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.Tests.Media;

public sealed class MediaSeekTests
{
    private const double Seconds = 8;

    [Fact]
    public void Packets_last_as_long_when_they_are_read_again()
    {
        byte[] file = SampleTracks.Write(MediaFormat.Matroska, null, SampleTracks.Create(MediaCodecs.Vorbis));
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        long[] durations = [.. MediaRoundTripTests.ReadAll(reader).Select(packet => packet.Duration)];

        reader.Seek(TimeSpan.Zero);

        Assert.Equal(durations, MediaRoundTripTests.ReadAll(reader).Select(packet => packet.Duration));
    }

    [Theory]
    [InlineData(MediaFormat.Mp4, false, MediaCodecs.H264, MediaCodecs.Aac)]
    [InlineData(MediaFormat.Mp4, true, MediaCodecs.H264, MediaCodecs.Aac)]
    [InlineData(MediaFormat.Matroska, false, MediaCodecs.H264, MediaCodecs.Aac)]
    [InlineData(MediaFormat.Matroska, false, MediaCodecs.Vp9, MediaCodecs.Opus)]
    [InlineData(MediaFormat.MpegTs, false, MediaCodecs.H264, MediaCodecs.Aac)]
    public void Reading_goes_on_with_the_key_picture_before_and_its_sound(
        MediaFormat format,
        bool isFragmented,
        string video,
        string sound
    )
    {
        byte[] file = SampleTracks.Write(
            format,
            new MediaWriteOptions { IsFragmented = isFragmented },
            SampleTracks.Create(video, Seconds),
            SampleTracks.Create(sound, Seconds)
        );
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        List<MediaPacket> all = MediaRoundTripTests.ReadAll(reader);
        List<MediaPacket> pictures = [.. all.Where(packet => packet.Track == 0)],
            sounds = [.. all.Where(packet => packet.Track == 1)];

        foreach (double seconds in (double[])[3.3, 0, 7.99, 0.39, 0.4, 2.8, 100, 0])
        {
            reader.Seek(TimeSpan.FromSeconds(seconds));
            List<MediaPacket> found = MediaRoundTripTests.ReadAll(reader);

            int at = pictures.FindLastIndex(packet => packet.IsKey && Second(reader, packet) <= seconds + 0.0001),
                first = at == 0
                    ? 0
                    : sounds.FindIndex(packet => EndSecond(reader, packet) > Second(reader, pictures[at]) + 0.0001);
            Assert.Equal(Times(pictures.Skip(at)), Times(found.Where(packet => packet.Track == 0)));
            // Of the sound there may be one packet more or less by the rounding of times, but none of what is heard is missing.
            int count = found.Count(packet => packet.Track == 1);
            Assert.InRange(count, sounds.Count - first, sounds.Count - first + 1);
            Assert.Equal(Times(sounds.TakeLast(count)), Times(found.Where(packet => packet.Track == 1)));
        }
    }

    [Theory]
    [InlineData(MediaFormat.Mp4, MediaCodecs.Aac)]
    [InlineData(MediaFormat.Mp4, MediaCodecs.PcmLittleEndian)]
    [InlineData(MediaFormat.Matroska, MediaCodecs.Mp3)]
    [InlineData(MediaFormat.MpegTs, MediaCodecs.Ac3)]
    [InlineData(MediaFormat.Ogg, MediaCodecs.Opus)]
    [InlineData(MediaFormat.Ogg, MediaCodecs.Vorbis)]
    [InlineData(MediaFormat.Ogg, MediaCodecs.Flac)]
    [InlineData(MediaFormat.Ivf, MediaCodecs.Vp8)]
    [InlineData(MediaFormat.Adts, MediaCodecs.Aac)]
    public void A_single_track_goes_on_with_what_is_heard_or_seen_at_the_time(MediaFormat format, string codec)
    {
        SampleTrack track = SampleTracks.Create(codec, Seconds);
        byte[] file = format == MediaFormat.Adts ? SampleTracks.WriteAdts(track) : SampleTracks.Write(format, null, track);
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        List<MediaPacket> all = MediaRoundTripTests.ReadAll(reader);

        foreach (double seconds in (double[])[3.3, 0, 7.9, 1.25, 5, 100, 0])
        {
            reader.Seek(TimeSpan.FromSeconds(seconds));
            List<MediaPacket> found = MediaRoundTripTests.ReadAll(reader);

            Assert.NotEmpty(found);
            Assert.Equal(Times(all.TakeLast(found.Count)), Times(found));
            if (seconds < Seconds)
            {
                Assert.True(Second(reader, found[0]) <= seconds, $"{Second(reader, found[0])} is after {seconds}");
                if (found[0].Time > all[0].Time && reader.Tracks[0].Kind == MediaKind.Audio)
                    Assert.InRange(EndSecond(reader, found[0]), seconds - 0.001, seconds + 0.2);
            }
        }
    }

    [Fact]
    public void Tracks_that_are_not_selected_are_not_read()
    {
        byte[] file = SampleTracks.Write(
            MediaFormat.Matroska,
            null,
            SampleTracks.Create(MediaCodecs.Vp8, Seconds),
            SampleTracks.Create(MediaCodecs.Aac, Seconds),
            SampleTracks.Create(MediaCodecs.SubRip, Seconds)
        );
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));

        reader.SelectTracks(1);
        Assert.All(MediaRoundTripTests.ReadAll(reader), packet => Assert.Equal(1, packet.Track));
        reader.Seek(TimeSpan.FromSeconds(4));
        List<MediaPacket> found = MediaRoundTripTests.ReadAll(reader);

        Assert.All(found, packet => Assert.Equal(1, packet.Track));
        Assert.InRange(Second(reader, found[0]), 3.97, 4);
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.SelectTracks(3));
    }

    private static double Second(MediaReader reader, in MediaPacket packet) =>
        reader.Tracks[packet.Track].TimeBase.ToTimeSpan(packet.Time).TotalSeconds;

    private static double EndSecond(MediaReader reader, in MediaPacket packet) =>
        reader.Tracks[packet.Track].TimeBase.ToTimeSpan(packet.Time + packet.Duration).TotalSeconds;

    private static string Times(IEnumerable<MediaPacket> packets) =>
        string.Join(' ', packets.Select(packet => $"{packet.Time}/{packet.DecodeTime}/{packet.Data.Length}"));
}
