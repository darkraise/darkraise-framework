// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c, av1/encoder/encoder.c, av1/av1_cx_iface.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// av1_write_sequence_header_obu with the sequence parameters libaom's all-intra encoder sets at speeds 6 and 9: one
// operating point, no timing or decoder model, 64x64 superblocks, filter intra and intra edge filtering on, and the
// inter tools a full header lists left at their defaults.
internal static class Av1SequenceHeader
{
    // enable_intra_edge_filter, which the intra predictors read.
    internal const bool EnableIntraEdgeFilter = true;

    // The encoder runs libaom with enable-cdef=1 (all-intra mode's default is 0), unless a test seam turns CDEF off.
    // Its speed features from speed 5 disable both loop restoration filters, which clears enable_restoration.
    internal static bool EnableCdef(Av1EncodeSettings settings) => !settings.LoopFilterOff && !settings.CdefOff;

    internal const bool EnableRestoration = false;

    private const int MaxSide = 65536;

    // The sequence header OBU, header and LEB128 size included. A sequence's level counts its frame rate.
    internal static byte[] Write(Av1EncodeSettings settings, SizeI size, int frames = 1, double frameRate = 30.0)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Validate(settings, size, frames);
        int profile = Av1Profiles.For(settings.BitDepth, settings.Layout);
        int level = Av1Levels.Select(size, frames, frameRate);
        bool reduced = settings.StillPicture;

        var w = new BitWriter();
        w.WriteLiteral(profile, 3);
        w.WriteBit(settings.StillPicture);
        w.WriteBit(reduced);
        if (reduced)
        {
            w.WriteLiteral(level, 5);
        }
        else
        {
            w.WriteBit(false); // timing_info_present_flag
            w.WriteBit(false); // initial_display_delay_present_flag
            w.WriteLiteral(0, 5); // operating_points_cnt_minus_1
            w.WriteLiteral(0, 12); // operating_point_idc[0]
            w.WriteLiteral(level, 5);
            if (level >= Av1Levels.FirstTiered)
                w.WriteBit(false); // seq_tier[0]: Main
        }

