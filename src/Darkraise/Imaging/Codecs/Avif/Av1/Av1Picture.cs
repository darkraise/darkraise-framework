using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1;

// One plane of samples, row-major with stride Width, at every depth; allocated through AllocationHook so Serving's
// measure sees it.
internal sealed record Av1Plane(int Width, int Height, int BitDepth)
{
    public ushort[] Samples { get; } = AllocationHook.Allocate<ushort>((long)Width * Height);
}

// A picture as the AV1 encoder takes and reconstructs it: U and V are null for Mono.
internal sealed record Av1Picture(Av1Plane Y, Av1Plane? U, Av1Plane? V, Av1ChromaLayout Layout);

internal enum Av1ChromaLayout
{
    Mono,
    Y420,
    Y422,
    Y444,
}

// One AV1 stream's coding choices; the colour fields are the CICP code points the sequence header carries.
internal sealed record Av1EncodeSettings
{
    public int BaseQIndex { get; init; }

    public int Speed { get; init; } = 6;

    public int BitDepth { get; init; } = 8;

    public Av1ChromaLayout Layout { get; init; } = Av1ChromaLayout.Y420;

    public bool Lossless { get; init; }

    public bool StillPicture { get; init; } = true;

    public int MatrixCoefficients { get; init; } = 6;

    public int ColourPrimaries { get; init; } = 1;

    public int TransferCharacteristics { get; init; } = 13;

    public bool FullRange { get; init; } = true;

    // A test seam: every block takes the shape whose largest transform under TX_MODE_LARGEST is this size and type.
    internal (TxSize Size, TxType Type)? ForcedTransform { get; init; }

    // A test seam: every luma block predicts with this mode, coded angle delta (-3 to 3) and filter intra mode
    // (DC_PRED only).
    internal (PredictionMode Mode, int AngleDelta, FilterIntraMode? Filter)? ForcedMode { get; init; }
}
