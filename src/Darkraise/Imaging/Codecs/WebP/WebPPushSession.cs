using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// WebPCodec's encode one frame at a time; its pull Encode is a loop over this session. Frame 0 is held as pixels until
// frame 1 arrives, because a single frame is written as a still (WebPEncode) and not through WebPAnimEncoder; from then
// on each frame goes into the animation encoder as it is added. Nothing is written before Finish.
internal sealed class WebPPushSession : IPushEncodeSession
{
    // The largest side a VP8 or VP8L bitstream and a VP8X canvas share (14 bits), and the largest ANMF duration.
    private const int MaxEncodeSide = 16383;
    private const long MaxDelayMs = 16_777_215;

    private readonly Stream _output;
    private readonly WebPEncoderOptions _options;
    private readonly string _paramName;
    private readonly CancellationToken _ct;

    private int _count;
    private int _width;
    private int _height;
    private PixelFormat _format;
    private ImageMetadata? _chunks;
    private Frame? _first;
    private WebPAnimEncoder? _encoder;
    private int _timestamp;
    private bool _finished;

    // paramName is the name frame errors carry: the pull Encode's sequence, or Add's frame.
    internal WebPPushSession(Stream output, EncoderOptions options, string paramName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        _output = output;
        _options = options as WebPEncoderOptions ?? new WebPEncoderOptions { Metadata = options.Metadata };
        _paramName = paramName;
        _ct = cancellationToken;
    }

    public long Add(EncodeFrame frame)
    {
        if (_finished)
            throw new InvalidOperationException("The WebP sequence has been finished.");
        _ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(frame, _paramName);
        Frame copy = Check(frame);
        if (_count++ == 0)
        {
            _first = copy;
            _chunks = Chunks(_options.Metadata, copy.Orientation);
            return 0;
        }

        if (_encoder is null)
        {
            _encoder = NewEncoder();
            Animate(_first!);
            _first = null;
        }
        Animate(copy);
        return _encoder.HeldBytes;
    }

    public void Finish()
    {
        if (_finished)
            throw new InvalidOperationException("The WebP sequence has been finished.");
        _finished = true;
        if (_count == 0)
            throw new ArgumentException("There is no frame to encode.", _paramName);
        if (_first is { } still)
        {
            _first = null;
            WriteStill(still);
            return;
        }

        // The reference's animation: the end added at the sum of all delays, then WebPAnimEncoderAssemble and, with
        // metadata, libwebpmux's reassembly.
        WebPAnimEncoder encoder = _encoder!;
        _encoder = null;
        encoder.AddEnd(_timestamp);
        IReadOnlyList<WebPEncodedFrame> encoded = encoder.Assemble(_ct);
        WebPMuxWriter.WriteAnimation(_output, encoded, _width, _height, _options.LoopCount, _chunks, encoder.ReleaseFrame);
    }

    public void Dispose()
    {
        _first = null;
        _encoder = null;
    }

    // WebPAnimEncoderOptionsInit's kmin and kmax (DisableKeyframes) unless MaxKeyframeDistance sets them.
    private WebPAnimEncoder NewEncoder()
    {
        int kmax = int.MaxValue;
        int kmin = kmax - 1;
        int distance = _options.MaxKeyframeDistance;
        if (distance == 1)
        {
            kmax = 1;
        }
        else if (distance >= 2)
        {
            kmax = distance;
            kmin = distance - 1;
        }
        return new WebPAnimEncoder(_width, _height, kmin, kmax);
    }

    // Frame k is added at the sum of the delays before it.
    private void Animate(Frame frame)
    {
        _encoder!.Add(frame.Argb, _timestamp, _options, _ct);
        _timestamp = unchecked(_timestamp + frame.DelayMs);
    }

