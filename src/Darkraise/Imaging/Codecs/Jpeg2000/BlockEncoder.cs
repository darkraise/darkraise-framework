// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/t1.c, src/lib/openjp2/t1.h
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// One coding pass. Rate: the block's bytes up to and with the pass, never past the next pass's. Distortion: the summed
// reduction of weighted squared error up to and with it, a double as OpenJPEG's distortiondec. Length: the bytes of its
// segment so far, which count only where Terminated.
internal readonly record struct EncodedPass(int Rate, double Distortion, int Length, bool Terminated);

// What a block's subband contributes to the error, for opj_t1_getwmsedec.
internal readonly record struct BlockWeight(
    BandOrientation Orientation,
    // The decomposition level, 0 the finest.
    int Level,
    bool Reversible,
    // The band's step; 1 for a reversible component.
    double StepSize,
    // The norm of the multiple component transform for the component, 1 without one.
    double ComponentNorm
);

// The encoder of BlockDecoder's blocks. Ported from mqc.c and t1.c. One encode owns an instance.
internal sealed unsafe class BlockEncoder
{
    // The working samples hold this many bits below bit-plane 0, for the distortion (T1_NMSEDEC_FRACBITS).
    private const int FractionBits = 6;

    // 31 magnitude bits hold at most 25 bit-planes, the first of which has a cleanup pass alone.
    private const int MaxPasses = 3 * (31 - FractionBits) - 2;

    // One word of flags for four samples of a column, as in t1.h: bits 0 to 17 the significance of the samples and their
    // neighbours, three in a row, from the row above to the row below; 18, 19, 22, 25, 28 and 31 the signs of the same
    // six rows of the column. The constants are for the first sample; the next one's are three bits up.
    private const uint AnySignificant = 0x3ffff;
    private const uint Significant = 1u << 4;
    private const uint Neighbours = 0x1ef;
    private const uint Refined = 1u << 20;
    private const uint Visited = 1u << 21;
    private const uint AllSignificant = Significant | (Significant << 3) | (Significant << 6) | (Significant << 9);
    private const int SignificantToVisited = 17;
    private const int SignificantToRefined = 16;
    private const uint AllVisited = AllSignificant << SignificantToVisited;

    private const int ContextRefinement = 14;

    private readonly uint[] contexts = new uint[BlockTables.ContextCount];
    private readonly EncodedPass[] passes = new EncodedPass[MaxPasses];
    private uint[] samples = [];
    private uint[] flags = [];
    private byte[] output = [0];
    private int passCount;
    private int dataLength;

    private interface ICoding
    {
        static abstract bool Bypass { get; }
    }

    private readonly struct Arithmetic : ICoding
    {
        public static bool Bypass => false;
    }

    private readonly struct Raw : ICoding
    {
        public static bool Bypass => true;
    }

    // The bit-planes of the last block, 0 when all its quantised coefficients are zero; it then has no passes and no data.
    internal int BitPlanes { get; private set; }

    // Valid until the next Encode.
    internal ReadOnlySpan<EncodedPass> Passes => passes.AsSpan(0, passCount);

    internal ReadOnlySpan<byte> Data => output.AsSpan(1, dataLength);

