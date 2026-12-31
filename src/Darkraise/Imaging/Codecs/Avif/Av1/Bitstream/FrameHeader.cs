// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodeframe.c, av1/common/av1_common_int.h, aom_dsp/grain_params.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

internal static class FrameType
{
    internal const int Key = 0;

    internal const int Inter = 1;

    internal const int IntraOnly = 2;

    internal const int Switch = 3;
}

// RestorationType: RESTORE_NONE, RESTORE_WIENER, RESTORE_SGRPROJ, RESTORE_SWITCHABLE.
internal static class RestorationType
{
    internal const int None = 0;

    internal const int Wiener = 1;

    internal const int Sgrproj = 2;

    internal const int Switchable = 3;
}

// TX_MODE.
internal static class TxMode
{
    internal const int Only4x4 = 0;

    internal const int Largest = 1;

    internal const int Select = 2;
}

// aom_film_grain_t as film_grain_params() codes it. Scaling points and AR coefficients hold only the coded entries;
// AR coefficients are signed (the coded value minus 128).
internal sealed class FilmGrainParams
{
    internal bool ApplyGrain;
    internal int GrainSeed;
    internal bool UpdateGrain;
    internal (int Value, int Scaling)[] PointsY = [];
    internal bool ChromaScalingFromLuma;
    internal (int Value, int Scaling)[] PointsCb = [];
    internal (int Value, int Scaling)[] PointsCr = [];
    internal int ScalingShift;
    internal int ArCoeffLag;
    internal int[] ArCoeffsY = [];
    internal int[] ArCoeffsCb = [];
    internal int[] ArCoeffsCr = [];
    internal int ArCoeffShift;
    internal int GrainScaleShift;
    internal int CbMult;
    internal int CbLumaMult;
    internal int CbOffset;
    internal int CrMult;
    internal int CrLumaMult;
    internal int CrOffset;
    internal bool OverlapFlag;
    internal bool ClipToRestrictedRange;

    // The parameters of another frame with a seed of this one's own (update_grain 0).
    internal FilmGrainParams WithSeed(int seed)
    {
        var copy = (FilmGrainParams)MemberwiseClone();
        copy.GrainSeed = seed;
        copy.UpdateGrain = false;
        return copy;
    }
}

// The tile layout tile_info() codes, with the limits it was coded against (av1_get_tile_limits).
internal sealed class TileInfo
{
    internal bool UniformSpacing;
    internal int MinLog2Cols;
    internal int MaxLog2Cols;
    internal int MinLog2Rows;
    internal int MaxLog2Rows;
    internal int ColsLog2;
    internal int RowsLog2;
    internal int[] MiColStarts = [];
    internal int[] MiRowStarts = [];
    internal int ContextUpdateTileId;
    internal int TileSizeBytes;

    internal int Cols => MiColStarts.Length - 1;

    internal int Rows => MiRowStarts.Length - 1;

    internal int Count => Cols * Rows;
}

// INTERP_FILTER, as the frame header and the switchable_interp symbol code it.
internal static class InterpolationFilter
{
    internal const int Regular = 0;

    internal const int Smooth = 1;

    internal const int Sharp = 2;

    internal const int Bilinear = 3;

    internal const int Switchable = 4;
}

// The uncompressed header (AV1 specification 5.9), as libaom's read_uncompressed_header reads it.
internal sealed class FrameHeader
{
    internal const int RefFrames = 8;

    internal const int MaxSegments = 8;

    internal const int SegmentFeatures = 8;

    internal const int PrimaryRefNone = 7;

    internal const int AllFrames = 0xFF;

    // INTER_REFS_PER_FRAME: LAST_FRAME to ALTREF_FRAME.
    internal const int InterRefs = 7;

    internal bool ShowExistingFrame;
    internal int FrameToShowMapIdx;
    internal uint FramePresentationTime;
    internal int DisplayFrameId;
    internal int FrameType;
    internal bool ShowFrame;
    internal bool ShowableFrame;
    internal bool ErrorResilientMode;

    internal bool DisableCdfUpdate;
    internal bool AllowScreenContentTools;
    internal bool ForceIntegerMv;
    internal int CurrentFrameId;
    internal bool FrameSizeOverrideFlag;
    internal int OrderHint;

    // spatial_id of the OBU the header came in.
    internal int SpatialId;
    internal int PrimaryRefFrame = PrimaryRefNone;
    internal bool BufferRemovalTimePresent;
    internal uint[] BufferRemovalTime = [];
    internal bool AllowIntrabc;
    internal int RefreshFrameFlags;
    internal int[]? RefOrderHint;

    // Inter and switch frames: the slot of each reference (ref_frame_idx) and the order hint of the frame in it.
    internal int[] RefFrameIdx = new int[InterRefs];
    internal int[] ReferenceOrderHints = new int[InterRefs];
    internal bool AllowHighPrecisionMv;
    internal int InterpolationFilter;
    internal bool IsMotionModeSwitchable;
    internal bool UseRefFrameMvs;
    internal bool ReferenceSelect;
    internal bool SkipModePresent;

    // SkipModeFrame, as indexes into RefFrameIdx.
    internal int[] SkipModeRefs = new int[2];
    internal bool AllowWarpedMotion;
    internal WarpModel[] GlobalMotion = s_noGlobalMotion;