        WriteFrameSizeAndTools(w, size, reduced, EnableCdef(settings));
        WriteColorConfig(w, settings, profile);
        w.WriteBit(false); // film_grain_params_present
        w.AddTrailingBits();
        return ObuWriter.Write(ObuType.SequenceHeader, w.ToArray());
    }

    // AV1CodecConfigurationRecord (AV1-ISOBMFF section 2.3): marker and version, the sequence's profile, level, tier and
    // colour layout, no initial presentation delay, then the sequence header OBU as its configOBUs.
    internal static byte[] ConfigRecord(Av1EncodeSettings settings, SizeI size, int frames = 1, double frameRate = 30.0)
    {
        byte[] sequenceHeader = Write(settings, size, frames, frameRate);
        int profile = Av1Profiles.For(settings.BitDepth, settings.Layout);
        int level = Av1Levels.Select(size, frames, frameRate);
        (int x, int y) = Subsampling(settings.Layout);
        var record = new byte[4 + sequenceHeader.Length];
        record[0] = 0x81;
        record[1] = (byte)((profile << 5) | level);
        record[2] = (byte)(
            ((settings.BitDepth > 8 ? 1 : 0) << 6)
            | ((settings.BitDepth == 12 ? 1 : 0) << 5)
            | ((settings.Layout == Av1ChromaLayout.Mono ? 1 : 0) << 4)
            | (x << 3)
            | (y << 2)
        );
        sequenceHeader.CopyTo(record.AsSpan(4));
        return record;
    }

    internal static (int X, int Y) Subsampling(Av1ChromaLayout layout) =>
        layout switch
        {
            Av1ChromaLayout.Mono or Av1ChromaLayout.Y420 => (1, 1),
            Av1ChromaLayout.Y422 => (1, 0),
            Av1ChromaLayout.Y444 => (0, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(layout)),
        };

    private static void Validate(Av1EncodeSettings settings, SizeI size, int frames)
    {
        if (size.Width is < 1 or > MaxSide || size.Height is < 1 or > MaxSide)
            throw new ArgumentOutOfRangeException(nameof(size));
        if (settings.StillPicture && frames != 1)
            throw new ArgumentException("A still picture has one frame.", nameof(frames));
        if (
            settings.ColourPrimaries is < 0 or > 255
            || settings.TransferCharacteristics is < 0 or > 255
            || settings.MatrixCoefficients is < 0 or > 255
        )
            throw new ArgumentException("A CICP code point is a byte.", nameof(settings));
        if (settings.MatrixCoefficients == 0 && settings.Layout != Av1ChromaLayout.Y444)
            throw new ArgumentException("The identity matrix needs 4:4:4.", nameof(settings));
    }

    // write_sequence_header: frame size fields, then the tool flags.
    private static void WriteFrameSizeAndTools(BitWriter w, SizeI size, bool reduced, bool enableCdef)
    {
        int widthBits = size.Width > 1 ? BitOperations.Log2((uint)(size.Width - 1)) + 1 : 1;
        int heightBits = size.Height > 1 ? BitOperations.Log2((uint)(size.Height - 1)) + 1 : 1;
        w.WriteLiteral(widthBits - 1, 4);
        w.WriteLiteral(heightBits - 1, 4);
        w.WriteLiteral(size.Width - 1, widthBits);
        w.WriteLiteral(size.Height - 1, heightBits);
        if (!reduced)
            w.WriteBit(false); // frame_id_numbers_present_flag

        w.WriteBit(false); // use_128x128_superblock
        w.WriteBit(true); // enable_filter_intra
        w.WriteBit(EnableIntraEdgeFilter); // enable_intra_edge_filter
        if (!reduced)
        {
            w.WriteBit(true); // enable_interintra_compound
            w.WriteBit(true); // enable_masked_compound
            w.WriteBit(true); // enable_warped_motion
            w.WriteBit(true); // enable_dual_filter
            w.WriteBit(true); // enable_order_hint
            w.WriteBit(true); // enable_jnt_comp
            w.WriteBit(true); // enable_ref_frame_mvs
            w.WriteBit(true); // seq_choose_screen_content_tools (force_screen_content_tools 2)
            w.WriteBit(true); // seq_choose_integer_mv (force_integer_mv 2)
            w.WriteLiteral(6, 3); // order_hint_bits_minus_1 (DEFAULT_EXPLICIT_ORDER_HINT_BITS - 1)
        }

        w.WriteBit(false); // enable_superres
        w.WriteBit(enableCdef);
        w.WriteBit(EnableRestoration);
    }

    // write_color_config, with chroma_sample_position 0 (unknown) as libavif leaves it and no separate UV delta q.
    internal static void WriteColorConfig(BitWriter w, Av1EncodeSettings settings, int profile)
    {
        w.WriteBit(settings.BitDepth != 8);
        if (profile == 2 && settings.BitDepth != 8)
            w.WriteBit(settings.BitDepth == 12);

        bool monochrome = settings.Layout == Av1ChromaLayout.Mono;
        if (profile != 1)
            w.WriteBit(monochrome);
        if (settings.ColourPrimaries == 2 && settings.TransferCharacteristics == 2 && settings.MatrixCoefficients == 2)
        {
            w.WriteBit(false); // color_description_present_flag
        }
        else
        {
            w.WriteBit(true);
            w.WriteLiteral(settings.ColourPrimaries, 8);
            w.WriteLiteral(settings.TransferCharacteristics, 8);
            w.WriteLiteral(settings.MatrixCoefficients, 8);
        }

        if (monochrome)
        {
            w.WriteBit(settings.FullRange);
            return;
        }

        // BT.709 primaries, the sRGB curve and the identity matrix imply full range 4:4:4 and are not written.
        if (!(settings.ColourPrimaries == 1 && settings.TransferCharacteristics == 13 && settings.MatrixCoefficients == 0))
        {
            w.WriteBit(settings.FullRange);
            (int x, int y) = Subsampling(settings.Layout);
            if (profile == 2 && settings.BitDepth == 12)
            {
                w.WriteBit(x);
                if (x != 0)
                    w.WriteBit(y);
            }

            if (x == 1 && y == 1)
                w.WriteLiteral(0, 2); // chroma_sample_position
        }

        w.WriteBit(false); // separate_uv_delta_q
    }
}