    // plane: the tile-component's coefficients from the block's first sample, stride values a row: integers for a
    // reversible component; for the others the bits of floats, which are quantised here as opj_t1_cblk_encode_processor
    // does. Returns the block's whole distortion reduction, which the tile sums in block order.
    internal double Encode(ReadOnlySpan<int> plane, int stride, int width, int height, in BlockWeight weight, BlockStyle style)
    {
        passCount = 0;
        dataLength = 0;
        int stripes = (height + 3) / 4;
        uint magnitudes = Load(plane, stride, width, height, weight);
        BitPlanes = Math.Max(0, BitOperations.Log2(magnitudes) + 1 - FractionBits);
        if (BitPlanes == 0)
            return 0;

        uint missingRows = GetMissingRows(height);
        PrepareFlags(width, stripes, missingRows);
        ResetContexts();
        output[0] = 0;

        double scale = GetErrorScale(weight);
        double distortion = 0;
        bool predictable = style.HasFlag(BlockStyle.PredictableTermination);
        bool causal = style.HasFlag(BlockStyle.VerticallyCausal);
        var coder = new MqEncoder();
        int bitPlane = BitPlanes - 1;

        // 0 significance, 1 refinement, 2 cleanup: a block starts with a cleanup pass.
        int kind = 2;
        while (bitPlane >= 0)
        {
            bool raw = kind < 2 && bitPlane < BitPlanes - 4 && style.HasFlag(BlockStyle.SelectiveBypass);

            // A pass codes at most ten bits for four samples, each of at most 15 shifts, seven of which fill a byte.
            Reserve(coder.Length + (6 * 4 * width * stripes) + 40);
            int gain;
            fixed (
                uint* samplesStart = samples,
                    flagsStart = flags,
                    contextsStart = contexts,
                    states = BlockTables.MqStates
            )
            fixed (
                byte* buffer = output,
                    zeroCoding = BlockTables.ZeroCoding
            )
            {
                coder.Attach(states, buffer);
                if (passCount == 0 || passes[passCount - 1].Terminated)
                {
                    if (raw)
                        coder.StartBypass();
                    else
                        coder.Start();
                }

                var block = new Block
                {
                    Samples = samplesStart,
                    Flags = flagsStart + width + 3,
                    Contexts = contextsStart,
                    ZeroCoding = zeroCoding + ((int)weight.Orientation << 9),
                    Width = width,
                    Stripes = stripes,
                    MissingRows = missingRows,
                    BitPlane = bitPlane,
                    Causal = causal,
                };
                gain = kind switch
                {
                    0 => raw ? CodeSignificance<Raw>(block, ref coder) : CodeSignificance<Arithmetic>(block, ref coder),
                    1 => raw ? CodeRefinement<Raw>(block, ref coder) : CodeRefinement<Arithmetic>(block, ref coder),
                    _ => CodeCleanup(block, ref coder),
                };
                if (kind == 2 && style.HasFlag(BlockStyle.SegmentationSymbols))
                    coder.EncodeSegmentationSymbol(contextsStart + BlockTables.ContextUniform);

                double error = scale * (1 << bitPlane);
                distortion += error * (error * gain / 8192.0);

                bool terminated = IsTerminated(style, bitPlane, kind);
                int extraBytes = 0;
                if (!terminated)
                    extraBytes = raw ? coder.GetBypassExtraBytes(predictable) : 3;
                else if (raw)
                    coder.FlushBypass(predictable);
                else if (predictable)
                    coder.FlushPredictable();
                else
                    coder.Flush();
                passes[passCount++] = new EncodedPass(coder.Length + extraBytes, distortion, 0, terminated);
            }

            if (style.HasFlag(BlockStyle.ResetContexts))
                ResetContexts();
            if (++kind == 3)
            {
                kind = 0;
                bitPlane--;
            }
        }

        SettleRates(coder.Length);
        return distortion;
    }

