using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>An encode-only codec for <paramref name="id"/> that writes the id's bytes, so a registry lists the format as exportable.</summary>
public sealed class FakeEncodeCodec(string id) : IImageCodec
{
    public ImageFormatInfo Format { get; } = new(id, id.ToUpperInvariant(), [], ["." + id]);

    public CodecCapabilities Capabilities => CodecCapabilities.Encode;

    public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8, PixelFormat.Bgra16];

    public MetadataSupport MetadataSupport => MetadataSupport.None;

    public int SniffLength => 1;

    public bool Sniff(ReadOnlySpan<byte> header) => false;

    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        throw new NotSupportedException("FakeEncodeCodec only encodes.");

    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
        throw new NotSupportedException("FakeEncodeCodec only encodes.");

    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        output.Write(Encoding.ASCII.GetBytes(Format.Id));
    }
}
