// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/obu.c, av1/decoder/decodeframe.c, av1/common/av1_common_int.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// seq_force_screen_content_tools and seq_force_integer_mv: SELECT_SCREEN_CONTENT_TOOLS and SELECT_INTEGER_MV.
internal static class Av1Select
{
    internal const int Select = 2;
}

internal sealed class OperatingPoint
{
    internal int Idc;
    internal int SeqLevelIdx;
    internal int SeqTier;
    internal bool DecoderModelPresent;
    internal uint DecoderBufferDelay;
    internal uint EncoderBufferDelay;
    internal bool LowDelayModeFlag;
    internal bool InitialDisplayDelayPresent;
    internal int InitialDisplayDelayMinus1;
}

// The sequence header's syntax elements and derived values (AV1 specification 5.5), as libaom's SequenceHeader keeps
// them; elements a header does not code hold the values the specification infers.
internal sealed class SequenceHeader
{
    internal int Profile;
    internal bool StillPicture;
    internal bool ReducedStillPictureHeader;
    internal bool TimingInfoPresent;
    internal uint NumUnitsInDisplayTick;
    internal uint TimeScale;
    internal bool EqualPictureInterval;
    internal uint NumTicksPerPictureMinus1;
    internal bool DecoderModelInfoPresent;
    internal int BufferDelayLengthMinus1;
    internal uint NumUnitsInDecodingTick;
    internal int BufferRemovalTimeLengthMinus1;
    internal int FramePresentationTimeLengthMinus1;
    internal bool InitialDisplayDelayPresent;
    internal OperatingPoint[] OperatingPoints = [];
    internal int FrameWidthBits;
    internal int FrameHeightBits;
    internal int MaxFrameWidth;
    internal int MaxFrameHeight;
    internal bool FrameIdNumbersPresent;
    internal int DeltaFrameIdLengthMinus2;
    internal int AdditionalFrameIdLengthMinus1;
    internal bool Use128x128Superblock;
    internal bool EnableFilterIntra;
    internal bool EnableIntraEdgeFilter;
    internal bool EnableInterintraCompound;
    internal bool EnableMaskedCompound;
    internal bool EnableWarpedMotion;
    internal bool EnableDualFilter;
    internal bool EnableOrderHint;
    internal bool EnableJntComp;
    internal bool EnableRefFrameMvs;
    internal bool SeqChooseScreenContentTools;
    internal int SeqForceScreenContentTools;
    internal bool SeqChooseIntegerMv;
    internal int SeqForceIntegerMv;
    internal int OrderHintBits;
    internal bool EnableSuperres;
    internal bool EnableCdef;
    internal bool EnableRestoration;
    internal bool HighBitdepth;
    internal bool TwelveBit;
    internal int BitDepth;
    internal bool MonoChrome;
    internal bool ColorDescriptionPresent;
    internal int ColorPrimaries;
    internal int TransferCharacteristics;
    internal int MatrixCoefficients;
    internal bool ColorRange;
    internal int SubsamplingX;
    internal int SubsamplingY;
    internal int ChromaSamplePosition;
    internal bool SeparateUvDeltaQ;
    internal bool FilmGrainParamsPresent;

    internal int NumPlanes => MonoChrome ? 1 : 3;

    // frame_id_length; 0 when frame ids are absent.
    internal int FrameIdLength => FrameIdNumbersPresent ? AdditionalFrameIdLengthMinus1 + DeltaFrameIdLengthMinus2 + 3 : 0;

