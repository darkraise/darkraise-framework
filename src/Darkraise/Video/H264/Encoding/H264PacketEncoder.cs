using Darkraise.Imaging.Codecs;
using Darkraise.Media;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.H264.Encoding;

/// <summary>Encodes the packets of a track of H.264.</summary>
internal sealed class H264PacketEncoder : VideoPacketEncoder
{
    // How many pictures a second players are told to be ready for: the times of later pictures are not known yet.
    private const double Rate = 60;

    private readonly H264EncoderOptions _options;
    private readonly H264StreamWriter _stream;
    private readonly H264Limits _limits;
    private H264VideoEncoder? _encoder;

    private H264PacketEncoder(
        H264EncoderOptions options,
        H264StreamWriter stream,
        H264Limits limits,
        CicpColour color,
        int width,
        int height
    )
        : base(options with { Color = color }, MediaCodecs.H264, width, height, 8, stream.Configuration) =>
        (_options, _stream, _limits) = (options, stream, limits);

    internal static H264PacketEncoder Create(H264EncoderOptions options, int width, int height)
    {
        H264Limits limits =
            H264Limits.Find(width, height, Rate, options.BitRate ?? 0)
            ?? throw new ArgumentException($"H.264 has no pictures of {width} x {height} pixels.");
        // The track tells what decoders need before there is a picture.
        CicpColour color = options.Color ?? SourcePictures.ColorOf(null, height);
        var stream = new H264StreamWriter(width, height, color, limits.Level, limits.Kept, limits.Reordered);
        return new H264PacketEncoder(options, stream, limits, color, width, height);
    }

    private protected override (int Width, int Height)[] PlaneSizes => H264PictureEncoder.SizesOf(Track.Width, Track.Height);

    private protected override void Begin(CicpColour color) =>
        _encoder = new H264VideoEncoder(
            _stream,
            _limits,
            Track.Width,
            Track.Height,
            _options.Effort == VideoEncodeEffort.Fast ? H264SearchDepth.Fast : new H264SearchDepth(),
            new GroupSettings
            {
                Step = Math.Clamp(255 - (int)Math.Round(_options.Quality * 2.55), 1, 255),
                BitsPerSecond = _options.BitRate ?? 0,
                KeyInterval = Math.Max(Unit.FromTimeSpan(_options.KeyInterval), 1),
                KeyEvery = Unit.FromTimeSpan(_options.KeyEvery),
                Stopping = _options.Stopping,
                Second = Unit.Denominator,
                Threads = _options.ThreadCount,
                Strength = 0.45,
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
