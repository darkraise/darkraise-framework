// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/j2k.h
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The marker codes the reader or the writer names (ITU-T T.800 table A.2, T.801 for the last four).
internal static class CodestreamMarkers
{
    internal const ushort StartOfCodestream = 0xFF4F;
    internal const ushort Size = 0xFF51;
    internal const ushort CodingDefault = 0xFF52;
    internal const ushort CodingComponent = 0xFF53;
    internal const ushort TilePartLengths = 0xFF55;
    internal const ushort PacketLengths = 0xFF58;
    internal const ushort QuantizationDefault = 0xFF5C;
    internal const ushort QuantizationComponent = 0xFF5D;
    internal const ushort RegionOfInterest = 0xFF5E;
    internal const ushort ProgressionChange = 0xFF5F;
    internal const ushort PackedHeadersMain = 0xFF60;
    internal const ushort PackedHeadersTile = 0xFF61;
    internal const ushort Comment = 0xFF64;
    internal const ushort StartOfTilePart = 0xFF90;
    internal const ushort EndOfPacketHeader = 0xFF92;
    internal const ushort StartOfData = 0xFF93;
    internal const ushort EndOfCodestream = 0xFFD9;

    internal const ushort TransformData = 0xFF74;
    internal const ushort TransformCollection = 0xFF75;
    internal const ushort TransformOrder = 0xFF77;
    internal const ushort ComponentBitDepths = 0xFF78;

    // The markers without a length that this version of the standard gives no meaning to.
    internal static bool StandsAlone(int marker) => marker is >= 0xFF30 and <= 0xFF3F;

    // The markers without a length whose place is fixed: none of them can stand where a segment is expected.
    internal static bool Delimits(int marker) =>
        marker is StartOfCodestream or StartOfTilePart or EndOfPacketHeader or StartOfData or EndOfCodestream;
}