    // obu.c are_seq_headers_consistent: every element but the operating points' decoder model parameters (op_params).
    // libaom keeps no color_description_present_flag, only the values, which are 2/2/2 when it is absent; so an absent
    // description and one of unspecified values are the same header.
    internal bool ConsistentWith(SequenceHeader other) =>
        Profile == other.Profile
        && StillPicture == other.StillPicture
        && ReducedStillPictureHeader == other.ReducedStillPictureHeader
        && TimingInfoPresent == other.TimingInfoPresent
        && NumUnitsInDisplayTick == other.NumUnitsInDisplayTick
        && TimeScale == other.TimeScale
        && EqualPictureInterval == other.EqualPictureInterval
        && NumTicksPerPictureMinus1 == other.NumTicksPerPictureMinus1
        && DecoderModelInfoPresent == other.DecoderModelInfoPresent
        && BufferDelayLengthMinus1 == other.BufferDelayLengthMinus1
        && NumUnitsInDecodingTick == other.NumUnitsInDecodingTick
        && BufferRemovalTimeLengthMinus1 == other.BufferRemovalTimeLengthMinus1
        && FramePresentationTimeLengthMinus1 == other.FramePresentationTimeLengthMinus1
        && InitialDisplayDelayPresent == other.InitialDisplayDelayPresent
        && OperatingPoints.Length == other.OperatingPoints.Length
        && OperatingPoints
            .Zip(other.OperatingPoints)
            .All(p =>
                p.First.Idc == p.Second.Idc && p.First.SeqLevelIdx == p.Second.SeqLevelIdx && p.First.SeqTier == p.Second.SeqTier
            )
        && FrameWidthBits == other.FrameWidthBits
        && FrameHeightBits == other.FrameHeightBits
        && MaxFrameWidth == other.MaxFrameWidth
        && MaxFrameHeight == other.MaxFrameHeight
        && FrameIdNumbersPresent == other.FrameIdNumbersPresent
        && DeltaFrameIdLengthMinus2 == other.DeltaFrameIdLengthMinus2
        && AdditionalFrameIdLengthMinus1 == other.AdditionalFrameIdLengthMinus1
        && Use128x128Superblock == other.Use128x128Superblock
        && EnableFilterIntra == other.EnableFilterIntra
        && EnableIntraEdgeFilter == other.EnableIntraEdgeFilter
        && EnableInterintraCompound == other.EnableInterintraCompound
        && EnableMaskedCompound == other.EnableMaskedCompound
        && EnableWarpedMotion == other.EnableWarpedMotion
        && EnableDualFilter == other.EnableDualFilter
        && EnableOrderHint == other.EnableOrderHint
        && EnableJntComp == other.EnableJntComp
        && EnableRefFrameMvs == other.EnableRefFrameMvs
        && SeqChooseScreenContentTools == other.SeqChooseScreenContentTools
        && SeqForceScreenContentTools == other.SeqForceScreenContentTools
        && SeqChooseIntegerMv == other.SeqChooseIntegerMv
        && SeqForceIntegerMv == other.SeqForceIntegerMv
        && OrderHintBits == other.OrderHintBits
        && EnableSuperres == other.EnableSuperres
        && EnableCdef == other.EnableCdef
        && EnableRestoration == other.EnableRestoration
        && BitDepth == other.BitDepth
        && MonoChrome == other.MonoChrome
        && ColorPrimaries == other.ColorPrimaries
        && TransferCharacteristics == other.TransferCharacteristics
        && MatrixCoefficients == other.MatrixCoefficients
        && ColorRange == other.ColorRange
        && SubsamplingX == other.SubsamplingX
        && SubsamplingY == other.SubsamplingY
        && ChromaSamplePosition == other.ChromaSamplePosition
        && SeparateUvDeltaQ == other.SeparateUvDeltaQ
        && FilmGrainParamsPresent == other.FilmGrainParamsPresent;
}

// obu.c read_sequence_header_obu with decodeframe.c av1_read_sequence_header, av1_read_color_config and the timing and
// decoder model readers. libaom's AOM_CODEC_UNSUP_BITSTREAM is UnsupportedFormatException, AOM_CODEC_CORRUPT_FRAME
// MalformedFileException.
internal static class SequenceHeaderReader
{
    private const int MaxProfile = 2;

    // SEQ_LEVEL_4_0: the first level that codes seq_tier.
    private const int FirstTieredLevel = 8;

    private const int MaxFrameIdLength = 16;

    // The whole payload of a sequence header OBU: the header, its trailing bits, then only zero bytes.
    internal static SequenceHeader Read(ReadOnlySpan<byte> payload)
    {
        var r = new BitReader(payload);
        var s = new SequenceHeader { Profile = r.ReadLiteral(3) };
        if (s.Profile > MaxProfile)
            throw new UnsupportedFormatException($"AV1 profile {s.Profile} is not defined.");
        s.StillPicture = r.ReadFlag();
        s.ReducedStillPictureHeader = r.ReadFlag();
        if (!s.StillPicture && s.ReducedStillPictureHeader)
            throw new UnsupportedFormatException("An AV1 sequence with a reduced still picture header is not a still picture.");

        if (s.ReducedStillPictureHeader)
            s.OperatingPoints = [new OperatingPoint { SeqLevelIdx = ReadLevel(ref r, 0) }];
        else
            ReadOperatingPoints(ref r, s);

        ReadFrameSizeAndTools(ref r, s);
        ReadColorConfig(ref r, s);
        s.FilmGrainParamsPresent = r.ReadFlag();
        r.CheckTrailingBits();
        ObuReader.CheckPadding(payload, r.BytesRead);
        return s;
    }

