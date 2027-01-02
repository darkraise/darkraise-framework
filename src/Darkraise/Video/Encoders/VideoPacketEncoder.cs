using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Media;

namespace Darkraise.Video.Encoders;

/// <summary>
/// Encodes pictures to the packets of one track, for a <see cref="MediaWriter"/>. Pictures are given to <see cref="Write(VideoFrame)"/>
/// or <see cref="Write(PixelBuffer, TimeSpan)"/> in the order in which they are shown; after each one, and after <see cref="Finish"/>,
/// <see cref="TryTake"/> gives the packets that are done, which come some pictures later. One caller at a time uses it.
/// Up to 17 pictures wait in memory, with two bytes a sample: with those that others are made from about 500 MB for 1920 x 1080 pixels.
/// </summary>
public abstract class VideoPacketEncoder
{
    /// <summary>What the times of the packets are counted in.</summary>
    private protected static readonly MediaTimeBase Unit = new(1, 90_000);

    private readonly Queue<MediaPacket> _packets = new();
    private readonly VideoEncoderOptions _options;
    private readonly int _bitDepth;
    private PicturePool<ushort>? _pool;
    private (Picture<ushort> Picture, long Time)? _last;
    private CicpColour? _color;
    private long _lastDuration;
    private bool _isFinished;
    private bool _isBroken;

    private protected VideoPacketEncoder(
        VideoEncoderOptions options,
        string codec,
        int width,
        int height,
        int bitDepth,
        byte[]? codecData = null
    )
    {
        (_options, _bitDepth) = (options, bitDepth);
        Track = new MediaTrack
        {
            Kind = MediaKind.Video,
            Codec = codec,
            TimeBase = Unit,
            Width = width,
            Height = height,
            CodecData = codecData,
            Color = ColorOf(options.Color),
        };
    }

    /// <summary>
    /// The track, as a <see cref="MediaWriter"/> takes it. For AV1 it has <see cref="MediaTrack.CodecData"/> only when
    /// <see cref="VideoEncoderOptions.Color"/> is set; else a file takes it from the first packet. Every codec has
    /// <see cref="MediaTrack.Color"/> only then.
    /// </summary>
    public MediaTrack Track { get; }

    private static MediaColor? ColorOf(CicpColour? color) =>
        color is null ? null : new MediaColor(color.Primaries, color.Transfer, color.Matrix, color.FullRange);

    /// <summary>Makes an encoder.</summary>
    /// <param name="options">The codec and how it encodes.</param>
    /// <param name="width">How many pixels the pictures are wide.</param>
    /// <param name="height">How many pixels they are high.</param>
    /// <exception cref="ArgumentException">The options are out of their ranges, or the codec has no pictures of such a size.</exception>
    public static VideoPacketEncoder Create(VideoEncoderOptions options, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        return options.Create(width, height);
    }

    /// <summary>Encodes the next picture, which is shown at its <see cref="VideoFrame.Time"/>. The frame can be disposed afterwards.</summary>
    /// <remarks>
    /// Frames whose colours have half the rows and columns keep their samples; others are converted. Nothing fits brightness or colours
    /// of HDR to a screen. Frames that say their colours mean something else than those of the video are converted; so is what has
    /// more or fewer rows or columns of colours.
    /// </remarks>
    /// <exception cref="ArgumentException">The frame has another size than the video, or is not shown later than the one before.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Finish"/> has been called, or encoding failed before.</exception>
    /// <exception cref="ObjectDisposedException">The frame was disposed.</exception>
    /// <exception cref="UnsupportedFormatException">The colours have to be converted and are mixed in a way that is rare.</exception>
    public void Write(VideoFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        long time = Check(frame.Width, frame.Height, frame.Time, nameof(frame), nameof(frame));
        CicpColour color = _color ?? _options.Color ?? SourcePictures.ColorOf(frame.Color, Track.Height);
        Picture<ushort> picture = Pool.Take();
        try
        {
            if (!SourcePictures.TryCopy(frame, picture, _bitDepth, color))
            {
                using PixelBuffer pixels = frame.ToPixels();
                SourcePictures.Convert(pixels, picture, _bitDepth, color);
            }
        }
        catch
        {
            picture.Release();
            throw;
        }

        Add(picture, time, color);
        if (frame.Duration > TimeSpan.Zero)
            _lastDuration = Unit.FromTimeSpan(frame.Duration);
    }

