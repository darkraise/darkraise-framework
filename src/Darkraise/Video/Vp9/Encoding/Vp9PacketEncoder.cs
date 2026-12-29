using Darkraise.Imaging.Codecs;
using Darkraise.Media;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Encodes the packets of a track of VP9.</summary>
internal sealed class Vp9PacketEncoder(Vp9EncoderOptions options, int width, int height)
    : VideoPacketEncoder(options, MediaCodecs.Vp9, width, height, options.BitDepth)
{
    private Vp9VideoEncoder? _encoder;

    private protected override (int Width, int Height)[] PlaneSizes
    {
        get
        {
            ((int, int) bright, (int, int) color) = Vp9FrameEncoder.SizesOf(Track.Width, Track.Height);
            return [bright, color, color];
        }
    }

    private protected override void Begin(CicpColour color) =>
        _encoder = new Vp9VideoEncoder(
            Track.Width,
            Track.Height,
            new Vp9Format(options.BitDepth, true, true),
            color,
            options.Effort == VideoEncodeEffort.Fast ? Vp9SearchDepth.Fast : new Vp9SearchDepth(),
            new GroupSettings
            {
                // Step 0 would be for pictures that are kept exactly.
                Step = Math.Clamp(255 - (int)Math.Round(options.Quality * 2.55), 1, 255),
                BitsPerSecond = options.BitRate ?? 0,
                KeyInterval = Math.Max(Unit.FromTimeSpan(options.KeyInterval), 1),
                KeyEvery = Unit.FromTimeSpan(options.KeyEvery),
                Stopping = options.Stopping,
                Second = Unit.Denominator,
                Threads = options.ThreadCount,
            }
        );

    private protected override void Encode(Picture<ushort> picture, long time, long duration)
    {
        _encoder!.Add(picture, time, duration);
        Drain();
    }

    private protected override void EncodeLast()
    {
        _encoder?.Finish();
        Drain();
        _encoder = null;
    }

    private void Drain()
    {
        while (_encoder is not null && _encoder.TryTake(out EncodedPacket packet))
            Add(packet);
    }
}
