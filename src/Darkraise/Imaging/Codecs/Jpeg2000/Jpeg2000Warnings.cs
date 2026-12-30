namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The codes of the warnings a decode reports, each at most once a file.
internal static class Jpeg2000Warnings
{
    // The codestream ends before its last packet; what was read is decoded, missing tiles are zero samples.
    internal const string Truncated = "jpeg2000.truncated";

    // A marker segment, packet or code-block contradicts itself; the rest of its tile, or the block, is left out.
    internal const string Damaged = "jpeg2000.damaged";

    // A code-block has over 30 bit-planes, a region of interest's shift included, which is what the block decoders take.
    // Beside a region the background loses its lowest planes; a block that holds more without the shift is left out, as is
    // every high throughput block of a band with more.
    internal const string PrecisionReduced = "jpeg2000.precision-reduced";

    // The embedded ICC profile's colour space does not fit the picture; the profile is not reported.
    internal const string Profile = "jpeg2000.profile-ignored";
}
