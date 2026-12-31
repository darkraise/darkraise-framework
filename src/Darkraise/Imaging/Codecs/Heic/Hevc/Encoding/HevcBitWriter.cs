// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/bitstream.c, src/nal.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Numerics;
using Darkraise.IO;
using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// A growable RBSP over IO/Bits/MsbBitWriter, with the descriptors and the NAL wrapping HEVC adds. It stops with
// ArgumentException when the payload would pass the largest array.
internal sealed class HevcBitWriter
{
    private const int HeaderBytes = 2;
    private const byte EmulationPrevention = 3;

    // A cabac_zero_word, 00 00, and the emulation prevention byte that follows it.
    private const int ZeroWordBytes = 3;

    private readonly Payload _payload = new();
    private readonly MsbBitWriter _bits;

    internal HevcBitWriter() => _bits = new MsbBitWriter(_payload);

    internal long BitCount { get; private set; }

    // The bins coded into a slice's payload, and how many of them 7.4.3.10 allows for the picture's size alone, beside 32
    // for every three bytes of the unit. Both stay 0 in a parameter set.
    internal long Bins { get; set; }

    internal long BinsForSize { get; set; }

    // The low count bits of value, 0 to 32, highest first.
    internal void WriteBits(uint value, int count)
    {
        if (BitCount + count > 8L * Array.MaxLength)
            throw new ArgumentException("An HEVC picture's coded data passes the largest array.");
        _bits.Write(value, count);
        BitCount += count;
    }

    // value is at most 2^32 - 2, the largest ue(v).
    internal void WriteUnsignedExpGolomb(uint value)
    {
        int places = BitOperations.Log2(value + 1);
        WriteBits(0, places);
        WriteBits(value + 1, places + 1);
    }

    internal void WriteSignedExpGolomb(int value) => WriteUnsignedExpGolomb(value > 0 ? (2 * (uint)value) - 1 : 2 * (uint)-value);

    // rbsp_trailing_bits.
    internal void WriteTrailingBits()
    {
        WriteBits(1, 1);
        WriteBits(0, (int)(-BitCount & 7));
    }

    // Makes ready for another payload in the same buffer.
    internal void Clear()
    {
        _bits.Flush();
        _payload.Clear();
        (BitCount, Bins, BinsForSize) = (0, 0, 0);
    }

    // Adds the payload of part; both are byte-aligned.
    internal void Append(HevcBitWriter part)
    {
        _bits.Flush();
        part._bits.Flush();
        ReadOnlySpan<byte> bytes = part._payload.Written;
        bytes.CopyTo(_payload.GetSpan(bytes.Length));
        _payload.Advance(bytes.Length);
        BitCount += part.BitCount;
    }

    // The length of the byte-aligned payload with its emulation prevention bytes, as entry points count it.
    internal long EscapedLength()
    {
        _bits.Flush();
        ReadOnlySpan<byte> rest = _payload.Written;
        long length = rest.Length;
        for (int at = NextEmulation(rest); at >= 0; at = NextEmulation(rest))
        {
            length++;
            rest = rest[at..];
        }

        return length;
    }

    // The NAL unit of the byte-aligned payload: the two header bytes (layer 0, temporal id 0) and the payload with
    // emulation prevention, without a start code or a length. A unit too short for its bins ends in cabac_zero_words, as
    // HM's do; Kvazaar writes none.
    internal byte[] ToNalUnit(int nalUnitType)
    {
        _bits.Flush();
        ReadOnlySpan<byte> payload = _payload.Written;
        long length = HeaderBytes + payload.Length;
        ReadOnlySpan<byte> rest = payload;
        for (int at = NextEmulation(rest); at >= 0; at = NextEmulation(rest))
        {
            length++;
            rest = rest[at..];
        }

        byte[] unit = AllocationHook.Allocate<byte>(length + (ZeroWords(length) * ZeroWordBytes));
        unit[0] = (byte)(nalUnitType << 1);
        unit[1] = 1;
        Span<byte> free = unit.AsSpan(HeaderBytes);
        rest = payload;
        for (int at = NextEmulation(rest); at >= 0; at = NextEmulation(rest))
        {
            rest[..at].CopyTo(free);
            free[at] = EmulationPrevention;
            free = free[(at + 1)..];
            rest = rest[at..];
        }

        rest.CopyTo(free);
        for (free = free[rest.Length..]; !free.IsEmpty; free = free[ZeroWordBytes..])
            free[ZeroWordBytes - 1] = EmulationPrevention;
        return unit;
    }

    // How many cabac_zero_words bring a unit of length bytes to the bytes its bins need, three for every 32 bins beyond
    // BinsForSize.
    private long ZeroWords(long length)
    {
        long missing = ((((Bins - BinsForSize) * 3) + 31) / 32) - length;
        return missing > 0 ? (missing + ZeroWordBytes - 1) / ZeroWordBytes : 0;
    }

    // Where the first emulation_prevention_three_byte goes: before a byte of 3 or less that follows two zeros, or -1.
    private static int NextEmulation(ReadOnlySpan<byte> payload)
    {
        int at = 0;
        while (true)
        {
            int zeros = payload[at..].IndexOf([(byte)0, (byte)0]);
            if (zeros < 0 || at + zeros + 2 >= payload.Length)
                return -1;
            at += zeros + 2;
            if (payload[at] <= EmulationPrevention)
                return at;
        }
    }

    // An ArrayBufferWriter whose arrays AllocationHook sees.
    private sealed class Payload : IBufferWriter<byte>
    {
        private const int FirstLength = 512;

        private byte[] _buffer = [];
        private int _count;

        internal ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _count);

        public void Advance(int count) => _count += count;

        internal void Clear() => _count = 0;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Reserve(sizeHint);
            return _buffer.AsMemory(_count);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Reserve(sizeHint);
            return _buffer.AsSpan(_count);
        }

        private void Reserve(int sizeHint)
        {
            long needed = (long)_count + Math.Max(sizeHint, 1);
            if (needed <= _buffer.Length)
                return;
            long doubled = Math.Min(Math.Max(FirstLength, 2L * _buffer.Length), Array.MaxLength);
            byte[] larger = AllocationHook.Allocate<byte>(Math.Max(needed, doubled));
            Written.CopyTo(larger);
            _buffer = larger;
        }
    }
}
