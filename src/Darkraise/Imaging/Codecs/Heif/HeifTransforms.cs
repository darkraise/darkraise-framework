using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Heif;

// An image's transformative properties: the clean aperture as a rectangle of the stored image, or null for none, and
// the orientation irot and imir give as an EXIF value 1-8 (reported, never applied).
internal sealed record HeifTransforms(RectI? CleanAperture, int Orientation);
