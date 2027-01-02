using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>How a picture is written.</summary>
internal sealed record Av1FramePlan
{
    /// <summary>Whether it needs no other picture.</summary>
    internal bool IsKey { get; init; }

    /// <summary>Whether it is shown now. Others are shown later.</summary>
    internal bool IsShown { get; init; } = true;

    /// <summary>Which picture of the video it is; of larger numbers the last eight bits.</summary>
    internal int Order { get; init; }

    /// <summary>The places of the seven pictures it is made from: up to four from before, and three from behind.</summary>
    internal int[] References { get; init; } = new int[FrameHeader.InterRefs];

    /// <summary>The vectors that were found for them before, for squares of 16 x 16 pixels.</summary>
    internal Vector[]?[] Guesses { get; init; } = new Vector[FrameHeader.InterRefs][];

    /// <summary>From which of the seven the odds are taken, or 7 for none.</summary>
    internal int Odds { get; init; } = FrameHeader.PrimaryRefNone;

    /// <summary>In which places it is kept, as bits.</summary>
    internal int Kept { get; init; }

    /// <summary>The number of the step between values, from 1 to 255.</summary>
    internal int Step { get; init; }
}

/// <summary>Writes the headers of a stream.</summary>
/// <remarks>
/// They are read again by the decoder's readers, so that what is encoded follows the same numbers as what is decoded.
/// </remarks>
internal sealed class Av1StreamWriter
{
    /// <summary>How many bits the order of a picture has. The numbers of pictures that need one another differ by less than half of what they hold.</summary>
    internal const int OrderBits = 8;

    // Smaller pictures are in no level but that without limits (A.3).
    private const int LeastOfLevels = 8;

    private readonly FrameHeaderState _state = new();

    internal Av1StreamWriter(int width, int height, int depth, CicpColour? color, double rate, int bitRate = 0)
    {
        SequenceData = WriteSequence(new SizeI(width, height), depth, color, rate, bitRate);
        Obu obu = ObuReader.Read(SequenceData, 0);
        Sequence = SequenceHeaderReader.Read(SequenceData.AsSpan(obu.PayloadOffset, obu.PayloadLength));
        Tiles = FrameHeaderWriter.Tiles(
            FrameHeaderWriter.MiUnits(width),
            FrameHeaderWriter.MiUnits(height),
            // Players decode the columns of a large picture at the same time.
            (long)width * height
            > 3_000_000
                ? 1
                : 0
        );
    }

    internal byte[] SequenceData { get; }

    internal SequenceHeader Sequence { get; }

    internal TileLayout Tiles { get; }

    /// <summary>Gives what a track tells about all its packets.</summary>
    internal byte[] MakeConfiguration()
    {
        OperatingPoint point = Sequence.OperatingPoints[0];
        return
        [
            0x81,
            (byte)(Sequence.Profile << 5 | point.SeqLevelIdx),
            (byte)((Sequence.BitDepth > 8 ? 1 : 0) << 6 | Sequence.SubsamplingX << 3 | Sequence.SubsamplingY << 2),
            0,
            .. SequenceData,
        ];
    }

    private static byte[] WriteSequence(SizeI size, int depth, CicpColour? color, double rate, int bitRate)
    {
        var settings = new Av1EncodeSettings
        {
            BitDepth = depth,
            StillPicture = false,
            ColourPrimaries = color?.Primaries ?? 2,
            TransferCharacteristics = color?.Transfer ?? 2,
            MatrixCoefficients = color?.Matrix ?? 2,
            FullRange = color?.FullRange ?? false,
        };
        int profile = Av1Profiles.For(depth, settings.Layout),
            level = Math.Min(size.Width, size.Height) < LeastOfLevels
                ? Av1Levels.Max
                : Av1Levels.Select(size, 2, Math.Clamp(rate, 1, 300), bitRate),
            widthBits = Math.Max(BitOperations.Log2((uint)(size.Width - 1)) + 1, 1),
            heightBits = Math.Max(BitOperations.Log2((uint)(size.Height - 1)) + 1, 1);
        var w = new BitWriter();
        w.WriteLiteral(profile, 3);
        w.WriteBit(false); // still_picture
        w.WriteBit(false); // reduced_still_picture_header
        w.WriteBit(false); // timing_info_present_flag
        w.WriteBit(false); // initial_display_delay_present_flag
        w.WriteLiteral(0, 5); // operating_points_cnt_minus_1
        w.WriteLiteral(0, 12); // operating_point_idc[0]
        w.WriteLiteral(level, 5);
        if (level >= Av1Levels.FirstTiered)
            w.WriteBit(false); // seq_tier[0]
        w.WriteLiteral(widthBits - 1, 4);
        w.WriteLiteral(heightBits - 1, 4);
        w.WriteLiteral(size.Width - 1, widthBits);
        w.WriteLiteral(size.Height - 1, heightBits);
        w.WriteBit(false); // frame_id_numbers_present_flag
        w.WriteBit(false); // use_128x128_superblock
        w.WriteBit(false); // enable_filter_intra
        w.WriteBit(true); // enable_intra_edge_filter
        w.WriteBit(false); // enable_interintra_compound
        w.WriteBit(false); // enable_masked_compound
        w.WriteBit(false); // enable_warped_motion
        w.WriteBit(false); // enable_dual_filter
        w.WriteBit(true); // enable_order_hint
        w.WriteBit(false); // enable_jnt_comp
        w.WriteBit(true); // enable_ref_frame_mvs
        w.WriteBit(false); // seq_choose_screen_content_tools
        w.WriteBit(false); // seq_force_screen_content_tools
        w.WriteLiteral(OrderBits - 1, 3); // order_hint_bits_minus_1
        w.WriteBit(false); // enable_superres
        w.WriteBit(true); // enable_cdef
        w.WriteBit(false); // enable_restoration
        Av1SequenceHeader.WriteColorConfig(w, settings, profile);
        w.WriteBit(false); // film_grain_params_present
        w.AddTrailingBits();
        return ObuWriter.Write(ObuType.SequenceHeader, w.ToArray());
    }

