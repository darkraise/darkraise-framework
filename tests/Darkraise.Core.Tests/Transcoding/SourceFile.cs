using Darkraise.Audio.Encoders;
using Darkraise.Media;
using Darkraise.Tests.Video.Encoders;
using Darkraise.Video;
using Darkraise.Video.Encoders;

namespace Darkraise.Tests.Transcoding;

/// <summary>Makes small media files with pictures that move and tones.</summary>
internal static class SourceFile
{
    internal const int SampleRate = 48_000;

    /// <summary>Makes a file of VP9, Opus and WebVTT.</summary>
    /// <param name="pictures">How many pictures it has, of which 25 are shown in a second; a new scene begins in the middle.</param>
    /// <param name="start">When the video and the tones begin, as in what was cut out of something longer.</param>
    /// <param name="languages">A tone for each.</param>
    internal static byte[] Create(
        int pictures,
        int width = 96,
        int height = 64,
        int rotation = 0,
        MediaFormat format = MediaFormat.Matroska,
        bool hasText = false,
        double start = 0,
        params string[] languages
    )
    {
        const double Rate = 25;
        var all = new List<(MediaTrack Track, List<MediaPacket> Packets)>();
        if (pictures > 0)
        {
            VideoPacketEncoder encoder = VideoPacketEncoder.Create(
                new Vp9EncoderOptions { Effort = VideoEncodeEffort.Fast, Quality = 90 },
                width,
                height
            );
            for (int i = 0; i < pictures; i++)
            {
                using VideoFrame frame = MovingPictures.MakeFrame(width, height, i, Rate, scene: i < pictures / 2 ? 0 : 1);
                encoder.Write(frame);
            }

            encoder.Finish();
            var packets = new List<MediaPacket>();
            while (encoder.TryTake(out MediaPacket packet))
                packets.Add(packet);
            all.Add((encoder.Track with { Rotation = rotation, Name = "film" }, packets));
        }

        double seconds = Math.Max(pictures / Rate, 1);
        foreach (string language in languages)
        {
            AudioPacketEncoder encoder = AudioPacketEncoder.Create(new OpusEncoderOptions(), SampleRate, 2);
            encoder.Write(Tone(seconds, 440, 2));
            encoder.Finish();
            var packets = new List<MediaPacket>();
            while (encoder.TryTake(out MediaPacket packet))
                packets.Add(packet);
            all.Add((encoder.Track with { Language = language }, packets));
        }

        if (hasText)
        {
            var track = new MediaTrack
            {
                Kind = MediaKind.Text,
                Codec = MediaCodecs.SubRip,
                TimeBase = MediaTimeBase.PerSecond(1000),
                Language = "eng",
            };
            all.Add((track, [new MediaPacket(0, 200, 200, 300, true, "Hello"u8.ToArray())]));
        }

        using var stream = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(
            stream,
            format,
            new MediaWriteOptions { IsFragmented = start > 0 && format == MediaFormat.Mp4 }
        );
        foreach ((MediaTrack track, _) in all)
            writer.AddTrack(track);
        IEnumerable<MediaPacket> ordered = all.SelectMany(
                (one, i) =>
                    one.Packets.Select(packet =>
                    {
                        long late = one.Track.TimeBase.FromTimeSpan(TimeSpan.FromSeconds(start));
                        MediaPacket own = packet with
                        {
                            Track = i,
                            Time = packet.Time + late,
                            DecodeTime = packet.DecodeTime + late,
                        };
                        return (Time: one.Track.TimeBase.ToTimeSpan(own.DecodeTime), Packet: own);
                    })
            )
            .OrderBy(one => one.Time)
            .Select(one => one.Packet);
        foreach (MediaPacket packet in ordered)
            writer.Write(packet);
        writer.Finish();
        return stream.ToArray();
    }

    internal static float[] Tone(double seconds, double frequency, int channels)
    {
        float[] samples = new float[(int)(seconds * SampleRate) * channels];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (float)(0.4 * Math.Sin(2 * Math.PI * frequency * (i / channels) / SampleRate));
        return samples;
    }
}
