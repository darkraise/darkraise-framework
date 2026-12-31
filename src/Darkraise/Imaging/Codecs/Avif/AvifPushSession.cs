using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Container;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Avif;

// An AVIF encode one frame at a time. Frame 0 is held as its converted planes until a second frame makes the file a
// sequence (or Finish makes it a still); a sequence codes every frame as a shown key frame with the full sequence
// header, holds the samples, and writes ftyp, meta, moov and mdat at Finish.
internal sealed class AvifPushSession : IPushEncodeSession
{
    private readonly Stream _output;
    private readonly AvifEncoderOptions _options;
    private readonly string _paramName;
    private readonly CancellationToken _ct;
    private readonly bool _keepReconstructions;
    private readonly List<byte[]> _colour = [];
    private readonly List<byte[]> _alpha = [];
    private List<long> _durations = [];
    private readonly List<Av1Picture> _colourReconstructions = [];
    private readonly List<Av1Picture> _alphaReconstructions = [];
    private Pending? _first;
    private PixelFormat _format;
    private SizeI _size;
    private int _orientation;
    private int _count;
    private long _retained;
    private bool _finished;

    // paramName is the name frame errors carry: the pull Encode's sequence, or Add's frame. The test seam keeps every
    // frame's reconstruction.
    internal AvifPushSession(
        Stream output,
        EncoderOptions options,
        string paramName,
        CancellationToken cancellationToken,
        bool keepReconstructions = false
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        _output = output;
        _options = options as AvifEncoderOptions ?? new AvifEncoderOptions { Metadata = options.Metadata };
        _paramName = paramName;
        _ct = cancellationToken;
        _keepReconstructions = keepReconstructions;
    }

    // What the session wrote, for the test seam: set by Finish when reconstructions are kept.
    internal AvifEncodeResult? Result { get; private set; }

    public long Add(EncodeFrame frame)
    {
        if (_finished)
            throw new InvalidOperationException("The AVIF sequence has been finished.");
        _ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(frame, _paramName);
        Pending pending = Prepare(frame);
        if (_count++ == 0)
        {
            _first = pending;
            return 0;
        }

        if (_first is { } first)
        {
            _first = null;
            EncodeSample(first);
        }
        EncodeSample(pending);
        return _retained;
    }

    public void Finish()
    {
        if (_finished)
            throw new InvalidOperationException("The AVIF sequence has been finished.");
        _finished = true;
        if (_count == 0)
            throw new ArgumentException("There is no frame to encode.", _paramName);
        _ct.ThrowIfCancellationRequested();
        ImageMetadata? metadata = _options.Metadata;
        byte[]? exif = ExifOrientation.Stamp(metadata?.Exif, _orientation);
        if (_first is { } still)
        {
            _first = null;
            AvifEncodeResult result = AvifCodec.EncodeStill(
                still.Colour,
                still.Settings,
                still.Alpha is { } plane && !IsOpaque(plane) ? still.Alpha : null,
                AlphaSettings(still.Settings),
                exif,
                metadata?.Xmp,
                metadata?.IccProfile,
                _ct,
                _orientation
            );
            _output.Write(result.File);
            if (_keepReconstructions)
                Result = result;
            return;
        }

        // A repeated sequence that takes no time is one no reader accepts, so a sequence without delays gets the shortest.
        if (_durations.TrueForAll(duration => duration == 0))
            _durations = [.. Enumerable.Repeat(1L, _durations.Count)];
        Av1EncodeSettings settings = SequenceSettings(AvifCodec.Settings(_format, _options));
        var colour = new AvifTrack(AvifCodec.Item(_colour[0], settings, _size), _colour);
        Av1EncodeSettings alphaSettings = AlphaSettings(settings);
        AvifTrack? alpha = _alpha.Count == 0 ? null : new AvifTrack(AvifCodec.Item(_alpha[0], alphaSettings, _size), _alpha);
        var nclx = new HeifColourBox(
            settings.ColourPrimaries,
            settings.TransferCharacteristics,
            settings.MatrixCoefficients,
            settings.FullRange
        );
        if (!_keepReconstructions)
        {
            AvifSequenceWriter.Write(
                _output,
                colour,
                alpha,
                exif,
                metadata?.Xmp,
                metadata?.IccProfile,
                nclx,
                _durations,
                _options.LoopCount,
                _orientation
            );
            return;
        }

        using var file = new MemoryStream();
        AvifSequenceWriter.Write(
            file,
            colour,
            alpha,
            exif,
            metadata?.Xmp,
            metadata?.IccProfile,
            nclx,
            _durations,
            _options.LoopCount,
            _orientation
        );
        file.WriteTo(_output);
        Result = new AvifEncodeResult(file.ToArray(), _colourReconstructions, alpha is null ? null : _alphaReconstructions);
    }

