// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/entenc.c, aom_dsp/entenc.h, aom_dsp/bitwriter.h, aom_dsp/bitwriter.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Entropy;

// libaom's od_ec_enc behind its aom_writer: a range encoder whose low end is a 64-bit window, flushed in whole bytes
// with the carry propagated backwards through the bytes already written.
internal sealed class RangeEncoder
{
    private const int ProbabilityShift = 6;

    private const int MinimumProbability = 4;

    private byte[] _buffer = new byte[1024];

    private int _offset;

    private ulong _low;

    private uint _range = 0x8000;

    // -9 so that it crosses zero after one byte and one carry bit have accumulated.
    private int _count = -9;

    private bool _finished;

    // While recording, the coding operations kept in order (in chunks of RecordChunk) instead of coded.
    private const int RecordChunk = 4096;
    private const int OperationShift = 62;
    private const ulong SymbolOperation = 0;
    private const ulong BoolOperation = 1;
    private const ulong MarkerOperation = 2;
    private List<ulong[]>? _recorded;
    private int _recordedCount;

    // aom_writer.allow_update_cdf: WriteSymbol adapts the CDF after coding the symbol.
    internal bool AllowUpdateCdf { get; init; } = true;

    // aom_write_symbol: cdf holds CDF_SIZE(count) words in libaom's stored form.
    internal void WriteSymbol(int symbol, Span<ushort> cdf, int count)
    {
        EncodeQ15(symbol > 0 ? cdf[symbol - 1] : (uint)Cdf.ProbabilityTop, cdf[symbol], symbol, count);
        if (AllowUpdateCdf)
            Cdf.Update(cdf, symbol, count);
    }

    // aom_write: probability is the 8-bit chance of a zero, out of 256.
    internal void WriteBool(bool bit, int probability)
    {
        if (_recorded is not null)
        {
            Record((BoolOperation << OperationShift) | (bit ? 0x100UL : 0) | (uint)probability);
            return;
        }

        uint f = (uint)((0x7FFFFF - (probability << 15) + probability) >> 8);
        uint r = _range;
        uint v = ((r >> 8) * (f >> ProbabilityShift) >> (7 - ProbabilityShift)) + MinimumProbability;
        ulong l = _low;
        if (bit)
            l += r - v;
        Normalize(l, bit ? v : r - v);
    }

    // aom_write_literal: the bits from the most significant down, each at probability one half.
    internal void WriteLiteral(uint value, int bits)
    {
        for (int bit = bits - 1; bit >= 0; bit--)
            WriteBool(((value >> bit) & 1) != 0, 128);
    }

    // Starts keeping every operation instead of coding it, so that a marker's value can be decided after the
    // operations that follow it (write_cdef's index, which the CDEF search picks once the tile is coded). CDFs adapt as
    // the symbols are recorded.
    internal void StartRecording()
    {
        if (_recordedCount != 0 || _offset != 0 || _count != -9)
            throw new InvalidOperationException("Recording starts before anything is coded.");
        _recorded = [];
    }

    // A literal whose value and width Replay's resolver gives for this marker's value.
    internal void WriteMarker(int marker)
    {
        if (_recorded is null)
            throw new InvalidOperationException("A marker is written only while recording.");
        Record((MarkerOperation << OperationShift) | (uint)marker);
    }

    // Codes the recorded operations in order, each marker as the literal resolve gives for it, and stops recording.
    internal void Replay(Func<int, (uint Value, int Bits)> resolve)
    {
        List<ulong[]> recorded = _recorded ?? throw new InvalidOperationException("Nothing was recorded.");
        int count = _recordedCount;
        _recorded = null;
        _recordedCount = 0;
        for (int i = 0; i < count; i++)
        {
            ulong operation = recorded[i / RecordChunk][i % RecordChunk];
            switch (operation >> OperationShift)
            {
                case SymbolOperation:
                    EncodeQ15(
                        (uint)(operation >> 32) & 0xFFFF,
                        (uint)(operation >> 16) & 0xFFFF,
                        (int)(operation >> 8) & 0xFF,
                        (int)operation & 0xFF
                    );
                    break;
                case BoolOperation:
                    WriteBool((operation & 0x100) != 0, (int)operation & 0xFF);
                    break;
                default:
                    (uint value, int bits) = resolve((int)(uint)operation);
                    WriteLiteral(value, bits);
                    break;
            }
        }
    }

