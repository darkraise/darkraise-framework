using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>
/// Reads the X3F files of Sigma's cameras and the Polaroid x530, whose Foveon sensors measure three colours at each place: the
/// frame has three channels and no mosaic.
/// </summary>
/// <remarks>
/// The blue plane of the Quattros has twice the columns and rows of the other two, whose samples then each fill four places.
/// The places that such a sensor uses to focus keep what is stored, and show as a faint grid.
/// </remarks>
internal sealed class SigmaX3fReader : IRawFormatReader
{
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.SigmaX3f];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) => X3fFile.Read(source, context).Color;

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        RectI shown = X3fFile.Read(source, context).ActiveArea;
        return new SizeI(shown.Width, shown.Height);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context) => X3fFile.Read(source, context).Decode(context);

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        X3fDirectory.Read(source, context).Previews();
}