    private static void ReadOperatingPoints(ref BitReader r, SequenceHeader s)
    {
        s.TimingInfoPresent = r.ReadFlag();
        if (s.TimingInfoPresent)
        {
            s.NumUnitsInDisplayTick = r.ReadUnsignedLiteral(32);
            s.TimeScale = r.ReadUnsignedLiteral(32);
            if (s.NumUnitsInDisplayTick == 0 || s.TimeScale == 0)
                throw new UnsupportedFormatException("AV1 num_units_in_display_tick and time_scale must be greater than 0.");
            s.EqualPictureInterval = r.ReadFlag();
            if (s.EqualPictureInterval)
            {
                s.NumTicksPerPictureMinus1 = r.ReadUvlc();
                if (s.NumTicksPerPictureMinus1 == uint.MaxValue)
                    throw new UnsupportedFormatException("AV1 num_ticks_per_picture_minus_1 cannot be (1 << 32) - 1.");
            }

            s.DecoderModelInfoPresent = r.ReadFlag();
            if (s.DecoderModelInfoPresent)
            {
                s.BufferDelayLengthMinus1 = r.ReadLiteral(5);
                s.NumUnitsInDecodingTick = r.ReadUnsignedLiteral(32);
                s.BufferRemovalTimeLengthMinus1 = r.ReadLiteral(5);
                s.FramePresentationTimeLengthMinus1 = r.ReadLiteral(5);
            }
        }

        s.InitialDisplayDelayPresent = r.ReadFlag();
        int count = r.ReadLiteral(5) + 1;
        s.OperatingPoints = new OperatingPoint[count];
        for (int i = 0; i < count; i++)
        {
            var op = new OperatingPoint { Idc = r.ReadLiteral(12) };
            op.SeqLevelIdx = ReadLevel(ref r, i);
            op.SeqTier = op.SeqLevelIdx >= FirstTieredLevel ? r.ReadBit() : 0;
            if (s.DecoderModelInfoPresent)
            {
                op.DecoderModelPresent = r.ReadFlag();
                if (op.DecoderModelPresent)
                {
                    int length = s.BufferDelayLengthMinus1 + 1;
                    op.DecoderBufferDelay = r.ReadUnsignedLiteral(length);
                    op.EncoderBufferDelay = r.ReadUnsignedLiteral(length);
                    op.LowDelayModeFlag = r.ReadFlag();
                }
            }

            if (s.InitialDisplayDelayPresent)
            {
                op.InitialDisplayDelayPresent = r.ReadFlag();
                if (op.InitialDisplayDelayPresent)
                {
                    op.InitialDisplayDelayMinus1 = r.ReadLiteral(4);
                    if (op.InitialDisplayDelayMinus1 + 1 > 10)
                        throw new UnsupportedFormatException("AV1 does not support more than 10 decoded frames delay.");
                }
            }

            s.OperatingPoints[i] = op;
        }
    }

    // read_bitstream_level with is_valid_seq_level_idx (CONFIG_CWG_C013 on, as encoders write levels 7.0 to 7.3): levels
    // 2.0 to 7.3 that are defined, and 31.
    private static int ReadLevel(ref BitReader r, int index)
    {
        int level = r.ReadLiteral(5);
        bool valid = level == 31 || (level < 16 && level is not (2 or 3 or 6 or 7 or 10 or 11)) || level is >= 16 and <= 23;
        if (!valid)
            throw new UnsupportedFormatException($"Value {level} of AV1 seq_level_idx[{index}] is not yet defined.");
        return level;
    }

