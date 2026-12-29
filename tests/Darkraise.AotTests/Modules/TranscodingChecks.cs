using Darkraise.Audio.Encoders;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Streaming;
using Darkraise.Tests.Transcoding;
using Darkraise.Transcoding;
using Darkraise.Video.Encoders;

namespace Darkraise.AotTests.Modules;

internal static class TranscodingChecks
{
    internal static void Register(List<Check> checks) =>
        checks.Add(new("Transcoding", "A file is converted, and becomes a ladder", Transcode));

    private static void Transcode(CheckContext context)
    {
        byte[] source = SourceFile.Create(50, languages: ["eng"]);
        var video = new VideoConversion(new Vp9EncoderOptions { Effort = VideoEncodeEffort.Fast }) { MaxHeight = 32 };
        var sound = new AudioConversion(new FlacEncoderOptions()) { MaxChannels = 1 };
        using var file = new MemoryStream();
        TranscodeReport report = MediaTranscoder.Convert(
            ByteSource.FromMemory(source),
            file,
            MediaFormat.Mp4,
            new TranscodeOptions { Video = video, Audio = sound }
        );
        string tracks = string.Join(
            ' ',
            report.Tracks.Select(track => $"{track.Codec}:{track.Width}x{track.Height}:{track.Channels}")
        );
        context.Require(tracks == "vp9:48x32:0 flac:0x0:1", tracks);
        context.Require(report.PictureCount == 50, $"there are {report.PictureCount} pictures");

        StreamPackage package = MediaTranscoder.WriteLadder(
            ByteSource.FromMemory(source),
            _ => new MemoryStream(),
            new LadderOptions([video with { MaxHeight = null }, video])
            {
                Package = new StreamPackageOptions { SegmentDuration = TimeSpan.FromSeconds(1) },
            }
        );
        string parts = string.Join(' ', package.Renditions.Select(one => $"{one.Id}:{one.Track.Height}:{one.SegmentCount}"));
        context.Require(parts == "video-1:64:2 video-2:32:2 audio-1:0:2", parts);
    }
}
