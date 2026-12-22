using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// A host-routing stand-in on the codec contract: decodes and encodes the <see cref="FixtureWebP"/> envelope's exact
/// BGRA8 pixels, so tests can route WebP to a host codec registered above <see cref="CodecPriority.Default"/>, ahead
/// of the built-in WebPCodec, or stand in for a host without a WebP encoder in a registry without it. Records each
/// encode's options in <see cref="Calls"/>.
/// </summary>
public sealed class FixtureWebPCodec : IImageCodec
{
    private const int HeaderBytes = 28;

    private static readonly ImageFormatInfo Info = new("webp", "WebP", ["image/webp"], [".webp"]);

    public List<(bool Lossless, int Quality)> Calls { get; } = [];

    /// <summary>False removes <see cref="CodecCapabilities.Encode"/>, standing in for a host without a WebP encoder.</summary>
    public bool EncodeEnabled { get; init; } = true;

    public ImageFormatInfo Format => Info;

    public CodecCapabilities Capabilities =>
        EncodeEnabled ? CodecCapabilities.Decode | CodecCapabilities.Encode : CodecCapabilities.Decode;

    public IReadOnlyList<PixelFormat> EncodeFormats => EncodeEnabled ? [PixelFormat.Bgra8] : [];

    public MetadataSupport MetadataSupport => MetadataSupport.None;

    public int SniffLength => 20;

    public bool Sniff(ReadOnlySpan<byte> header) =>
        header.Length >= 20
        && header[..4].SequenceEqual("RIFF"u8)
        && header[8..12].SequenceEqual("WEBP"u8)
        && header[12..20].SequenceEqual(FixtureWebP.Marker);

    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        return Describe(ReadSize(source, limits));
    }

    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        SizeI size = ReadSize(source, request.Limits);
        int stride = size.Width * 4;
        if (source.Length - HeaderBytes < (long)stride * size.Height)
            throw new MalformedFileException("The fixture WebP stand-in is truncated.");
        var rows = new byte[stride * size.Height];
        source.ReadAt(HeaderBytes, rows);
        cancellationToken.ThrowIfCancellationRequested();
        sink.Begin(new ImageHeader(size, PixelFormat.Bgra8, 1, null, new Primitives.RectI(0, 0, size.Width, size.Height)));
        sink.WriteRows(0, 0, size.Height, rows, stride);
        return Describe(size);
    }

    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        if (!EncodeEnabled)
            throw new NotSupportedException("This fixture WebP codec does not encode.");
        var webp = options as WebPEncoderOptions ?? new WebPEncoderOptions();
        bool written = false;
        foreach (EncodeFrame frame in frames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (written)
                throw new ArgumentException("The fixture WebP codec encodes one frame.", nameof(frames));
            var buffer = frame.Buffer;
            if (buffer.Format != PixelFormat.Bgra8)
                throw new ArgumentException($"The fixture WebP codec encodes Bgra8, not {buffer.Format}.", nameof(frames));
            int stride = buffer.Width * 4;
            var pixels = new byte[stride * buffer.Height];
            for (int y = 0; y < buffer.Height; y++)
                buffer.GetRow(0, y).CopyTo(pixels.AsSpan(y * stride, stride));
            Calls.Add((webp.Lossless, webp.Quality));
            output.Write(FixtureWebP.Encode(pixels, new SizeI(buffer.Width, buffer.Height)));
            written = true;
        }
        if (!written)
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
    }

    private static SizeI ReadSize(IByteSource source, DecodeLimits limits)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (source.ReadAt(0, header) < HeaderBytes || !header[12..20].SequenceEqual(FixtureWebP.Marker))
            throw new MalformedFileException("Not a fixture WebP stand-in.");
        var size = new SizeI(
            BinaryPrimitives.ReadInt32LittleEndian(header[20..]),
            BinaryPrimitives.ReadInt32LittleEndian(header[24..])
        );
        if (size.Width < 1 || size.Height < 1)
            throw new MalformedFileException("The fixture WebP stand-in has an empty size.");
        limits.CheckImage(size.Width, size.Height);
        return size;
    }

    private static ImageInfo Describe(SizeI size) =>
        new()
        {
            FormatId = Info.Id,
            Width = size.Width,
            Height = size.Height,
            PixelFormat = PixelFormat.Bgra8,
            BitsPerSample = 8,
            FrameCount = 1,
        };
}
