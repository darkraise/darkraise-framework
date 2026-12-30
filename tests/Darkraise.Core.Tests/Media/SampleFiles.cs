using Darkraise.Media;

namespace Darkraise.Tests.Media;

/// <summary>A small file of every container.</summary>
internal static class SampleFiles
{
    internal static SortedDictionary<string, byte[]> Create()
    {
        SampleTrack h264 = SampleTracks.Create(MediaCodecs.H264),
            vp9 = SampleTracks.Create(MediaCodecs.Vp9),
            aac = SampleTracks.Create(MediaCodecs.Aac);
        return new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["mp4"] = SampleTracks.Write(MediaFormat.Mp4, null, h264, aac, SampleTracks.Create(MediaCodecs.WebVtt)),
            ["mp4-fragments"] = SampleTracks.Write(
                MediaFormat.Mp4,
                new MediaWriteOptions { IsFragmented = true, FragmentDuration = TimeSpan.FromSeconds(0.5) },
                SampleTracks.Create(MediaCodecs.Hevc),
                SampleTracks.Create(MediaCodecs.Opus)
            ),
            ["mp4-pcm"] = SampleTracks.Write(MediaFormat.Mp4, null, SampleTracks.Create(MediaCodecs.PcmLittleEndian, 0.2)),
            ["matroska"] = SampleTracks.Write(
                MediaFormat.Matroska,
                null,
                vp9,
                SampleTracks.Create(MediaCodecs.Vorbis),
                SampleTracks.Create(MediaCodecs.Ass)
            ),
            ["matroska-order"] = SampleTracks.Write(
                MediaFormat.Matroska,
                null,
                SampleTracks.Create(MediaCodecs.Hevc),
                SampleTracks.Create(MediaCodecs.Flac)
            ),
            ["ts"] = SampleTracks.Write(MediaFormat.MpegTs, null, h264, aac),
            ["ts-more"] = SampleTracks.Write(
                MediaFormat.MpegTs,
                null,
                SampleTracks.Create(MediaCodecs.Hevc),
                SampleTracks.Create(MediaCodecs.Opus, 1),
                SampleTracks.Create(MediaCodecs.Ac3, 1)
            ),
            ["ogg-opus"] = SampleTracks.Write(MediaFormat.Ogg, null, SampleTracks.Create(MediaCodecs.Opus)),
            ["ogg-vorbis"] = SampleTracks.Write(
                MediaFormat.Ogg,
                null,
                SampleTracks.Create(MediaCodecs.Vorbis),
                SampleTracks.Create(MediaCodecs.Flac)
            ),
            ["adts"] = SampleTracks.WriteAdts(aac),
            ["ivf"] = SampleTracks.Write(MediaFormat.Ivf, null, vp9),
        };
    }
}
