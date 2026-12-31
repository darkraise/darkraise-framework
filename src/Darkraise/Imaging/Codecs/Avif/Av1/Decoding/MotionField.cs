// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/mvref_common.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// tpl_mvs: for each square of 8 samples a vector of an earlier frame that passes through it, and how many frames it
// spans; 0 where there is none.
internal sealed record ProjectedMotion(MotionVector[] Vectors, byte[] Distances);

// cur_frame->mvs: for each square of 8 samples of a decoded frame the vector to an earlier one, for the frames behind
// it (av1_copy_frame_mvs, av1_setup_motion_field).
internal sealed class MotionField
{
    // REFMVS_LIMIT, MAX_FRAME_DISTANCE and MFMV_STACK_SIZE.
    private const int MaxVector = (1 << 12) - 1;
    private const int MaxDistance = 31;
    private const int MaxProjected = 3;

    // MV_UPP - 1.
    private const int VectorBound = (1 << 14) - 1;

    private readonly int _miCols;
    private readonly MotionVector[] _vectors;
    private readonly sbyte[] _refs;
    private readonly bool[] _isBefore = new bool[FrameHeader.InterRefs + 1];

    internal MotionField(SequenceHeader sequence, FrameHeader header)
    {
        _miCols = header.MiCols;
        int units = (header.MiRows >> 1) * (header.MiCols >> 1);
        _vectors = AllocationHook.Allocate<MotionVector>(units);
        _refs = AllocationHook.Allocate<sbyte>(units);

        // ref_frame_side.
        for (int i = 0; header.IsInter && i < FrameHeader.InterRefs; i++)
        {
            int hint = header.ReferenceOrderHints[i];
            _isBefore[i + 1] =
                FrameHeaderReader.OrderDistance(sequence, hint, header.OrderHint) <= 0
                && (!sequence.EnableOrderHint || hint != header.OrderHint);
        }
    }

    internal long Bytes => (long)_refs.Length * (sizeof(short) * 2 + 1);

    // div_mult.
    // csharpier-ignore
    private static ReadOnlySpan<short> Reciprocals =>
    [
        0, 16384, 8192, 5461, 4096, 3276, 2730, 2340, 2048, 1820, 1638, 1489, 1365, 1260, 1170, 1092,
        1024, 963, 910, 862, 819, 780, 744, 712, 682, 655, 630, 606, 585, 564, 546, 528,
    ];

    // av1_get_mv_projection: a vector over denominator frames as one over numerator.
    internal static MotionVector Project(MotionVector vector, int numerator, int denominator)
    {
        int factor = Math.Clamp(numerator, -MaxDistance, MaxDistance) * Reciprocals[Math.Min(denominator, MaxDistance)];
        return new MotionVector(Scale(vector.Row * factor), Scale(vector.Col * factor));

        static short Scale(int value)
        {
            int rounded = (Math.Abs(value) + (1 << 13)) >> 14;
            return (short)Math.Clamp(value < 0 ? -rounded : rounded, -VectorBound, VectorBound);
        }
    }

    internal void Record(BlockInfo block, int xMis, int yMis)
    {
        MotionVector vector = default;
        sbyte reference = 0;
        if (IsKept(block.Ref0, block.Mv0))
            (reference, vector) = (block.Ref0, block.Mv0);
        if (IsKept(block.Ref1, block.Mv1))
            (reference, vector) = (block.Ref1, block.Mv1);
        int stride = _miCols >> 1;
        int cols = (xMis + 1) >> 1;
        for (int y = 0; y < (yMis + 1) >> 1; y++)
        {
            int at = ((block.MiRow >> 1) + y) * stride + (block.MiCol >> 1);
            _refs.AsSpan(at, cols).Fill(reference);
            _vectors.AsSpan(at, cols).Fill(vector);
        }
    }

    private bool IsKept(int reference, MotionVector vector) =>
        reference > 0 && _isBefore[reference] && Math.Abs((int)vector.Row) <= MaxVector && Math.Abs((int)vector.Col) <= MaxVector;

    // av1_setup_motion_field: the vectors of up to three references led through the frame.
    internal static ProjectedMotion Project(SequenceHeader sequence, FrameHeader header, IReadOnlyList<DecodedFrame> frames)
    {
        int units = (header.MiRows >> 1) * (header.MiCols >> 1);
        var motion = new ProjectedMotion(AllocationHook.Allocate<MotionVector>(units), AllocationHook.Allocate<byte>(units));
        int left = MaxProjected - 2;
        int[] hints = header.ReferenceOrderHints;

        // A LAST_FRAME that only shows GOLDEN_FRAME's successor again says nothing new.
        FrameHeader last = frames[0].Header;
        if (last.ReferenceOrderHints[6] != hints[3])
            Add(0, isBefore: true);
        for (int i = 4; i < FrameHeader.InterRefs && left >= 0; i++)
        {
            if (FrameHeaderReader.OrderDistance(sequence, hints[i], header.OrderHint) > 0 && Add(i, isBefore: false))
                left--;
        }

        if (left >= 0)
            Add(1, isBefore: true);
        return motion;

        // motion_field_projection.
        bool Add(int index, bool isBefore)
        {
            DecodedFrame frame = frames[index];
            FrameHeader from = frame.Header;
            if (from.FrameIsIntra || from.MiRows != header.MiRows || from.MiCols != header.MiCols || frame.Motion is null)
                return false;
            int toCurrent = FrameHeaderReader.OrderDistance(sequence, from.OrderHint, header.OrderHint);
            if (isBefore)
                toCurrent = -toCurrent;
            if (Math.Abs(toCurrent) > MaxDistance)
                return true;
            Span<int> spans = stackalloc int[FrameHeader.InterRefs + 1];
            spans[0] = 0;
            for (int i = 0; i < FrameHeader.InterRefs; i++)
                spans[i + 1] = FrameHeaderReader.OrderDistance(sequence, from.OrderHint, from.ReferenceOrderHints[i]);
            frame.Motion.AddTo(motion, spans, toCurrent, isBefore);
            return true;
        }
    }

    private void AddTo(ProjectedMotion motion, ReadOnlySpan<int> spans, int toCurrent, bool isBefore)
    {
        int cols = _miCols >> 1;
        int rows = _refs.Length / Math.Max(cols, 1);
        for (int row = 0; row < rows; row++)
        {
            for (int col = 0; col < cols; col++)
            {
                int at = row * cols + col;
                int span = spans[_refs[at]];
                if (span is <= 0 or > MaxDistance)
                    continue;
                MotionVector vector = _vectors[at];
                MotionVector moved = Project(vector, toCurrent, span);

                // get_block_position: whole squares, and at most 8 of them beside the row of 64 samples it began in.
                int rowOffset = moved.Row / 64;
                int colOffset = moved.Col / 64;
                int toRow = isBefore ? row - rowOffset : row + rowOffset;
                int toCol = isBefore ? col - colOffset : col + colOffset;
                int baseRow = row & ~7;
                int baseCol = col & ~7;
                if (
                    toRow < baseRow
                    || toRow >= Math.Min(baseRow + 8, rows)
                    || toCol < Math.Max(baseCol - 8, 0)
                    || toCol >= Math.Min(baseCol + 16, cols)
                )
                    continue;
                int to = toRow * cols + toCol;
                motion.Vectors[to] = vector;
                motion.Distances[to] = (byte)span;
            }
        }
    }
}
