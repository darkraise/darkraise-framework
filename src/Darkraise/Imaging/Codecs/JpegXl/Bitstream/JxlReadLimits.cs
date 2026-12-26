namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// What the shared readers take from an untrusted file: MaxMetadataBytes bounds the ICC stream (its encoded size, its
// values, its entropy code's histograms and the profile it rebuilds), MaxBoxes the container's boxes. The metadata
// module fills it from MetadataLimits.
internal sealed record JxlReadLimits(long MaxMetadataBytes, int MaxBoxes);
