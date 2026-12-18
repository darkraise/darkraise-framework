namespace Darkraise.Imaging.Codecs.JpegXl;

// Where the JPEG XL codec checks its cancellation token (D11); the value is the progress the check reports: a box's
// offset, a frame, group, pass or transform index, a row, a sample or chunk start, a patch or spline index, a JPEG
// marker or MCU row, or the rebuilt JPEG's length.
internal enum JxlCheckpoint
{
    Box,
    MetadataBox,
    GlobalSymbols,
    FrameHeader,
    Frame,
    LfGroup,
    Group,
    Pass,
    AcMetadataRow,
    AcBlockRow,
    ModularRow,
    ModularToFloat,
    Transform,
    Rct,
    Palette,
    Squeeze,
    PatchReference,
    PatchRead,
    PatchRow,
    PatchDraw,
    SplineRead,
    SplineCurve,
    SplinePoint,
    SplineSegment,
    SplineRow,
    Noise,
    NoiseRow,
    Gaborish,
    Epf,
    Upsampling,
    ChromaUpsampling,
    YCbCr,
    Xyb,
    FromLinear,
    Spot,
    Blending,
    OutputBand,
    ExtraChannelRow,
    JpegData,
    JpegMarker,
    JpegMcuRow,
    JpegBytes,
}

// Tests record the cadence through Hook, which runs after the token is checked.
internal static class JxlCheckpoints
{
    // The rebuilt JPEG's bytes between two JpegBytes checks.
    internal const int JpegBytesInterval = 1 << 16;

    [ThreadStatic]
    internal static Action<JxlCheckpoint, long>? Hook;

    internal static void Check(JxlCheckpoint checkpoint, long value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(checkpoint, value);
    }
}