    private void Record(ulong operation)
    {
        if (_recordedCount % RecordChunk == 0)
            _recorded!.Add(AllocationHook.Allocate<ulong>(RecordChunk));
        _recorded![_recordedCount / RecordChunk][_recordedCount % RecordChunk] = operation;
        _recordedCount++;
    }

    // od_ec_enc_done: the fewest bytes that decode every symbol written, whatever bits follow them.
    internal byte[] Finish()
    {
        if (_finished)
            throw new InvalidOperationException("The range encoder has already finished.");
        if (_recorded is not null)
            throw new InvalidOperationException("The recorded operations are replayed before the encoder finishes.");
        _finished = true;
        ulong l = _low;
        int c = _count;
        int s = 10;
        const ulong m = 0x3FFF;
        ulong e = ((l + m) & ~m) | (m + 1);
        s += c;
        int offset = _offset;
        EnsureCapacity(offset + Math.Max((s + 7) >> 3, 0));
        if (s > 0)
        {
            ulong n = (1UL << (c + 16)) - 1;
            do
            {
                uint value = (ushort)(e >> (c + 16));
                _buffer[offset] = (byte)value;
                if ((value & 0x100) != 0)
                    PropagateCarry(offset - 1);
                offset++;
                e &= n;
                s -= 8;
                c -= 8;
                n >>= 8;
            } while (s > 0);
        }

        return _buffer.AsSpan(0, offset).ToArray();
    }

    // od_ec_encode_q15: fl and fh are 32768 minus the cumulative probability before and through the symbol.
    private void EncodeQ15(uint fl, uint fh, int symbol, int count)
    {
        if (_recorded is not null)
        {
            Record(((ulong)fl << 32) | ((ulong)fh << 16) | ((ulong)symbol << 8) | (uint)count);
            return;
        }

        ulong l = _low;
        uint r = _range;
        int n = count - 1;
        if (fl < Cdf.ProbabilityTop)
        {
            uint u =
                ((r >> 8) * (fl >> ProbabilityShift) >> (7 - ProbabilityShift)) + (uint)(MinimumProbability * (n - (symbol - 1)));
            uint v = ((r >> 8) * (fh >> ProbabilityShift) >> (7 - ProbabilityShift)) + (uint)(MinimumProbability * (n - symbol));
            l += r - u;
            r = u - v;
        }
        else
        {
            r -= ((r >> 8) * (fh >> ProbabilityShift) >> (7 - ProbabilityShift)) + (uint)(MinimumProbability * (n - symbol));
        }

        Normalize(l, r);
    }

    // od_ec_enc_normalize: renormalizes so that 32768 <= range < 65536, flushing whole bytes once the window holds
    // 40 bits (one byte stays free for the carry and 16 bits for the next symbol).
    private void Normalize(ulong low, uint range)
    {
        if (_finished)
            throw new InvalidOperationException("The range encoder has already finished.");
        int c = _count;
        int d = 16 - (32 - System.Numerics.BitOperations.LeadingZeroCount(range));
        int s = c + d;
        if (s >= 40)
        {
            EnsureCapacity(_offset + 8);
            int ready = (s >> 3) + 1;
            c += 24 - (ready << 3);
            ulong output = low >> c;
            low &= (1UL << c) - 1;
            ulong mask = 1UL << (ready << 3);
            ulong carry = output & mask;
            output &= mask - 1;
            for (int i = 0; i < ready; i++)
                _buffer[_offset + i] = (byte)(output >> ((ready - 1 - i) << 3));
            if (carry != 0)
                PropagateCarry(_offset - 1);
            _offset += ready;
            s = c + d - 24;
        }

        _low = low << d;
        _range = range << d;
        _count = s;
    }

    // propagate_carry_bwd
    private void PropagateCarry(int offset)
    {
        uint carry;
        do
        {
            uint sum = _buffer[offset] + 1u;
            _buffer[offset--] = (byte)sum;
            carry = sum >> 8;
        } while (carry != 0);
    }

    private void EnsureCapacity(int needed)
    {
        if (needed <= _buffer.Length)
            return;
        Array.Resize(ref _buffer, Math.Max(needed, (2 * _buffer.Length) + 8));
    }
}
