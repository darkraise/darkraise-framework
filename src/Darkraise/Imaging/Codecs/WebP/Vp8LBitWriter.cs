// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/utils/bit_writer_utils.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// The cursor VP8LBitWriterReset restores: libwebp copies the whole writer (bw_init = *bw) and reads back only these.
internal readonly record struct Vp8LBitWriterMark(ulong Bits, int Used, int Position);

// VP8LBitWriter in its 64-bit accumulator form (vp8l_wtype_t uint32_t), the one x86-64 and Arm64 builds use: bits
// go into bytes at increasing addresses, least significant bit first, so the bytes do not depend on the form.
internal sealed class Vp8LBitWriter
{
    private const int WriterBytes = 4;
    private const int WriterBits = 32;
    private const int MinExtraSize = 32768;

    private byte[] _buffer = [];
    private int _position;
    private ulong _bits;
    private int _used;

    public Vp8LBitWriter(int expectedSize) => Resize(expectedSize);

    // VP8LBitWriterNumBytes: the bytes written so far, the last one partial.
    public int NumBytes => _position + ((_used + 7) >> 3);

    public Vp8LBitWriterMark Mark() => new(_bits, _used, _position);

    // VP8LBitWriterReset: the bytes before the mark are the same in every writer the caller resets this way, because
    // each is a clone of the one the mark was taken from (or that writer itself, swapped).
    public void Reset(Vp8LBitWriterMark mark)
    {
        _bits = mark.Bits;
        _used = mark.Used;
        _position = mark.Position;
    }

    // VP8LBitWriterClone into a fresh writer.
    public Vp8LBitWriter Clone()
    {
        var clone = new Vp8LBitWriter(_position);
        _buffer.AsSpan(0, _position).CopyTo(clone._buffer);
        clone._bits = _bits;
        clone._used = _used;
        clone._position = _position;
        return clone;
    }

    // VP8LBitWriterSwap.
    public static void Swap(Vp8LBitWriter a, Vp8LBitWriter b)
    {
        (a._buffer, b._buffer) = (b._buffer, a._buffer);
        (a._position, b._position) = (b._position, a._position);
        (a._bits, b._bits) = (b._bits, a._bits);
        (a._used, b._used) = (b._used, a._used);
    }

    // VP8LPutBits: up to 32 bits.
    public void PutBits(uint bits, int nBits)
    {
        if (nBits <= 0)
            return;
        if (_used >= 32)
            FlushBits();
        _bits |= (ulong)bits << _used;
        _used += nBits;
    }

    // VP8LBitWriterFinish: flushes the partial bytes and returns everything written.
    public ReadOnlySpan<byte> Finish()
    {
        Resize((_used + 7) >> 3);
        while (_used > 0)
        {
            _buffer[_position++] = (byte)_bits;
            _bits >>= 8;
            _used -= 8;
        }
        _used = 0;
        return _buffer.AsSpan(0, _position);
    }

    // VP8LPutBitsFlushBits.
    private void FlushBits()
    {
        if (_position + WriterBytes > _buffer.Length)
            Resize(_buffer.Length + MinExtraSize);
        uint word = (uint)_bits;
        _buffer[_position] = (byte)word;
        _buffer[_position + 1] = (byte)(word >> 8);
        _buffer[_position + 2] = (byte)(word >> 16);
        _buffer[_position + 3] = (byte)(word >> 24);
        _position += WriterBytes;
        _bits >>= WriterBits;
        _used -= WriterBits;
    }

    // VP8LBitWriterResize: grows by half at least, to a multiple of 1 KiB.
    private void Resize(int extraSize)
    {
        long required = (long)_position + extraSize;
        if (_buffer.Length > 0 && required <= _buffer.Length)
            return;
        long allocated = Math.Max((3L * _buffer.Length) >> 1, required);
        allocated = ((allocated >> 10) + 1) << 10;
        var buffer = new byte[allocated];
        _buffer.AsSpan(0, _position).CopyTo(buffer);
        _buffer = buffer;
    }
}
