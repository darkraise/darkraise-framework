using Darkraise.Imaging.Codecs;
using Darkraise.Media;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>Encodes the packets of a track of HEVC.</summary>
internal sealed class HevcPacketEncoder : VideoPacketEncoder
{
    // How many pictures a second players are told to be ready for: the times of later pictures are not known yet.
    private const double Rate = 60;

    private readonly HevcEncoderOptions _options;
    private readonly HevcStreamWriter _stream;
    private readonly HevcLimits _limits;
    private HevcVideoEncoder? _encoder;

    private HevcPacketEncoder(
        HevcEncoderOptions options,
        HevcStreamWriter stream,
        HevcLimits limits,
        CicpColour color,
        int width,
        int height
    )
        : base(options with { Color = color }, MediaCodecs.Hevc, width, height, options.BitDepth, stream.Configuration) =>
        (_options, _stream, _limits) = (options, stream, limits);

    internal static HevcPacketEncoder Create(HevcEncoderOptions options, int width, int height)
    {
        HevcLimits limits =
            HevcLimits.Find(width, height, Rate, options.BitRate ?? 0)
            ?? throw new ArgumentException($"HEVC has no pictures of {width} x {height} pixels.");
        // The track tells what decoders need before there is a picture.
        CicpColour color = options.Color ?? SourcePictures.ColorOf(null, height);
        var stream = new HevcStreamWriter(
            width,
            height,
            options.BitDepth,
            color,
            limits.Level,
            limits.IsHigh,
            limits.Kept,
            limits.Reordered
        );
        return new HevcPacketEncoder(options, stream, limits, color, width, height);
    }

    private protected override (int Width, int Height)[] PlaneSizes => HevcPictureEncoder.SizesOf(Track.Width, Track.Height);

    private protected override void Begin(CicpColour color) =>
        _encoder = new HevcVideoEncoder(
            _stream,
            _limits,
            Track.Width,
            Track.Height,
            _options.BitDepth,
            _options.Effort == VideoEncodeEffort.Fast ? HevcSearchDepth.Fast : new HevcSearchDepth(),
            new GroupSettings
            {
                Step = Math.Clamp(255 - (int)Math.Round(_options.Quality * 2.55), 1, 255),
                BitsPerSecond = _options.BitRate ?? 0,
                KeyInterval = Math.Max(Unit.FromTimeSpan(_options.KeyInterval), 1),
                KeyEvery = Unit.FromTimeSpan(_options.KeyEvery),
                Stopping = _options.Stopping,
                Second = Unit.Denominator,
                Threads = _options.ThreadCount,
                Strength = 0.5,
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