    internal int FrameWidth;
    internal int FrameHeight;
    internal int UpscaledWidth;
    internal bool UseSuperres;
    internal int SuperresDenom = 8;
    internal int MiCols;
    internal int MiRows;
    internal bool RenderAndFrameSizeDifferent;
    internal int RenderWidth;
    internal int RenderHeight;
    internal bool DisableFrameEndUpdateCdf;
    internal TileInfo Tiles = new();

    internal int BaseQIdx;
    internal bool DeltaQYDcCoded;
    internal int DeltaQYDc;
    internal bool DiffUvDelta;
    internal bool DeltaQUDcCoded;
    internal int DeltaQUDc;
    internal bool DeltaQUAcCoded;
    internal int DeltaQUAc;
    internal bool DeltaQVDcCoded;
    internal int DeltaQVDc;
    internal bool DeltaQVAcCoded;
    internal int DeltaQVAc;
    internal bool UsingQmatrix;
    internal int QmY;
    internal int QmU;
    internal int QmV;

    internal bool SegmentationEnabled;
    internal bool SegmentationUpdateMap;
    internal bool SegmentationTemporalUpdate;

    // feature_value as coded, before clamping, by segment * 8 + feature; 0 where the feature is off.
    internal int[] FeatureValue = new int[MaxSegments * SegmentFeatures];
    internal bool[,] FeatureEnabled = new bool[MaxSegments, SegmentFeatures];
    internal int[,] FeatureData = new int[MaxSegments, SegmentFeatures];
    internal int LastActiveSegId;
    internal bool SegIdPreSkip;

    internal bool DeltaQPresent;
    internal int DeltaQResLog2;
    internal bool DeltaLfPresent;
    internal int DeltaLfResLog2;
    internal bool DeltaLfMulti;
    internal bool[] Lossless = new bool[MaxSegments];
    internal bool CodedLossless;
    internal bool AllLossless;

    // loop_filter_level[0..3]: Y vertical, Y horizontal, U, V.
    internal int[] LoopFilterLevel = new int[4];
    internal int LoopFilterSharpness;
    internal bool LoopFilterDeltaEnabled;
    internal bool LoopFilterDeltaUpdate;
    internal bool[] UpdateRefDelta = new bool[RefFrames];
    internal bool[] UpdateModeDelta = new bool[2];
    internal int[] LoopFilterRefDeltas = [.. DefaultRefDeltas];
    internal int[] LoopFilterModeDeltas = new int[2];

    internal int CdefDamping = 3;
    internal int CdefBits;
    internal int[] CdefYPriStrength = new int[8];
    internal int[] CdefYSecStrength = new int[8];
    internal int[] CdefUvPriStrength = new int[8];
    internal int[] CdefUvSecStrength = new int[8];

    internal int[] LrType = new int[3];
    internal int[] FrameRestorationType = new int[3];
    internal bool UsesLr;
    internal int LrUnitShift;
    internal int LrUnitExtraShift;
    internal int LrUvShift;
    internal int[] LoopRestorationSize = new int[3];

    internal int TxMode;
    internal bool ReducedTxSet;

    // Null when the sequence has no film grain or the frame is neither shown nor showable.
    internal FilmGrainParams? FilmGrain;

    // av1_set_default_ref_deltas, in REF_FRAMES order: INTRA_FRAME 1, GOLDEN_FRAME, ALTREF2_FRAME and ALTREF_FRAME -1.
    internal static readonly int[] DefaultRefDeltas = [1, 0, 0, 0, -1, 0, -1, -1];

    private static readonly WarpModel[] s_noGlobalMotion = [.. Enumerable.Repeat(WarpModel.Identity, InterRefs)];

    internal bool IsInter => !FrameIsIntra;

    internal bool FrameIsIntra => FrameType is Bitstream.FrameType.Key or Bitstream.FrameType.IntraOnly;
}

// What a reference slot keeps that a later frame header reads: show_existing_frame's frame type, showability and
// film grain, the frame id and validity libaom checks frame ids against, and the header the frame was coded with.
internal sealed record ReferenceSlotHeader(
    int FrameType,
    bool Showable,
    FilmGrainParams? FilmGrain,
    int FrameId,
    int OrderHint,
    FrameHeader Header
);

// The header-level state of the eight reference slots across the frames of a sequence.
internal sealed class FrameHeaderState
{
    internal readonly ReferenceSlotHeader?[] Slots = new ReferenceSlotHeader?[FrameHeader.RefFrames];

    // pbi->valid_for_referencing.
    internal readonly bool[] ValidForReferencing = new bool[FrameHeader.RefFrames];

    // cm->current_frame_id, and whether a frame has been decoded since the sequence started (decoding_first_frame).
    internal int CurrentFrameId;
    internal bool DecodedFrame;

    // The reference update of a frame header (the specification's reference frame update process, libaom's
    // update_ref_frame_id and update_frame_buffers): every slot of refresh_frame_flags takes the frame.
    internal void Refresh(FrameHeader header, SequenceHeader sequence)
    {
        FrameHeader coded = header.ShowExistingFrame ? Slots[header.FrameToShowMapIdx]!.Header : header;
        var saved = new ReferenceSlotHeader(
            header.FrameType,
            header.ShowableFrame,
            header.FilmGrain,
            header.CurrentFrameId,
            header.OrderHint,
            coded
        );
        for (int slot = 0; slot < FrameHeader.RefFrames; slot++)
        {
            if (((header.RefreshFrameFlags >> slot) & 1) == 0)
                continue;
            Slots[slot] = saved;
            if (sequence.FrameIdNumbersPresent)
                ValidForReferencing[slot] = true;
        }

        DecodedFrame = true;
    }
}
