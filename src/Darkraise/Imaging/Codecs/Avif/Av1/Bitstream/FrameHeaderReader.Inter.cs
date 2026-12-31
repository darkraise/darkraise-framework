// Origin: https://code.videolan.org/videolan/dav1d/-/tree/1.5.1 src/obu.c, src/getbits.c
// Version: dav1d 1.5.1, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// The parts of the uncompressed header only inter and switch frames have.
internal static partial class FrameHeaderReader
{
    private const int Last = 0;

    private const int Golden = 3;

    private const int BackwardFrom = 4;

    // get_relative_dist: how far order hint a is after b, 0 in a sequence without order hints.
    internal static int OrderDistance(SequenceHeader s, int a, int b)
    {
        if (!s.EnableOrderHint)
            return 0;
        int sign = 1 << (s.OrderHintBits - 1);
        int difference = a - b;
        return (difference & (sign - 1)) - (difference & sign);
    }

    // The references, the frame's size and the fields up to use_ref_frame_mvs. Returns the header of the primary
    // reference frame, or null when there is none.
    private static FrameHeader? ReadInterFrame(ref BitReader r, FrameHeader h, SequenceHeader s, FrameHeaderState state)
    {
        bool shortSignaling = s.EnableOrderHint && r.ReadFlag();
        if (shortSignaling)
        {
            int last = r.ReadLiteral(3);
            int golden = r.ReadLiteral(3);
            SetFrameRefs(h, s, state, last, golden);
        }

        for (int i = 0; i < FrameHeader.InterRefs; i++)
        {
            if (!shortSignaling)
                h.RefFrameIdx[i] = r.ReadLiteral(3);
            int slot = h.RefFrameIdx[i];
            ReferenceSlotHeader reference = Slot(state, slot);
            h.ReferenceOrderHints[i] = reference.OrderHint;
            if (!s.FrameIdNumbersPresent)
                continue;
            int delta = r.ReadLiteral(s.DeltaFrameIdLengthMinus2 + 2) + 1;
            int mask = (1 << s.FrameIdLength) - 1;
            if (((h.CurrentFrameId - delta) & mask) != reference.FrameId || !state.ValidForReferencing[slot])
                throw new MalformedFileException("An AV1 frame refers to a frame id its reference slot does not hold.");
        }

        if (h.ErrorResilientMode || !h.FrameSizeOverrideFlag || !ReadSizeFromReference(ref r, h, s, state))
            ReadFrameSize(ref r, h, s);
        foreach (int slot in h.RefFrameIdx)
        {
            FrameHeader reference = Slot(state, slot).Header;
            if (
                2 * h.FrameWidth < reference.UpscaledWidth
                || 2 * h.FrameHeight < reference.FrameHeight
                || h.FrameWidth > 16 * reference.UpscaledWidth
                || h.FrameHeight > 16 * reference.FrameHeight
            )
                throw new MalformedFileException("An AV1 reference frame's size is too far from the frame's.");
        }

        h.AllowHighPrecisionMv = !h.ForceIntegerMv && r.ReadFlag();
        h.InterpolationFilter = r.ReadFlag() ? InterpolationFilter.Switchable : r.ReadLiteral(2);
        h.IsMotionModeSwitchable = r.ReadFlag();
        h.UseRefFrameMvs = !h.ErrorResilientMode && s.EnableRefFrameMvs && s.EnableOrderHint && r.ReadFlag();
        return h.PrimaryRefFrame == FrameHeader.PrimaryRefNone ? null : Slot(state, h.RefFrameIdx[h.PrimaryRefFrame]).Header;
    }

    private static ReferenceSlotHeader Slot(FrameHeaderState state, int slot) =>
        state.Slots[slot] ?? throw new MalformedFileException("An AV1 frame refers to a reference slot that holds no frame.");

    // frame_size_with_refs, up to the first reference whose size the frame takes.
    private static bool ReadSizeFromReference(ref BitReader r, FrameHeader h, SequenceHeader s, FrameHeaderState state)
    {
        foreach (int slot in h.RefFrameIdx)
        {
            if (!r.ReadFlag())
                continue;
            FrameHeader reference = Slot(state, slot).Header;
            h.RenderWidth = reference.RenderWidth;
            h.RenderHeight = reference.RenderHeight;
            SetFrameSize(ref r, h, s, reference.UpscaledWidth, reference.FrameHeight);
            return true;
        }

        return false;
    }

    // set_frame_refs (specification 7.8): the other references from the order hints, given LAST_FRAME's and
    // GOLDEN_FRAME's slots.
    private static void SetFrameRefs(FrameHeader h, SequenceHeader s, FrameHeaderState state, int last, int golden)
    {
        Span<int> distance = stackalloc int[FrameHeader.RefFrames];
        for (int i = 0; i < distance.Length; i++)
            distance[i] = OrderDistance(s, Slot(state, i).OrderHint, h.OrderHint);
        Span<bool> used = stackalloc bool[FrameHeader.RefFrames];
        used.Clear();
        used[last] = true;
        used[golden] = true;
        int[] refs = h.RefFrameIdx;
        Array.Fill(refs, -1);
        refs[Last] = last;
        refs[Golden] = golden;

        refs[6] = Latest(distance, used, backward: true);
        if (refs[6] >= 0)
            used[refs[6]] = true;
        for (int i = BackwardFrom; i < 6; i++)
        {
            refs[i] = EarliestBackward(distance, used);
            if (refs[i] >= 0)
                used[refs[i]] = true;
        }

        for (int i = 1; i < refs.Length; i++)
        {
            if (refs[i] >= 0)
                continue;
            refs[i] = Latest(distance, used, backward: false);
            if (refs[i] >= 0)
                used[refs[i]] = true;
        }

        int earliest = 0;
        for (int i = 1; i < distance.Length; i++)
        {
            if (distance[i] < distance[earliest])
                earliest = i;
        }

        for (int i = 0; i < refs.Length; i++)
        {
            if (refs[i] < 0)
                refs[i] = earliest;
        }
    }