    public void Dispose()
    {
        _first = null;
        _colour.Clear();
        _alpha.Clear();
    }

    // Converts a frame to the coded planes; every frame has frame 0's format and size.
    private Pending Prepare(EncodeFrame frame)
    {
        PixelBuffer buffer = frame.Buffer;
        if (Array.IndexOf(AvifCodec.EncodedFormats, buffer.Format) < 0)
            throw new ArgumentException(
                $"AVIF encodes {string.Join(", ", AvifCodec.EncodedFormats)}, not {buffer.Format}.",
                _paramName
            );
        var size = new SizeI(buffer.Width, buffer.Height);
        if (_count == 0)
        {
            _format = buffer.Format;
            _size = size;
            _orientation = buffer.Orientation;
            // The container refuses such a block too, but only once every frame is coded.
            if (_options.Metadata?.Exif is { Length: > 0 } exif)
                HeifStillWriter.TiffHeader(exif);
        }
        else if (buffer.Format != _format || size != _size)
        {
            throw new ArgumentException(
                $"Every frame of an AVIF sequence is {_size.Width}x{_size.Height} {_format}; this one is {size.Width}x{size.Height} {buffer.Format}.",
                _paramName
            );
        }
        else if (Math.Max(size.Width, size.Height) > ushort.MaxValue)
        {
            throw new ArgumentException(
                $"An AVIF sequence is at most {ushort.MaxValue} pixels a side; this one is {size.Width}x{size.Height}.",
                _paramName
            );
        }

        (Av1Picture colour, Av1Plane? alpha, Av1EncodeSettings settings) = AvifColourInput.ToPicture(buffer, _options, _ct);
        // A delay is coded in whole milliseconds at the timescale of 1000.
        // stts holds 32 bits, so a longer delay is clamped, before the rounding could overflow.
        long ticks = Math.Clamp(frame.Delay.Ticks, 0, uint.MaxValue * TimeSpan.TicksPerMillisecond);
        long durationMs = (ticks + (TimeSpan.TicksPerMillisecond / 2)) / TimeSpan.TicksPerMillisecond;
        return new Pending(
            colour,
            alpha is null ? null : new Av1Picture(alpha, null, null, Av1ChromaLayout.Mono),
            settings,
            durationMs
        );
    }

    // A sequence keeps an alpha track for every frame once frame 0 has an alpha channel, opaque or not, as libavif does.
    private void EncodeSample(Pending frame)
    {
        Av1EncodeSettings settings = SequenceSettings(frame.Settings);
        Av1EncodedFrame encoded = Av1FrameEncoder.Encode(frame.Colour, settings, _ct);
        Hold(_colour, [.. encoded.SequenceHeaderObu, .. encoded.FrameObus]);
        if (_keepReconstructions)
            _colourReconstructions.Add(encoded.Reconstruction);
        if (frame.Alpha is { } alpha)
        {
            Av1EncodedFrame encodedAlpha = Av1FrameEncoder.Encode(alpha, AlphaSettings(settings), _ct);
            Hold(_alpha, [.. encodedAlpha.SequenceHeaderObu, .. encodedAlpha.FrameObus]);
            if (_keepReconstructions)
                _alphaReconstructions.Add(encodedAlpha.Reconstruction);
        }
        _durations.Add(frame.DurationMs);
    }

    private void Hold(List<byte[]> track, byte[] sample)
    {
        track.Add(sample);
        _retained += sample.Length;
    }

    private Av1EncodeSettings AlphaSettings(Av1EncodeSettings colour) => AvifCodec.AlphaSettings(colour, _options);

    private static Av1EncodeSettings SequenceSettings(Av1EncodeSettings settings) => settings with { StillPicture = false };

    private static bool IsOpaque(Av1Picture alpha) => AvifCodec.IsOpaque(alpha.Y);

    private sealed record Pending(Av1Picture Colour, Av1Picture? Alpha, Av1EncodeSettings Settings, long DurationMs);
}
