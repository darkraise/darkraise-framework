using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>Canon's CR3, whose samples <see cref="LaterDecoders.Crx"/> decodes; the rest does not need it.</summary>
internal sealed class CanonCr3Reader : IRawFormatReader
{
    /// <inheritdoc/>
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.CanonCr3];

    /// <inheritdoc/>
    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) =>
        Cr3File.Open(source, context).ReadCamera().Color;

    /// <inheritdoc/>
    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        Cr3File file = Cr3File.Open(source, context);
        return OpenPicture(file, PictureOf(file), context).Size;
    }

    /// <inheritdoc/>
    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        Cr3File file = Cr3File.Open(source, context);
        Cr3Picture stored = PictureOf(file);
        CanonPicture picture = OpenPicture(file, stored, context);
        LaterDecoders.CheckCrx(source, stored.Stream, stored.Header, context);
        return picture.Read(frame => LaterDecoders.Crx(source, stored.Stream, stored.Header, frame, context), context);
    }

    /// <inheritdoc/>
    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        Cr3File.Open(source, context).ReadPreviews();

    private static Cr3Picture PictureOf(Cr3File file) =>
        file.Picture ?? throw new MalformedFileException("The CR3 has no track with a raw picture.");

    private static CanonPicture OpenPicture(Cr3File file, Cr3Picture stored, RawDecodeContext context)
    {
        if (stored.Width is 0 or > int.MaxValue || stored.Height is 0 or > int.MaxValue)
            throw new MalformedFileException($"The CR3 states a picture of {stored.Width}x{stored.Height}.");
        return new CanonPicture(
            file.ReadCamera(),
            (int)stored.Width,
            (int)stored.Height,
            stored.Stream.Bits,
            stored.Layout,
            file.Names.Orientation,
            context
        );
    }
}