    // The unused slot latest in order, of those not before the frame (backward) or of those before it; the last of
    // equals, -1 when there is none.
    private static int Latest(ReadOnlySpan<int> distance, ReadOnlySpan<bool> used, bool backward)
    {
        int found = -1;
        for (int i = 0; i < distance.Length; i++)
        {
            if (!used[i] && distance[i] >= 0 == backward && (found < 0 || distance[i] >= distance[found]))
                found = i;
        }

        return found;
    }

    private static int EarliestBackward(ReadOnlySpan<int> distance, ReadOnlySpan<bool> used)
    {
        int found = -1;
        for (int i = 0; i < distance.Length; i++)
        {
            if (!used[i] && distance[i] >= 0 && (found < 0 || distance[i] < distance[found]))
                found = i;
        }

        return found;
    }

    // reference_select, skip_mode_params and allow_warped_motion.
    private static void ReadReferenceModes(ref BitReader r, FrameHeader h, SequenceHeader s)
    {
        h.ReferenceSelect = r.ReadFlag();
        h.SkipModePresent = h.ReferenceSelect && s.EnableOrderHint && FindSkipModeRefs(h, s) && r.ReadFlag();
        h.AllowWarpedMotion = !h.ErrorResilientMode && s.EnableWarpedMotion && r.ReadFlag();
    }

    // The nearest references before and after the frame, or the two nearest before it.
    internal static bool FindSkipModeRefs(FrameHeader h, SequenceHeader s)
    {
        int[] hints = h.ReferenceOrderHints;
        int before = -1;
        int after = -1;
        for (int i = 0; i < hints.Length; i++)
        {
            int distance = OrderDistance(s, hints[i], h.OrderHint);
            if (distance > 0 && (after < 0 || OrderDistance(s, hints[after], hints[i]) > 0))
                after = i;
            else if (distance < 0 && (before < 0 || OrderDistance(s, hints[i], hints[before]) > 0))
                before = i;
        }

        if (before < 0)
            return false;
        int other = after;
        for (int i = 0; after < 0 && i < hints.Length; i++)
        {
            if (OrderDistance(s, hints[i], hints[before]) < 0 && (other < 0 || OrderDistance(s, hints[i], hints[other]) > 0))
                other = i;
        }

        if (other < 0)
            return false;
        h.SkipModeRefs[0] = Math.Min(before, other);
        h.SkipModeRefs[1] = Math.Max(before, other);
        return true;
    }

    // global_motion_params: each reference's model, coded against the primary reference frame's.
    private static void ReadGlobalMotion(ref BitReader r, FrameHeader h, FrameHeader? primary)
    {
        var models = new WarpModel[FrameHeader.InterRefs];
        for (int i = 0; i < models.Length; i++)
            models[i] = ReadWarpModel(ref r, h, primary?.GlobalMotion[i] ?? WarpModel.Identity);
        h.GlobalMotion = models;
    }

    private static WarpModel ReadWarpModel(ref BitReader r, FrameHeader h, WarpModel reference)
    {
        const int One = 1 << WarpModel.Precision;
        if (!r.ReadFlag())
            return WarpModel.Identity;
        WarpType type =
            r.ReadFlag() ? WarpType.RotZoom
            : r.ReadFlag() ? WarpType.Translation
            : WarpType.Affine;
        ReadOnlySpan<int> from = reference.Matrix;
        int[] matrix = [0, 0, One, 0, 0, One];
        int bits = 12;
        int shift = 10;
        if (type >= WarpType.RotZoom)
        {
            matrix[2] = One + 2 * ReadSubexp(ref r, (from[2] - One) >> 1, 12);
            matrix[3] = 2 * ReadSubexp(ref r, from[3] >> 1, 12);
        }
        else
        {
            int coarse = h.AllowHighPrecisionMv ? 0 : 1;
            bits = 9 - coarse;
            shift = 13 + coarse;
        }

        if (type == WarpType.Affine)
        {
            matrix[4] = 2 * ReadSubexp(ref r, from[4] >> 1, 12);
            matrix[5] = One + 2 * ReadSubexp(ref r, (from[5] - One) >> 1, 12);
        }
        else
        {
            matrix[4] = -matrix[3];
            matrix[5] = matrix[2];
        }

        matrix[0] = ReadSubexp(ref r, from[0] >> shift, bits) * (1 << shift);
        matrix[1] = ReadSubexp(ref r, from[1] >> shift, bits) * (1 << shift);
        return new WarpModel(type, matrix);
    }

    // decode_signed_subexp_with_ref between -(1 << bits) and 1 << bits.
    private static int ReadSubexp(ref BitReader r, int reference, int bits)
    {
        int offset = 1 << bits;
        int max = 2 * offset;
        int from = reference + offset;
        int value = 0;
        for (int i = 0; ; i++)
        {
            int size = i == 0 ? 3 : i + 2;
            if (max < value + 3 * (1 << size))
            {
                value += r.ReadUniform(max - value + 1);
                break;
            }

            if (!r.ReadFlag())
            {
                value += r.ReadLiteral(size);
                break;
            }

            value += 1 << size;
        }

        int result = 2 * from <= max ? InverseRecenter(from, value) : max - InverseRecenter(max - from, value);
        return result - offset;
    }

    private static int InverseRecenter(int reference, int value) =>
        value > 2 * reference ? value
        : (value & 1) == 0 ? (value >> 1) + reference
        : reference - ((value + 1) >> 1);
}