    /// <summary>Begins with a picture, whose edges are not smoothed yet, and which later ones can need.</summary>
    internal FrameHeader Begin(Av1FramePlan plan)
    {
        byte[] data = WriteFrame(plan, new int[4], null, 1, !plan.IsKey && CanSkipModes(plan));
        if (plan.IsKey && plan.IsShown)
            Array.Clear(_state.ValidForReferencing);
        FrameHeader header = FrameHeaderReader.Read(data, Sequence, _state, 0, 0, true, out _);
        _state.Refresh(header, Sequence);
        return header;
    }

    /// <summary>Ends with a picture. Others may have begun since.</summary>
    internal byte[] End(Av1FramePlan plan, FrameHeader header, CdefParams? directions, IReadOnlyList<byte[]> tiles)
    {
        int bytes = FrameHeaderWriter.TileSizeBytes(tiles);
        byte[] frame = WriteFrame(plan, header.LoopFilterLevel, directions, bytes, header.SkipModePresent);
        return FrameHeaderWriter.WriteFrameObu(frame, tiles, bytes);
    }

    /// <summary>Writes that a picture that was kept is to be shown.</summary>
    internal static byte[] WriteShown(int place)
    {
        var w = new BitWriter();
        w.WriteBit(true); // show_existing_frame
        w.WriteLiteral(place, 3);
        w.AddTrailingBits();
        return ObuWriter.Write(ObuType.FrameHeader, w.ToArray());
    }

    private byte[] WriteFrame(Av1FramePlan plan, int[] levels, CdefParams? directions, int tileSizeBytes, bool canSkipModes)
    {
        var w = new BitWriter();
        w.WriteBit(false); // show_existing_frame
        w.WriteLiteral(plan.IsKey ? FrameType.Key : FrameType.Inter, 2);
        w.WriteBit(plan.IsShown);
        if (!plan.IsShown)
            w.WriteBit(true); // showable_frame
        bool isAlone = plan.IsKey && plan.IsShown;
        if (!isAlone)
            w.WriteBit(false); // error_resilient_mode
        w.WriteBit(false); // disable_cdf_update
        w.WriteBit(false); // frame_size_override_flag
        w.WriteLiteral(plan.Order & (1 << OrderBits) - 1, OrderBits);
        if (!plan.IsKey)
            w.WriteLiteral(plan.Odds, 3); // primary_ref_frame
        if (!isAlone)
            w.WriteLiteral(plan.Kept, 8); // refresh_frame_flags
        if (!plan.IsKey)
        {
            w.WriteBit(false); // frame_refs_short_signaling
            foreach (int place in plan.References)
                w.WriteLiteral(place, 3);
        }

        w.WriteBit(false); // render_and_frame_size_different
        if (!plan.IsKey)
        {
            w.WriteBit(plan.Step < 128); // allow_high_precision_mv
            w.WriteBit(true); // is_filter_switchable
            w.WriteBit(false); // is_motion_mode_switchable
            w.WriteBit(true); // use_ref_frame_mvs
        }

        w.WriteBit(false); // disable_frame_end_update_cdf
        FrameHeaderWriter.WriteTileInfo(w, Tiles, tileSizeBytes);
        w.WriteLiteral(plan.Step, 8); // base_q_idx
        w.WriteLiteral(0, 3); // no delta_q of the brightness' means, and of colours
        w.WriteBit(false); // using_qmatrix
        w.WriteBit(false); // segmentation_enabled
        w.WriteBit(false); // delta_q_present
        w.WriteLiteral(levels[0], 6);
        w.WriteLiteral(levels[1], 6);
        if (levels[0] != 0 || levels[1] != 0)
        {
            w.WriteLiteral(levels[2], 6);
            w.WriteLiteral(levels[3], 6);
        }

        w.WriteLiteral(0, 3); // loop_filter_sharpness
        w.WriteBit(false); // loop_filter_delta_enabled
        FrameHeaderWriter.WriteCdef(w, directions ?? new CdefParams(3, 0, [0], [0], []), true);
        w.WriteBit(true); // tx_mode_select
        if (!plan.IsKey)
        {
            w.WriteBit(true); // reference_select
            if (canSkipModes)
                w.WriteBit(true); // skip_mode_present
        }

        w.WriteBit(false); // reduced_tx_set
        if (!plan.IsKey)
            w.WriteLiteral(0, FrameHeader.InterRefs); // is_global
        return w.ToArray();
    }

    private bool CanSkipModes(Av1FramePlan plan)
    {
        var header = new FrameHeader { OrderHint = plan.Order & (1 << OrderBits) - 1 };
        for (int i = 0; i < plan.References.Length; i++)
            header.ReferenceOrderHints[i] = _state.Slots[plan.References[i]]!.OrderHint;
        return FrameHeaderReader.FindSkipModeRefs(header, Sequence);
    }
}
