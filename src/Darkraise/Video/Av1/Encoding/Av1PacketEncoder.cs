using Darkraise.Imaging.Codecs;
using Darkraise.Media;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>Encodes the packets of a track of AV1.</summary>
internal sealed class Av1PacketEncoder(Av1EncoderOptions options, int width, int height)
    : VideoPacketEncoder(options, MediaCodecs.Av1, width, height, options.BitDepth, Describe(options, width, height))
{
    // How many pictures a second players are told to be ready for: the times of later pictures are not known yet.
    private const double Rate = 60;

    private Av1VideoEncoder? _encoder;

    private protected override (int Width, int Height)[] PlaneSizes
    {
        get
        {
            (int across, int down) = Av1VideoFrameEncoder.SizeOf(Track.Width, Track.Height);
            return [(across, down), (across / 2, down / 2), (across / 2, down / 2)];
        }
    }

    private static byte[]? Describe(Av1EncoderOptions options, int width, int height) =>
        options.Color is null
            ? null
            : new Av1StreamWriter(width, height, options.BitDepth, options.Color, Rate, options.BitRate ?? 0).MakeConfiguration();

    private protected override void Begin(CicpColour color) =>
        _encoder = new Av1VideoEncoder(
            Track.Width,
            Track.Height,
            options.BitDepth,
            color,
            Rate,
            options.Effort == VideoEncodeEffort.Fast ? Av1SearchDepth.Fast : new Av1SearchDepth(),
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
                Strength = 0.6,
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
