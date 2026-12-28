using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Streaming;
using Darkraise.Tests.Media;

namespace Darkraise.AotTests.Modules;

internal static class MediaChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Media", "A file is copied through every container", Copy));
        checks.Add(new("Media/Streaming", "A file is packaged for HLS and DASH", Package));
    }

    private static void Package(CheckContext context)
    {
        byte[] file = SampleTracks.Write(
            MediaFormat.Matroska,
            null,
            SampleTracks.Create(MediaCodecs.Av1, 6),
            SampleTracks.Create(MediaCodecs.Opus, 6),
            SampleTracks.Create(MediaCodecs.SubRip, 6)
        );
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        var files = new SortedSet<string>(StringComparer.Ordinal);
        StreamPackage package = StreamPackager.Write(
            [reader],
            name =>
            {
                files.Add(name);
                return new MemoryStream();
            },
            new StreamPackageOptions { SegmentDuration = TimeSpan.FromSeconds(2) }
        );
        string codecs = string.Join(' ', package.Renditions.Select(one => $"{one.Codec}:{one.SegmentCount}"));
        context.Require(codecs == "av01.0.00M.08:3 opus:3 wvtt:1", codecs);
        context.Require(files.Count == 14 && files.Contains("main.mpd"), string.Join(' ', files));
    }

    private static void Copy(CheckContext context)
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264),
            sound = SampleTracks.Create(MediaCodecs.Opus);
        byte[] file = SampleTracks.Write(MediaFormat.Mp4, null, video, sound);
        foreach (
            MediaFormat format in (MediaFormat[])[MediaFormat.Matroska, MediaFormat.MpegTs, MediaFormat.Mp4, MediaFormat.Ogg]
        )
        {
            using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
            using var stream = new MemoryStream();
            using MediaWriter writer = MediaWriter.Create(stream, format);
            writer.CopyFrom(reader);
            writer.Finish();
            file = stream.ToArray();
        }

        using MediaReader last = MediaReader.Open(ByteSource.FromMemory(file));
        last.Seek(TimeSpan.FromSeconds(1));
        int count = 0;
        while (last.TryRead(out _))
            count++;
        context.Require(
            last.Format == MediaFormat.Ogg && last.Tracks.Count == 1,
            $"{last.Format} with {last.Tracks.Count} tracks"
        );
        context.Require(count is > 40 and < 60, $"read {count} packets");
    }
}