    // Quantises the block into samples, four rows of a column after one another: the magnitude, with the sign in bit 31.
    // Returns the magnitudes' bits.
    private uint Load(ReadOnlySpan<int> plane, int stride, int width, int height, in BlockWeight weight)
    {
        int size = 4 * width * ((height + 3) / 4);
        if (samples.Length < size)
            samples = new uint[size];

        bool reversible = weight.Reversible;
        float step = (float)weight.StepSize;
        uint magnitudes = 0;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<int> row = plane.Slice(y * stride, width);
            Span<uint> target = samples.AsSpan((y & ~3) * width + (y & 3));
            for (int x = 0; x < row.Length; x++)
            {
                int value = reversible
                    ? row[x] << FractionBits
                    : (int)MathF.Round(BitConverter.Int32BitsToSingle(row[x]) / step * (1 << FractionBits));
                uint magnitude = value == int.MinValue ? int.MaxValue : (uint)Math.Abs(value);
                magnitudes |= magnitude;
                target[4 * x] = magnitude | ((uint)value & 0x80000000);
            }
        }
        return magnitudes;
    }

    // A border of one word on every side, so that a sample's neighbours always have flags.
    private void PrepareFlags(int width, int stripes, uint missingRows)
    {
        int stride = width + 2;
        int size = stride * (stripes + 2);
        if (flags.Length < size)
            flags = new uint[size];
        else
            flags.AsSpan(0, size).Clear();
        flags.AsSpan(stride * stripes, stride).Fill(missingRows);
    }

    private void ResetContexts()
    {
        contexts.AsSpan().Fill(BlockTables.MqStates[0]);
        contexts[0] = BlockTables.MqStates[BlockTables.StartZeroCoding];
        contexts[BlockTables.ContextRunLength] = BlockTables.MqStates[BlockTables.StartRunLength];
        contexts[BlockTables.ContextUniform] = BlockTables.MqStates[BlockTables.StartUniform];
    }

    private void Reserve(int size)
    {
        if (output.Length < size)
            Array.Resize(ref output, Math.Max(size, 2 * output.Length));
    }

    // The visited flags of the rows a last stripe of under four rows lacks. They stay set, so no pass codes those rows
    // and the stripe has no run-length coding.
    private static uint GetMissingRows(int height) => height % 4 == 0 ? 0 : AllVisited & ~((Visited << (3 * (height % 4))) - 1);

    // opj_t1_getwmsedec up to the pass's bit-plane. The division of the irreversible step by the band's gain is OpenJPEG's.
    private static double GetErrorScale(in BlockWeight weight)
    {
        double step = weight.StepSize;
        if (!weight.Reversible)
        {
            step /= weight.Orientation switch
            {
                BandOrientation.LowLow => 1,
                BandOrientation.HighHigh => 4,
                _ => 2,
            };
        }
        return weight.ComponentNorm * Wavelet.Norm(weight.Reversible, weight.Level, weight.Orientation) * step;
    }

    private bool IsTerminated(BlockStyle style, int bitPlane, int kind)
    {
        if (kind == 2 && bitPlane == 0)
            return true;
        if (style.HasFlag(BlockStyle.TerminateEachPass))
            return true;
        if (!style.HasFlag(BlockStyle.SelectiveBypass))
            return false;
        return bitPlane == BitPlanes - 4 ? kind == 2 : bitPlane < BitPlanes - 4 && kind > 0;
    }

    // The rates of open passes are estimates: none passes a later pass's, and none ends in 0xff.
    private void SettleRates(int length)
    {
        int next = length;
        for (int i = passCount - 1; i >= 0; i--)
        {
            next = Math.Min(next, passes[i].Rate);
            passes[i] = passes[i] with { Rate = next };
        }

        int previous = 0;
        for (int i = 0; i < passCount; i++)
        {
            int rate = passes[i].Rate;
            if (output[rate] == 0xff)
                rate--;
            passes[i] = passes[i] with { Rate = rate, Length = rate - previous };
            previous = rate;
        }
        dataLength = previous;
    }

    // Where a pass works: pointers into the pinned buffers, Flags at the first sample's word.
    private struct Block
    {
        internal uint* Samples;
        internal uint* Flags;
        internal uint* Contexts;
        internal byte* ZeroCoding;
        internal int Width;
        internal int Stripes;
        internal uint MissingRows;
        internal int BitPlane;
        internal bool Causal;
    }

    // The passes return the sum of the coded samples' error reductions (nmsedec). They work on a copy of the coder,
    // because the runtime keeps a local struct's fields in processor registers and those behind a reference in memory.
    private static int CodeSignificance<TCoding>(in Block block, ref MqEncoder shared)
        where TCoding : struct, ICoding
    {
        uint* sample = block.Samples;
        uint* flag = block.Flags;
        uint* contexts = block.Contexts;
        byte* zeroCoding = block.ZeroCoding;
        int width = block.Width;
        int bitPlane = block.BitPlane;
        bool causal = block.Causal;
        MqEncoder coder = shared;
        int gain = 0;
        fixed (short* gains = bitPlane > 0 ? BlockTables.SignificanceGain : BlockTables.SignificanceGainLast)
        {
            for (int stripe = 0; stripe < block.Stripes; stripe++, flag += 2)
            {
                for (int x = 0; x < width; x++, flag++, sample += 4)
                {
                    uint state = *flag;
                    if ((state & AnySignificant) == 0 || (state & AllSignificant) == AllSignificant)
                        continue;
                    for (int row = 0; row < 4; row++)
                    {
                        int shift = 3 * row;
                        if ((state & ((Significant | Visited) << shift)) != 0 || (state & (Neighbours << shift)) == 0)
                            continue;
                        uint value = sample[row];
                        uint index = (value >> bitPlane) & 0x7f;
                        uint bit = index >> FractionBits;
                        if (TCoding.Bypass)
                        {
                            coder.EncodeBypass(bit);
                        }
                        else
                        {
                            uint* context = contexts + zeroCoding[(state >> shift) & Neighbours];
                            coder.Encode(bit, context);
                        }
                        if (bit != 0)
                        {
                            gain += gains[index];
                            uint sign = value >> 31;
                            if (TCoding.Bypass)
                            {
                                coder.EncodeBypass(sign);
                            }
                            else
                            {
                                byte neighbours = GetSignNeighbours(state, flag, shift);
                                coder.Encode(
                                    sign ^ BlockTables.SignFlip[neighbours],
                                    contexts + BlockTables.SignCoding[neighbours]
                                );
                            }
                            MarkSignificant(ref state, flag, width + 2, shift, sign, causal);
                        }
                        state |= Visited << shift;
                    }
                    *flag = state;
                }
            }
        }
        shared = coder;
        return gain;
    }

    private static int CodeRefinement<TCoding>(in Block block, ref MqEncoder shared)
        where TCoding : struct, ICoding
    {
        uint* sample = block.Samples;
        uint* flag = block.Flags;
        uint* contexts = block.Contexts;
        int width = block.Width;
        int bitPlane = block.BitPlane;
        MqEncoder coder = shared;
        int gain = 0;
        fixed (short* gains = bitPlane > 0 ? BlockTables.RefinementGain : BlockTables.RefinementGainLast)
        {
            for (int stripe = 0; stripe < block.Stripes; stripe++, flag += 2)
            {
                for (int x = 0; x < width; x++, flag++, sample += 4)
                {
                    uint state = *flag;
                    uint open = state & ~(state >> SignificantToVisited) & AllSignificant;
                    if (open == 0)
                        continue;
                    for (int row = 0; row < 4; row++)
                    {
                        int shift = 3 * row;
                        if ((open & (Significant << shift)) == 0)
                            continue;
                        uint index = (sample[row] >> bitPlane) & 0x7f;
                        uint bit = index >> FractionBits;
                        gain += gains[index];
                        if (TCoding.Bypass)
                        {
                            coder.EncodeBypass(bit);
                        }
                        else
                        {
                            uint own = state >> shift;
                            int context = ContextRefinement;
                            if ((own & Refined) != 0)
                                context += 2;
                            else if ((own & Neighbours) != 0)
                                context += 1;
                            coder.Encode(bit, contexts + context);
                        }
                    }
                    *flag = state | (open << SignificantToRefined);
                }
            }
        }
        shared = coder;
        return gain;
    }

    private static int CodeCleanup(in Block block, ref MqEncoder shared)
    {
        uint* sample = block.Samples;
        uint* flag = block.Flags;
        uint* contexts = block.Contexts;
        byte* zeroCoding = block.ZeroCoding;
        int width = block.Width;
        int bitPlane = block.BitPlane;
        bool causal = block.Causal;
        MqEncoder coder = shared;
        int gain = 0;
        fixed (short* gains = bitPlane > 0 ? BlockTables.SignificanceGain : BlockTables.SignificanceGainLast)
        {
            for (int stripe = 0; stripe < block.Stripes; stripe++, flag += 2)
            {
                uint keep = ~AllVisited | (stripe == block.Stripes - 1 ? block.MissingRows : 0);
                for (int x = 0; x < width; x++, flag++, sample += 4)
                {
                    uint state = *flag;
                    int row = 0;
                    bool found = false;
                    if (state == 0)
                    {
                        uint any = ((sample[0] | sample[1] | sample[2] | sample[3]) >> (bitPlane + FractionBits)) & 1;
                        coder.Encode(any, contexts + BlockTables.ContextRunLength);
                        if (any == 0)
                            continue;
                        while (((sample[row] >> (bitPlane + FractionBits)) & 1) == 0)
                            row++;
                        uint* uniform = contexts + BlockTables.ContextUniform;
                        coder.Encode((uint)row >> 1, uniform);
                        coder.Encode((uint)row & 1, uniform);
                        found = true;
                    }
                    else if ((~(state | (state >> SignificantToVisited)) & AllSignificant) == 0)
                    {
                        *flag = state & keep;
                        continue;
                    }

                    for (; row < 4; row++)
                    {
                        int shift = 3 * row;
                        uint value = sample[row];
                        uint index = (value >> bitPlane) & 0x7f;
                        if (!found)
                        {
                            if ((state & ((Significant | Visited) << shift)) != 0)
                                continue;
                            uint* context = contexts + zeroCoding[(state >> shift) & Neighbours];
                            uint bit = index >> FractionBits;
                            coder.Encode(bit, context);
                            if (bit == 0)
                                continue;
                        }
                        found = false;
                        gain += gains[index];
                        uint sign = value >> 31;
                        byte neighbours = GetSignNeighbours(state, flag, shift);
                        coder.Encode(sign ^ BlockTables.SignFlip[neighbours], contexts + BlockTables.SignCoding[neighbours]);
                        MarkSignificant(ref state, flag, width + 2, shift, sign, causal);
                    }
                    *flag = state & keep;
                }
            }
        }
        shared = coder;
        return gain;
    }

    // The index into SignCoding and SignFlip (opj_t1_getctxtno_sc_or_spb_index): bits 1, 3, 5 and 7 the significance of
    // the sample above, left, right and below, bits 4, 0, 2 and 6 their signs.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte GetSignNeighbours(uint state, uint* flag, int shift)
    {
        uint index = (state >> shift) & 0xaa;
        index |= (flag[-1] >> (19 + shift)) & 1;
        index |= (flag[1] >> (17 + shift)) & 4;
        index |= (shift == 0 ? state >> 14 : state >> (12 + shift)) & 16;
        index |= (state >> (16 + shift)) & 64;
        return (byte)index;
    }

    // state: *flag, which the caller holds and writes back. causal: the stripe above does not see this one.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MarkSignificant(ref uint state, uint* flag, int stride, int shift, uint sign, bool causal)
    {
        flag[-1] |= (1u << 5) << shift;
        state |= ((sign << 19) | Significant) << shift;
        flag[1] |= (1u << 3) << shift;
        if (shift == 0 && !causal)
        {
            uint* above = flag - stride;
            above[-1] |= 1u << 17;
            above[0] |= (sign << 31) | (1u << 16);
            above[1] |= 1u << 15;
        }
        if (shift == 9)
        {
            uint* below = flag + stride;
            below[-1] |= 1u << 2;
            below[0] |= (sign << 18) | (1u << 1);
            below[1] |= 1u;
        }
    }
}
