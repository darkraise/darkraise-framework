using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Pixels;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Video.Hevc;

/// <summary>
/// Turns on the decoding of HEVC, which is also called H.265. Nothing decodes it as video unless a host calls this, because HEVC is
/// under patents in many countries, and whoever distributes a decoder has to see to the licences.
/// </summary>
public static class HevcVideo
{
    private static readonly VideoDecoderFactory s_create = Create;

    /// <summary>The same options, with which HEVC is decoded too.</summary>
    /// <param name="options">The options.</param>
    /// <returns>The new options.</returns>
    public static VideoDecodeOptions WithHevc(this VideoDecodeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with { CreateHevc = s_create };
    }

    private static VideoPacketDecoder Create(MediaTrack track, VideoDecodeOptions options) =>
        new UnitPacketDecoder(
            "HEVC",
            track,
            options,
            HevcConfig.LengthSizeOf(track.CodecData.Span),
            HevcConfig.SetsOf,
            first => HevcConfig.KindOf(first) is HevcConfig.SequenceSet or HevcConfig.PictureSet,
            show => new HevcVideoDecoder(options.Limits, options.ThreadCount, frame => show(MakeFrame(frame)))
        );

    internal static VideoFrame MakeFrame(HevcFrame frame)
    {
        HevcSps sequence = frame.Picture.Sps;
        return new VideoFrame(
            frame.Samples,
            sequence.Width - sequence.CropLeft - sequence.CropRight,
            sequence.Height - sequence.CropTop - sequence.CropBottom,
            sequence.BitDepthLuma,
            sequence.ChromaFormatIdc == 0 ? ChromaFormat.Monochrome : ChromaFormat.Yuv420,
            ColorOf(sequence.Vui)
        )
        {
            CropLeft = sequence.CropLeft,
            CropTop = sequence.CropTop,
            Time = frame.Time,
            Duration = frame.Duration,
            IsKey = frame.IsKey,
        };
    }

    private static CicpColour? ColorOf(HevcVui? told)
    {
        const int Untold = 2;
        if (told is { ColourDescriptionPresent: true })
            return new CicpColour(
                told.ColourPrimaries,
                told.TransferCharacteristics,
                told.MatrixCoefficients,
                told.VideoFullRange
            );
        return told is { VideoFullRange: true } ? new CicpColour(Untold, Untold, Untold, true) : null;
    }
}
