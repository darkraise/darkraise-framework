using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Heif;

// The shared HEIF layer's contract, D6 of docs/dforge/plans/2026-12-16-avif-decode.md, one line per point.
// HeifLayerContractTests holds a test per point, and HeifLayerContractGuardTests holds the two to each other.
internal static class HeifLayerContract
{
    public static readonly IReadOnlyDictionary<string, string> Points = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["C1"] =
            "Types, all internal in Codecs/Heif: HeifImageReader.Read(source, budget, understoodProperties, ct), HeifDecodeBudget (one per call: Limits, Allocate, Release), HeifImageDescription (Meta, Primary, Alpha, Auxiliaries, Transforms, Nclx, IccProfile, Exif, Xmp, Warnings), HeifImageNode (HeifCodedNode, HeifGridNode, HeifIdentityNode), HeifTransforms(CleanAperture, Orientation), HeifAuxiliaryItem, IHeifCodedImageDecoder (ReadHeader, Decode), YuvHeader, YuvPlanes, YuvLayout, HeifImageComposer (Identify, Compose, ComposeAuxiliary, ComposePlanes), AuxiliaryInfo, ComposedPlanes, YuvToRgb.Convert.",
        ["C2"] =
            "Decoder input: the layer reads each coded item's data and its configuration property's payload (av1C, hvcC) through the reader's budget and limits, and the decoder receives both with the item's property associations; HeifItem/HeifMeta keep the payload bytes of av1C, hvcC and auxC. No codec re-reads the source.",
        ["C3"] =
            "Planes: YuvPlanes carries a depth per plane, any of the four layouts, and the bitstream's colour description, which may be absent (BitstreamColour null).",
        ["C4"] =
            "Mixed depths: when luma and chroma depths differ, chroma is brought to the luma depth before the matrix, by a left shift when shallower and by (c + (1 << (d - 1))) >> d when deeper by d bits; conversion then proceeds at the luma depth as libavif's does. The generator computes these vectors by applying that formula and then libavif's reformat at equal depths, since libavif cannot take unequal ones.",
        ["C5"] =
            "Auxiliary items: every one is listed with id, auxC URN, subtype bytes, ispe, its own transforms and the item it belongs to. Alpha is recognised by urn:mpeg:mpegB:cicp:systems:auxiliary:alpha and urn:mpeg:hevc:2015:auxid:1. When each colour tile has its own alpha and no alpha grid exists, the layer assembles an alpha grid in the colour grid's layout, as libavif does (color_grid_alpha_nogrid.avif).",
        ["C6"] =
            "ComposeAuxiliary composes one auxiliary, coded or derived, alone: at its stored size, then cropped by its own clap (gray samples need no conversion, so the crop is direct), into a gray sink; samples unscaled and unrescaled (Gray8 up to 8 bits, else Gray16 holding the native values); AuxiliaryInfo reports stored and delivered size, depth, range and its own orientation, so a depth representation applies to the delivered samples. Only alpha is rescaled (C10). ComposePlanes returns the region's planes with their origin in the node, the region rounded outward to the chroma grid.",
        ["C7"] =
            "Colour: the colr nclx box, else the bitstream's description, else matrix BT.601 with the bitstream's range flag, primaries and transfer reported unspecified, and warning heif.colour-unspecified.",
        ["C8"] =
            "Derivation: grid and iden resolve recursively with a cycle check (MalformedFileException) and a depth cap of MaxNestingDepth (LimitExceededException); tiles share size and layout, and MIAF's rule that they overhang the output by less than one tile bounds the work; a region decodes only the tiles it touches; iovl is UnsupportedFormatException; a grid naming one tile twice in dimg is MalformedFileException and a tile shared by two grids UnsupportedFormatException, as libavif rules them.",
        ["C9"] =
            "Transforms: clap is applied after conversion, on the RGB image (libavif's avif.h: a crop of subsampled chroma needs the upsampled image); a clap that avifCropRectFromCleanApertureBox refuses is MalformedFileException; irot/imir are reported as ImageInfo.Orientation, never applied; transformative properties associated in an order other than MIAF's (clap, irot, imir) are UnsupportedFormatException, and so are transforms on a grid tile or an iden source; a region request is in the cropped image's coordinates.",
        ["C10"] =
            "Alpha: alpha without transform properties of its own while its colour item has clap/irot/imir takes the colour item's transforms, as libavif does for files libavif up to 1.3.0 wrote; alpha with different transforms of its own, of a different size (HEIF 6.9.1 says resize; an accepted risk, decision 5) or of a different bit depth is UnsupportedFormatException; limited-range alpha is rescaled to full range as avifImageLimitedToFullAlpha does, after the planes reference comparisons use; a premultiplied image is unpremultiplied.",
        ["C11"] =
            "Limits: DecodeLimits gains MaxItems (10,000, as MetadataLimits.MaxItems), MaxAuxiliaryItems (64) and MaxItemBytes (one item's data or one kept property payload, 268,435,456); all item data read in one call is capped by MaxInputBytes, overlapping extents counting each time they are read; the layer's ContainerLimits come from these and MaxNestingDepth, never from MaxFrames, which counts only frames shown to the caller (ruling 12, both codecs).",
        ["C12"] =
            "Oracles: reference decoders are oracles for planes only, compared exactly; YuvToRgb is proven by the yuv-to-rgb vectors (libavif's reformat, and C4's formula); RGB(A) is checked through the conversion, never against a second library's RGB; transform cases' references are this rule applied to the reference's planes. A case where the reference library decodes otherwise than a point here rules is listed in source.json with the difference, and the test holds the ruling's verdict.",
        ["C13"] =
            "Essential properties: an item with an essential property neither the layer nor its codec understands is UnsupportedFormatException (libheif's rule); Read takes the codec's set of understood property types. Transform properties not marked essential are accepted, as libheif accepts them, not refused as libavif's strict mode does.",
        ["C14"] =
            "One budget per call: each decode call carries one HeifDecodeBudget through the layer and the codec; every plane, canvas, reference slot and auxiliary canvas is charged to it against MaxDecompressedBytes once per allocation, and released buffers of the same size (grid tiles, sequence frames) are reused rather than charged again. Identify reads headers only (ReadHeader), and gives the pixel format and resolved colour Compose will, by the same code. Serving's decoder row for a HEIF codec counts the canvases.",
    };
}
