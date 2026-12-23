// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/cabac.c, src/bitstream.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// The arithmetic encoder of 9.3.4.x over one slice segment. The contexts it adapts are the committed ones, which RDOQ
// reads; the search counts on a copy of them.
internal struct HevcCabacWriter : IHevcBinSink
{
    // A byte leaves the low register once fewer bits than this are free in it.
    private const int MinBitsLeft = 12;

    private readonly HevcBitWriter _output;
    private readonly byte[] _contexts;
    private uint _low = 0;
    private uint _range = 510;
    private int _bitsLeft = 23;

    // Every bin so far, bypass and terminating ones too: each is one DecodeBin call of 7.4.3.10's count.
    private long _bins = 0;

    // The last byte that is not 0xff and the bytes after it, which a carry may still change.
    private uint _bufferedByte = 0xff;
    private int _bufferedBytes = 0;

    // contexts holds HevcContexts.Count states, already initialised for the slice, and stays the caller's: the writer
    // updates it in place. output receives raw slice data, without emulation prevention.
    internal HevcCabacWriter(HevcBitWriter output, byte[] contexts)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(contexts);
        _output = output;
        _contexts = contexts;
    }

    public void Bin(int context, int value)
    {
        _bins++;
        ref byte state = ref _contexts[context];
        int now = state;
        uint lps = HevcCabacDecoder.LpsTable[((now >> 1) << 2) + (int)((_range >> 6) & 3)];
        _range -= lps;
        if (value != (now & 1))
        {
            int bits = HevcCabacDecoder.RenormTable[(int)(lps >> 3)];
            _low = (_low + _range) << bits;
            _range = lps << bits;
            _bitsLeft -= bits;
            state = HevcCabacDecoder.NextStateLps[now];
        }
        else
        {
            state = HevcCabacDecoder.NextStateMps[now];
            if (_range >= 256)
                return;
            _low <<= 1;
            _range <<= 1;
            _bitsLeft--;
        }

        if (_bitsLeft < MinBitsLeft)
            WriteOut();
    }

    public void Bypass(uint value, int count)
    {
        _bins += count;
        while (count > 0)
        {
            int bits = Math.Min(count, 8);
            count -= bits;
            uint pattern = (value >> count) & ((1u << bits) - 1);
            _low = (_low << bits) + (_range * pattern);
            _bitsLeft -= bits;
            if (_bitsLeft < MinBitsLeft)
                WriteOut();
        }
    }

    public void Terminate(int value)
    {
        _bins++;
        _range -= 2;
        if (value != 0)
        {
            _low = (_low + _range) << 7;
            _range = 2 << 7;
            _bitsLeft -= 7;
        }
        else if (_range >= 256)
        {
            return;
        }
        else
        {
            _low <<= 1;
            _range <<= 1;
            _bitsLeft--;
        }

        if (_bitsLeft < MinBitsLeft)
            WriteOut();
    }

    // Flushes the coder after the last terminating bin, writes the slice's trailing bits and gives the output its bins.
    internal void Finish()
    {
        uint carry = _low >> (32 - _bitsLeft);
        if (_bufferedBytes > 0)
            WriteBuffered(carry);
        _output.WriteBits(_low >> 8, 24 - _bitsLeft);
        _output.WriteTrailingBits();
        _output.Bins = _bins;
    }

    private void WriteOut()
    {
        uint lead = _low >> (24 - _bitsLeft);
        _bitsLeft += 8;
        _low &= 0xffffffffu >> _bitsLeft;
        if (lead == 0xff)
        {
            _bufferedBytes++;
            return;
        }

        if (_bufferedBytes > 0)
            WriteBuffered(lead >> 8);
        _bufferedByte = lead & 0xff;
        _bufferedBytes = 1;
    }

    private readonly void WriteBuffered(uint carry)
    {
        _output.WriteBits(_bufferedByte + carry, 8);
        for (int i = 1; i < _bufferedBytes; i++)
            _output.WriteBits(0xff + carry, 8);
    }
}