    private static void ReadFrameSizeAndTools(ref BitReader r, SequenceHeader s)
    {
        s.FrameWidthBits = r.ReadLiteral(4) + 1;
        s.FrameHeightBits = r.ReadLiteral(4) + 1;
        s.MaxFrameWidth = r.ReadLiteral(s.FrameWidthBits) + 1;
        s.MaxFrameHeight = r.ReadLiteral(s.FrameHeightBits) + 1;
        if (!s.ReducedStillPictureHeader)
            s.FrameIdNumbersPresent = r.ReadFlag();
        if (s.FrameIdNumbersPresent)
        {
            s.DeltaFrameIdLengthMinus2 = r.ReadLiteral(4);
            s.AdditionalFrameIdLengthMinus1 = r.ReadLiteral(3);
            if (s.FrameIdLength > MaxFrameIdLength)
                throw new MalformedFileException("An AV1 sequence header gives an invalid frame_id_length.");
        }

        s.Use128x128Superblock = r.ReadFlag();
        s.EnableFilterIntra = r.ReadFlag();
        s.EnableIntraEdgeFilter = r.ReadFlag();
        if (s.ReducedStillPictureHeader)
        {
            s.SeqForceScreenContentTools = Av1Select.Select;
            s.SeqForceIntegerMv = Av1Select.Select;
        }
        else
        {
            s.EnableInterintraCompound = r.ReadFlag();
            s.EnableMaskedCompound = r.ReadFlag();
            s.EnableWarpedMotion = r.ReadFlag();
            s.EnableDualFilter = r.ReadFlag();
            s.EnableOrderHint = r.ReadFlag();
            if (s.EnableOrderHint)
            {
                s.EnableJntComp = r.ReadFlag();
                s.EnableRefFrameMvs = r.ReadFlag();
            }

            s.SeqChooseScreenContentTools = r.ReadFlag();
            s.SeqForceScreenContentTools = s.SeqChooseScreenContentTools ? Av1Select.Select : r.ReadBit();
            if (s.SeqForceScreenContentTools > 0)
            {
                s.SeqChooseIntegerMv = r.ReadFlag();
                s.SeqForceIntegerMv = s.SeqChooseIntegerMv ? Av1Select.Select : r.ReadBit();
            }
            else
            {
                s.SeqForceIntegerMv = Av1Select.Select;
            }

            if (s.EnableOrderHint)
                s.OrderHintBits = r.ReadLiteral(3) + 1;
        }

        s.EnableSuperres = r.ReadFlag();
        s.EnableCdef = r.ReadFlag();
        s.EnableRestoration = r.ReadFlag();
    }

    // av1_read_color_config with read_bitdepth.
    private static void ReadColorConfig(ref BitReader r, SequenceHeader s)
    {
        s.HighBitdepth = r.ReadFlag();
        if (s.Profile == 2 && s.HighBitdepth)
        {
            s.TwelveBit = r.ReadFlag();
            s.BitDepth = s.TwelveBit ? 12 : 10;
        }
        else
        {
            s.BitDepth = s.HighBitdepth ? 10 : 8;
        }

        s.MonoChrome = s.Profile != 1 && r.ReadFlag();
        s.ColorDescriptionPresent = r.ReadFlag();
        if (s.ColorDescriptionPresent)
        {
            s.ColorPrimaries = r.ReadLiteral(8);
            s.TransferCharacteristics = r.ReadLiteral(8);
            s.MatrixCoefficients = r.ReadLiteral(8);
        }
        else
        {
            s.ColorPrimaries = 2;
            s.TransferCharacteristics = 2;
            s.MatrixCoefficients = 2;
        }

        if (s.MonoChrome)
        {
            s.ColorRange = r.ReadFlag();
            s.SubsamplingX = 1;
            s.SubsamplingY = 1;
            return;
        }

        // BT.709 primaries, the sRGB transfer and the identity matrix: sRGB, full range 4:4:4.
        if (s.ColorPrimaries == 1 && s.TransferCharacteristics == 13 && s.MatrixCoefficients == 0)
        {
            s.ColorRange = true;
            if (!(s.Profile == 1 || (s.Profile == 2 && s.BitDepth == 12)))
                throw new UnsupportedFormatException("The sRGB colour space is not compatible with the AV1 profile.");
        }
        else
        {
            s.ColorRange = r.ReadFlag();
            if (s.Profile == 0)
            {
                s.SubsamplingX = 1;
                s.SubsamplingY = 1;
            }
            else if (s.Profile == 2)
            {
                if (s.BitDepth == 12)
                {
                    s.SubsamplingX = r.ReadBit();
                    s.SubsamplingY = s.SubsamplingX != 0 ? r.ReadBit() : 0;
                }
                else
                {
                    s.SubsamplingX = 1;
                }
            }

            if (s.MatrixCoefficients == 0 && (s.SubsamplingX != 0 || s.SubsamplingY != 0))
                throw new UnsupportedFormatException("The identity matrix needs 4:4:4 chroma in AV1.");
            if (s.SubsamplingX != 0 && s.SubsamplingY != 0)
                s.ChromaSamplePosition = r.ReadLiteral(2);
        }

        s.SeparateUvDeltaQ = r.ReadFlag();
    }
}
