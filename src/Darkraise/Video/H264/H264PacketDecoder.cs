using Darkraise.Imaging.Pixels;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Video.H264;

/// <summary>Puts the decoder of H.264 behind that of packets.</summary>
internal static class H264PacketDecoder
{
    internal static VideoPacketDecoder Create(MediaTrack track, VideoDecodeOptions options) =>
        new UnitPacketDecoder(
            "H.264",
            track,
            options,
            H264Config.LengthSizeOf(track.CodecData.Span),
            H264Config.SetsOf,
            first => H264Config.KindOf(first) is H264Config.SequenceSet or H264Config.PictureSet,
            show => new H264Decoder(options.Limits, options.ThreadCount, (frame, sequence) => show(MakeFrame(frame, sequence)))
        );

    internal static VideoFrame MakeFrame(H264Frame frame, H264Sequence sequence) =>
        new(
            frame.Samples!,
            sequence.Width,
            sequence.Height,
            sequence.Depth,
            sequence.Chroma switch
            {
                0 => ChromaFormat.Monochrome,
                1 => ChromaFormat.Yuv420,
                2 => ChromaFormat.Yuv422,
                _ => ChromaFormat.Yuv444,
            },
            sequence.Color
        )
        {
            CropLeft = sequence.CropLeft,
            CropTop = sequence.CropTop,
            Time = frame.Time,
            Duration = frame.Duration,
            IsKey = frame.IsKey,
        };
}
