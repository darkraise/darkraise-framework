using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Heic;

/// <summary>
/// One auxiliary image of a HEIC file's primary image, as <see cref="HeicCodec.GetAuxiliaryImages"/> lists it. Its
/// clean aperture and orientation are its own: <see cref="HeicCodec.DecodeAuxiliary"/> delivers it already cropped to
/// <see cref="CleanAperture"/>, and reports its orientation without applying it. A caller aligns a depth map with the
/// primary by scaling the delivered image to the primary's size and applying its <see cref="Orientation"/>.
/// </summary>
/// <param name="Index">The image's index, which <see cref="HeicCodec.DecodeAuxiliary"/> takes.</param>
/// <param name="ItemId">The item id of the auxiliary image in the file.</param>
/// <param name="BelongsTo">The item id of the image it belongs to (its <c>auxl</c> reference).</param>
/// <param name="Kind">What it holds, from <see cref="Urn"/>.</param>
/// <param name="Urn">Its <c>auxC</c> URN, unchanged.</param>
/// <param name="Width">Its stored width, before its clean aperture.</param>
/// <param name="Height">Its stored height, before its clean aperture.</param>
/// <param name="BitDepth">The bit depth of its samples, which are delivered unscaled.</param>
/// <param name="CleanAperture">Its own <c>clap</c> as a rectangle of the stored image, or null without one.</param>
/// <param name="Orientation">Its own <c>irot</c> and <c>imir</c> as an EXIF orientation, 1 without them.</param>
/// <param name="DepthRepresentation">The depth representation of a depth map, or null when the file gives none.</param>
public sealed record HeicAuxiliaryImage(
    int Index,
    uint ItemId,
    uint BelongsTo,
    HeicAuxiliaryKind Kind,
    string Urn,
    int Width,
    int Height,
    int BitDepth,
    RectI? CleanAperture,
    int Orientation,
    DepthRepresentation? DepthRepresentation
);
