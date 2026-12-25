using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding;

// A JPEG XL encode one frame at a time. Each frame is encoded when it is added and kept; Finish writes the file, because
// its header tells a still from an animation and its last frame says that it is the last.
internal sealed class JxlEncodeSession : IPushEncodeSession
{
    private const uint TicksPerSecond = 1000;

    internal static readonly PixelFormat[] EncodedFormats =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    private readonly Stream _output;
    private readonly JpegXlEncoderOptions _options;
    private readonly string _paramName;
    private readonly CancellationToken _cancellationToken;
    private readonly byte[]? _icc;
    private readonly List<JxlEncodedFrame> _frames = [];
    private JxlCodecMetadata? _metadata;
    private JxlInputProfile? _profile;
    private PixelFormat _format;
    private long _retained;
    private bool _finished;

    // paramName is the name frame errors carry: the pull Encode's sequence, or Add's frame.
    internal JxlEncodeSession(Stream output, EncoderOptions options, string paramName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        _output = output;
        _options = options as JpegXlEncoderOptions ?? new JpegXlEncoderOptions { Metadata = options.Metadata };
        _paramName = paramName;
        _cancellationToken = cancellationToken;
        _icc = NullIfEmpty(_options.Metadata?.IccProfile);
    }

    public long Add(EncodeFrame frame)
    {
        ThrowIfFinished();
        _cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(frame, _paramName);
        PixelBuffer pixels = frame.Buffer;
        if (_frames.Count == 0 || _metadata is not { } metadata)
        {
            CheckPicture(pixels);
            _profile = _options.Lossless ? null : ReadProfile(pixels.Format);
            _format = pixels.Format;
            _metadata = metadata = Describe(pixels);
        }
        else if (pixels.Format != _format || (pixels.Width, pixels.Height) != (metadata.Width, metadata.Height))
        {
            throw new ArgumentException(
                $"Every frame of a JPEG XL animation is {metadata.Width}x{metadata.Height} {_format}; this one is {pixels.Width}x{pixels.Height} {pixels.Format}.",
                _paramName
            );
        }

        JxlEncodedFrame encoded = Encode(pixels, metadata);
        _frames.Add(encoded with { Header = encoded.Header with { Duration = Duration(frame.Delay), IsLast = false } });
        _retained += encoded.Bytes;
        return _retained;
    }

    public void Finish()
    {
        ThrowIfFinished();
        _finished = true;
        _cancellationToken.ThrowIfCancellationRequested();
        if (_frames.Count == 0 || _metadata is not { } metadata)
        {
            throw new ArgumentException("There is no frame to encode.", _paramName);
        }

        if (_frames.Count > 1)
        {
            var animation = new JxlAnimationHeader(TicksPerSecond, 1, (uint)_options.LoopCount, HaveTimecodes: false);
            metadata = metadata with { Image = metadata.Image with { Animation = animation } };
        }
        else
        {
            _frames[0] = _frames[0] with { Header = _frames[0].Header with { Duration = 0 } };
        }

        _frames[^1] = _frames[^1] with { Header = _frames[^1].Header with { IsLast = true } };
        byte[]? icc = metadata.Image.ColorEncoding.WantIcc ? _icc : null;
        if (!JxlFileWriter.TryWriteImageHeader(metadata, icc, out byte[] header, _cancellationToken))
        {
            throw new ArgumentException("A JPEG XL file cannot hold the ICC profile.", _paramName);
        }

        JxlEncodedFrame[] frames = [.. _frames];
        _frames.Clear();
        ImageMetadata? blocks = _options.Metadata;
        byte[]? exif = NullIfEmpty(blocks?.Exif);
        JxlFileWriter.Write(
            _output,
            metadata,
            icc?.Length ?? 0,
            header,
            frames,
            new JxlFileBoxes(
                ExifOrientation.Stamp(exif, exif is null ? 1 : metadata.Image.Orientation),
                NullIfEmpty(blocks?.Xmp),
                null
            ),
            _cancellationToken
        );
    }

    public void Dispose() => _frames.Clear();

    private JxlEncodedFrame Encode(PixelBuffer pixels, JxlCodecMetadata metadata)
    {
        if (_profile is null)
        {
            var exact = new JxlEncoderParameters(JxlFrameKind.Lossless, 0, _options.Effort);
            return JxlFrameEncoder.EncodeLossless(pixels, metadata, exact, _cancellationToken);
        }

        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossy, _options.Distance, _options.Effort);
        return JxlFrameEncoder.EncodeLossy(pixels, _profile, metadata, parameters, null, _cancellationToken);
    }

    private void ThrowIfFinished()
    {
        if (_finished)
        {
            throw new InvalidOperationException("The JPEG XL file has been finished.");
        }
    }

    private void CheckPicture(PixelBuffer pixels)
    {
        if (Array.IndexOf(EncodedFormats, pixels.Format) < 0)
        {
            throw new ArgumentException($"JPEG XL encodes {string.Join(", ", EncodedFormats)}, not {pixels.Format}.", _paramName);
        }

        // Few decoders read a picture over the limits of level 5.
        if (
            Math.Max(pixels.Width, pixels.Height) > JxlFileWriter.Level5Side
            || (long)pixels.Width * pixels.Height > JxlFileWriter.Level5Pixels
        )
        {
            throw new ArgumentException(
                $"The picture is {pixels.Width}x{pixels.Height}; JPEG XL encodes at most {JxlFileWriter.Level5Side} pixels a side and {JxlFileWriter.Level5Pixels} in all.",
                _paramName
            );
        }

        bool gray = pixels.Format.ColorModel == ColorModel.Gray;
        if (_icc is not null && !JxlFileWriter.IsProfileOf(_icc, gray))
        {
            throw new ArgumentException(
                $"The ICC profile is not one of {(gray ? "a gray" : "an RGB")} picture, which {pixels.Format} needs.",
                _paramName
            );
        }
    }

    private JxlInputProfile ReadProfile(PixelFormat format) =>
        (_icc is null ? JxlInputProfile.Srgb(format.ColorModel == ColorModel.Gray) : JxlInputProfile.Read(_icc))
        ?? throw new ArgumentException(
            "A lossy JPEG XL file takes a gray profile with a curve or an RGB profile with a matrix and curves, and none with a lookup table or of PQ or HLG. Convert the picture with a ColorConvertingSink first, or set JpegXlEncoderOptions.Lossless, which embeds any profile.",
            _paramName
        );

    private JxlCodecMetadata Describe(PixelBuffer pixels) =>
        JxlFileWriter.Describe(
            pixels.Width,
            pixels.Height,
            pixels.Format.SampleType == SampleType.UInt16 ? 16u : 8u,
            _profile?.Encoding ?? JxlFileWriter.ExactColours(pixels.Format.ColorModel == ColorModel.Gray, _icc is not null),
            pixels.Format.AlphaMode != AlphaMode.None,
            _profile is not null,
            pixels.Orientation
        );

    // A frame of no duration is a layer of the next one, not a picture of its own, so every frame shows for a tick.
    private static uint Duration(TimeSpan delay)
    {
        long ticks = Math.Min(delay.Ticks, uint.MaxValue * TimeSpan.TicksPerMillisecond);
        return (uint)Math.Max((ticks + (TimeSpan.TicksPerMillisecond / 2)) / TimeSpan.TicksPerMillisecond, 1);
    }

    private static byte[]? NullIfEmpty(byte[]? block) => block is { Length: > 0 } ? block : null;
}