    private void WriteStill(Frame frame)
    {
        byte[] image;
        byte[] alph = [];
        if (_options.Lossless)
        {
            image = Vp8LEncoder.Encode(frame.Argb, _width, _height, _options, false, _ct);
        }
        else
        {
            WebPPicture picture = WebPPicture.FromArgb(frame.Argb, _width, _height, _options.Exact);
            // VP8EncStartAlpha runs before the coding loops; has_alpha is WebPPictureHasTransparency of the YUVA picture.
            if (picture.A is not null && picture.HasTransparency())
                alph = WebPAlphaEncoder.Encode(picture.A, _width, _height, _options, _ct);
            image = Vp8Encoder.Encode(picture, _options, _ct);
        }
        if (_chunks is null)
            _output.Write(WebPSimpleWriter.Write(image, _options.Lossless, alph, _width, _height));
        else
            WebPMuxWriter.WriteStill(_output, image, _options.Lossless, alph, _width, _height, _chunks);
    }

    // Frame 0's orientation is written into the EXIF (ExifOrientation.Stamp, as PngCodec writes it); ICC, EXIF or XMP
    // sends the file through libwebpmux's assembly, IPTC has no WebP chunk. An empty block counts as none.
    private static ImageMetadata? Chunks(ImageMetadata? metadata, int orientation)
    {
        byte[]? icc = metadata?.IccProfile is { Length: > 0 } profile ? profile : null;
        byte[]? exif = ExifOrientation.Stamp(metadata?.Exif, orientation) is { Length: > 0 } stamped ? stamped : null;
        byte[]? xmp = metadata?.Xmp is { Length: > 0 } packet ? packet : null;
        return icc is not null || exif is not null || xmp is not null ? new ImageMetadata(icc, exif, xmp) : null;
    }

    // A checked frame: an owned copy of its pixels as WebPPictureImportRGBA into use_argb gives them (one 0xAARRGGBB
    // word per pixel), its delay and its orientation.
    private sealed record Frame(uint[] Argb, int DelayMs, int Orientation);

    // Checks a frame against spec §5 Errors and copies it; the caller's buffer is never kept.
    private Frame Check(EncodeFrame frame)
    {
        PixelBuffer buffer = frame.Buffer;
        PixelFormat format = buffer.Format;
        if (format != PixelFormat.Rgba8 && format != PixelFormat.Bgra8)
            throw new ArgumentException($"WebP encodes Bgra8 or Rgba8, not {format}.", _paramName);
        int width = buffer.Width,
            height = buffer.Height;
        if (_count == 0)
        {
            if (width > MaxEncodeSide || height > MaxEncodeSide)
                throw new ArgumentException(
                    $"A WebP side must be at most {MaxEncodeSide} pixels, not {width}x{height}.",
                    _paramName
                );
            (_width, _height, _format) = (width, height, format);
        }
        else if (width != _width || height != _height || format != _format)
        {
            throw new ArgumentException(
                $"Every frame must be {_width}x{_height} {_format}, not {width}x{height} {format}.",
                _paramName
            );
        }

        if (frame.Delay < TimeSpan.Zero || frame.Delay.Ticks / TimeSpan.TicksPerMillisecond > MaxDelayMs)
            throw new ArgumentException(
                $"A WebP frame delay must be 0 to {MaxDelayMs} ms, not {frame.Delay.TotalMilliseconds} ms.",
                _paramName
            );
        return new Frame(ToArgb(buffer), (int)(frame.Delay.Ticks / TimeSpan.TicksPerMillisecond), buffer.Orientation);
    }

    private static uint[] ToArgb(PixelBuffer buffer)
    {
        int width = buffer.Width,
            height = buffer.Height;
        int red = buffer.Format == PixelFormat.Bgra8 ? 2 : 0,
            blue = 2 - red;
        var argb = new uint[(long)width * height];
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = buffer.GetRow(0, y);
            Span<uint> target = argb.AsSpan(y * width, width);
            for (int x = 0; x < width; x++)
            {
                int o = 4 * x;
                target[x] = (uint)row[o + 3] << 24 | (uint)row[o + red] << 16 | (uint)row[o + 1] << 8 | row[o + blue];
            }
        }
        return argb;
    }
}