    /// <summary>Encodes the next picture.</summary>
    /// <param name="pixels">Its pixels, of red, green and blue or grey. Whether they are transparent does not count.</param>
    /// <param name="time">When it is shown. It is shown until the next one is; the last as long as that before it.</param>
    /// <exception cref="ArgumentException">The picture has another size than the video, or is not shown later than the one before.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Finish"/> has been called, or encoding failed before.</exception>
    public void Write(PixelBuffer pixels, TimeSpan time)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (!SourcePictures.CanConvert(pixels.Format))
            throw new ArgumentException("The pixels are neither red, green and blue nor grey.", nameof(pixels));
        long own = Check(pixels.Width, pixels.Height, time, nameof(pixels), nameof(time));
        CicpColour color = _color ?? _options.Color ?? SourcePictures.ColorOf(null, Track.Height);
        Picture<ushort> picture = Pool.Take();
        try
        {
            SourcePictures.Convert(pixels, picture, _bitDepth, color);
        }
        catch
        {
            picture.Release();
            throw;
        }

        Add(picture, own, color);
    }

    /// <summary>Encodes what is left. Calling it again does nothing.</summary>
    public void Finish()
    {
        if (_isFinished)
            return;
        CheckWhole();
        _isFinished = true;
        if (_last is not { } last)
            return;
        _isBroken = true;
        // A picture alone is shown for a 25th of a second.
        Hand(last.Picture, last.Time, _lastDuration > 0 ? _lastDuration : Unit.Denominator / 25);
        _last = null;
        EncodeLast();
        // What is still to be taken needs little.
        _pool = null;
        _isBroken = false;
    }

    /// <summary>Takes the next packet that is done.</summary>
    /// <param name="packet">The packet, with the time in <see cref="MediaTrack.TimeBase"/> and the track 0.</param>
    /// <returns>False when there is none until more is written.</returns>
    public bool TryTake(out MediaPacket packet) => _packets.TryDequeue(out packet);

    /// <summary>How large the planes are that <see cref="Encode"/> takes.</summary>
    private protected abstract (int Width, int Height)[] PlaneSizes { get; }

    private PicturePool<ushort> Pool => _pool ??= new PicturePool<ushort>(PlaneSizes);

    /// <summary>Tells what the colours mean, before the first picture is encoded.</summary>
    private protected abstract void Begin(CicpColour color);

    /// <summary>Encodes a picture, which is released afterwards.</summary>
    private protected abstract void Encode(Picture<ushort> picture, long time, long duration);

    /// <summary>Encodes whatever is still held back.</summary>
    private protected abstract void EncodeLast();

    private protected void Add(in EncodedPacket packet) =>
        _packets.Enqueue(new MediaPacket(0, packet.Time, packet.DecodeTime, packet.Duration, packet.IsKey, packet.Data));

    private void CheckWhole()
    {
        if (_isBroken)
            throw new InvalidOperationException("Encoding failed before, so the video cannot go on.");
    }

    private long Check(int width, int height, TimeSpan time, string name, string timeName)
    {
        CheckWhole();
        if (_isFinished)
            throw new InvalidOperationException("The video has been finished.");
        if ((width, height) != (Track.Width, Track.Height))
            throw new ArgumentException(
                $"The picture has {width} x {height} pixels, and the video {Track.Width} x {Track.Height}.",
                name
            );
        long own = Unit.FromTimeSpan(time);
        if (own < 0)
            throw new ArgumentException("A picture cannot be shown before the video begins.", timeName);
        if (_last is { } last && own <= last.Time)
            throw new ArgumentException(
                "The picture is not shown at least 1/90,000 of a second later than the one before it.",
                timeName
            );
        return own;
    }

    // How long a picture is shown is known when the next one comes.
    private void Add(Picture<ushort> picture, long time, CicpColour color)
    {
        _isBroken = true;
        if (_color is null)
        {
            Begin(color);
            _color = color;
        }

        if (_last is { } last)
        {
            _lastDuration = time - last.Time;
            Hand(last.Picture, last.Time, _lastDuration);
        }

        _last = (picture, time);
        _isBroken = false;
    }

    private void Hand(Picture<ushort> picture, long time, long duration)
    {
        Encode(picture, time, duration);
        picture.Release();
    }
}
