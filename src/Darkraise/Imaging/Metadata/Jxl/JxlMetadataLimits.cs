using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Metadata.Jxl;

internal static class JxlMetadataLimits
{
    // The shared readers' limits: an ICC stream is one metadata block.
    public static JxlReadLimits ToJxl(this MetadataLimits limits) => new(limits.MaxBlockBytes, limits.MaxBoxes);
}
