using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Tests.Media;

namespace Darkraise.AotTests.Modules;

internal static class MediaChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Media", "A file is copied through every container", Copy));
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
