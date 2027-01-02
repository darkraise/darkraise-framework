// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jcphuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Jpeg;

// jcphuff.c's progressive Huffman encoder in the plain loops its prepare/encode split reproduces bit for bit: DC first
// (differences of the point-transformed values), DC refinement (bit Al of each DC), AC first (EOB runs, ZRLs) and AC
// refinement (correction bits held back with the EOB run, forced out before they could overflow). One instance codes
// one scan without restart intervals, either counting symbols for jpeg_gen_optimal_table or writing bits.
internal static partial class HuffmanScanEncoder
{
    internal sealed class ProgressiveScan
    {
        private const int MaxCorrectionBits = 1000;
        private const int MaxEobRun = 0x7FFF;

        private readonly int _ss;
        private readonly int _se;
        private readonly int _ah;
        private readonly int _al;
        private readonly int[] _tables;
        private readonly long[][]? _counts;
        private readonly DerivedTable?[]? _derived;
        private readonly MsbBitWriter? _writer;
        private readonly int[] _lastDc;

        // The correction bits held for the EOB run, those of a block together and its first one highest.
        private readonly (ulong Bits, int Count)[] _held = new (ulong, int)[MaxCorrectionBits];
        private int _heldBlocks;
        private int _eobRun;
        private int _bufferedBits;

        private ProgressiveScan(
            int ss,
            int se,
            int ah,
            int al,
            int[] tables,
            long[][]? counts,
            DerivedTable?[]? derived,
            MsbBitWriter? writer
        )
        {
            _ss = ss;
            _se = se;
            _ah = ah;
            _al = al;
            _tables = tables;
            _counts = counts;
            _derived = derived;
            _writer = writer;
            _lastDc = new int[tables.Length];
        }

        // tables holds the table number of each component of the scan (DC tables for a DC scan, else AC); counts the
        // 257-entry statistics of each table number.
        public static ProgressiveScan Gather(int ss, int se, int ah, int al, int[] tables, long[][] counts) =>
            new(ss, se, ah, al, tables, counts, null, null);

        public static ProgressiveScan Write(
            int ss,
            int se,
            int ah,
            int al,
            int[] tables,
            DerivedTable?[] derived,
            MsbBitWriter writer
        ) => new(ss, se, ah, al, tables, null, derived, writer);

        // component is the block's index among the scan's components; the block is in zigzag order.
        public void EncodeBlock(int component, ReadOnlySpan<short> block)
        {
            if (_ss == 0)
            {
                if (_ah == 0)
                    DcFirst(component, block);
                else
                    EmitBits((uint)(block[0] >> _al), 1);
            }
            else if (_ah == 0)
                AcFirst(block);
            else
                AcRefine(block);
        }

        // finish_pass_phuff and finish_pass_gather_phuff: the pending EOB run, then the last byte padded with ones.
        public void Finish()
        {
            EmitEobRun();
            if (_writer is not null)
                HuffmanScanEncoder.Finish(_writer);
        }

        private void DcFirst(int component, ReadOnlySpan<short> block)
        {
            int value = block[0] >> _al;
            int diff = value - _lastDc[component];
            _lastDc[component] = value;
            int bits = Magnitude(diff);
            EmitSymbol(_tables[component], bits);
            if (bits != 0)
                EmitBits(Additional(diff), bits);
        }

        private void AcFirst(ReadOnlySpan<short> block)
        {
            int table = _tables[0];
            int last = _ss - 1;
            for (ulong left = Band(NonZero(block, _al)); left != 0; left &= left - 1)
            {
                int k = BitOperations.TrailingZeroCount(left);
                int run = k - last - 1;
                last = k;
                int value = block[k];
                int magnitude = Math.Abs(value) >> _al;
                EmitEobRun();
                for (; run > 15; run -= 16)
                    EmitSymbol(table, 0xF0);
                int bits = 32 - BitOperations.LeadingZeroCount((uint)magnitude);
                if (bits > MaxCoefficientBits)
                    throw new InvalidOperationException("A DCT coefficient is out of range.");
                EmitSymbol(table, (run << 4) + bits, value < 0 ? ~magnitude : magnitude, bits);
            }
            if (last < _se)
            {
                _eobRun++;
                if (_eobRun == MaxEobRun)
                    EmitEobRun();
            }
        }

