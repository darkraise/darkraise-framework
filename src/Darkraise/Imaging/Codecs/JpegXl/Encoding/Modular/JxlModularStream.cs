namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

internal enum JxlModularStreamKind
{
    // Samples of a lossless frame, or of a lossy frame's alpha and extra channels.
    Samples,

    // The quantised DC of a VarDCT frame.
    VarDctDc,

    // The block metadata of a VarDCT frame: colour correlation, strategies, quant field and sharpness.
    AcMetadata,

    // A quantisation table's raw values.
    QuantTable,
}

// One modular sub-bitstream of a frame.
internal sealed record JxlModularStream(int Id, JxlModularStreamKind Kind, JxlEncodeImage Image);

// The stream numbers of ISO/IEC 18181-1 §H.4 for a frame of one pass, as libjxl's ModularStreamId counts them; property 1
// holds them, so they are part of the bitstream. Every frame has all Count numbers, whether a stream is empty or not.
internal readonly record struct JxlStreamLayout(int DcGroups, int Groups)
{
    public const int QuantTables = 17;

    // The whole image of a frame of one group; of a larger frame, only its palettes and the channels no wider and no
    // higher than a group, with the transforms of the frame.
    public const int Global = 0;

    public int Count => ModularAc(Groups);

    public static int VarDctDc(int dcGroup) => 1 + dcGroup;

    public int ModularDc(int dcGroup) => 1 + DcGroups + dcGroup;

    public int AcMetadata(int dcGroup) => 1 + (2 * DcGroups) + dcGroup;

    public int QuantTable(int table) => 1 + (3 * DcGroups) + table;

    public int ModularAc(int group) => 1 + (3 * DcGroups) + QuantTables + group;
}
