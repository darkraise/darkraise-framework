using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Ico;

/// <summary>
/// The ICO codec: identifies Windows icon files. The images of an icon are its frames, best first: the image with the most
/// pixels is frame 0, ties go to the higher bit depth and then to the earlier directory entry, and
/// <see cref="ImageInfo.Width"/> and <see cref="ImageInfo.Height"/> are frame 0's. <see cref="IconDirectory.Read"/>
/// gives the size of every frame.
/// </summary>
public sealed class IcoCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public IcoCodec() { }

    private static readonly ImageFormatInfo Info = new("ico", "ICO", ["image/vnd.microsoft.icon", "image/x-icon"], [".ico"]);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.None;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => IconFile.SniffLength;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) => IconFile.Sniff(header, cursor: false);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        IconFile.Read(source, limits, cursor: false, cancellationToken).Describe(Info.Id);

    /// <inheritdoc />
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The ICO codec does not decode.");

    /// <inheritdoc />
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("The ICO codec does not encode.");
}