        // The coefficients that were nonzero before get a correction bit each, which goes out behind the next symbol.
        private void AcRefine(ReadOnlySpan<short> block)
        {
            int table = _tables[0];
            ulong older = Band(NonZero(block, _al + 1));
            int last = _ss - 1;
            for (ulong left = Band(NonZero(block, _al)) & ~older; left != 0; left &= left - 1)
            {
                int k = BitOperations.TrailingZeroCount(left);
                ulong passed = older & ((1UL << k) - 1) & (ulong.MaxValue << (last + 1));
                int count = BitOperations.PopCount(passed);
                int run = k - last - 1 - count;
                last = k;
                EmitEobRun();
                if (run > 15)
                    run = EmitZeros(block, table, k, run, ref passed, ref count);
                EmitSymbol(table, (run << 4) + 1, block[k] < 0 ? 0 : 1, 1);
                EmitCorrections(Corrections(block, passed), count);
            }

            if (last < _se)
            {
                ulong rest = older & (ulong.MaxValue << (last + 1));
                _eobRun++;
                if (rest != 0)
                {
                    int count = BitOperations.PopCount(rest);
                    _held[_heldBlocks++] = (Corrections(block, rest), count);
                    _bufferedBits += count;
                }
                if (_eobRun == MaxEobRun || _bufferedBits > MaxCorrectionBits - 64 + 1)
                    EmitEobRun();
            }
        }

        // The symbols for 16 zeros each ahead of coefficient k, each once the run has passed them and a coefficient that is
        // not zero follows. Leaves the corrections behind the last one, and returns the zeros left.
        private int EmitZeros(ReadOnlySpan<short> block, int table, int k, int run, ref ulong passed, ref int count)
        {
            int position = k - run - count;
            ulong waiting = 0;
            run = 0;
            for (ulong left = passed | (1UL << k); left != 0; left &= left - 1)
            {
                int next = BitOperations.TrailingZeroCount(left);
                run += next - position;
                position = next + 1;
                for (; run > 15; run -= 16)
                {
                    EmitSymbol(table, 0xF0);
                    EmitCorrections(Corrections(block, waiting), BitOperations.PopCount(waiting));
                    waiting = 0;
                }
                if (next != k)
                    waiting |= 1UL << next;
            }
            passed = waiting;
            count = BitOperations.PopCount(waiting);
            return run;
        }

        // The lowest bit that the scan sends of each coefficient named, the first one's highest.
        private ulong Corrections(ReadOnlySpan<short> block, ulong coefficients)
        {
            ulong bits = 0;
            if (_writer is not null)
                for (; coefficients != 0; coefficients &= coefficients - 1)
                    bits = (bits << 1) | (uint)((Math.Abs((int)block[BitOperations.TrailingZeroCount(coefficients)]) >> _al) & 1);
            return bits;
        }

        private void EmitCorrections(ulong bits, int count)
        {
            if (count > 32)
                EmitBits((uint)(bits >> 32), count - 32);
            EmitBits((uint)bits, Math.Min(count, 32));
        }

        private void EmitEobRun()
        {
            if (_eobRun == 0)
                return;
            int bits = 31 - BitOperations.LeadingZeroCount((uint)_eobRun);
            if (bits > 14)
                throw new InvalidOperationException("An EOB run is out of range.");
            EmitSymbol(_tables[0], bits << 4);
            if (bits != 0)
                EmitBits((uint)_eobRun, bits);
            _eobRun = 0;
            foreach ((ulong held, int count) in _held.AsSpan(0, _heldBlocks))
                EmitCorrections(held, count);
            _heldBlocks = 0;
            _bufferedBits = 0;
        }

        private void EmitSymbol(int table, int symbol) => EmitSymbol(table, symbol, 0, 0);

        // The symbol and the low bits of its value behind it.
        private void EmitSymbol(int table, int symbol, int value, int bits)
        {
            if (_counts is not null)
                _counts[table][symbol]++;
            else
                PutRaw(_writer!, _derived![table]!, symbol, (uint)value, bits);
        }

        private void EmitBits(uint value, int bits) => _writer?.Write(value, bits);

        private ulong Band(ulong coefficients) => coefficients & (ulong.MaxValue << _ss) & (ulong.MaxValue >> (63 - _se));
    }
}
