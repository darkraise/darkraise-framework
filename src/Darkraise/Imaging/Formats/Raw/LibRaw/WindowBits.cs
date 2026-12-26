// Origin: https://www.libraw.org LibRaw/src/decoders/fuji_compressed.cpp (fuji_fill_buffer, fuji_zerobits, fuji_read_code)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2016-2019 Alexey Danilchenko and 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// The bits of one range of a file, the highest of each byte first, read through a window the caller pins. A copy goes on from
/// the same place, and only one of the two may be used.
/// </summary>
internal unsafe struct WindowBits
{
    /// <summary>The size of the window.</summary>
    public const int WindowBytes = 64 * 1024;

    // A read of eight bytes at once needs zeros behind the last byte; a decoder that takes this many is lost.
    private const int MostZeros = 24;

    // Many times what any code starts with; a range can hold more zeros than an int counts.
    private const int MostUnary = 1024;

    private readonly IByteSource _source;
    private readonly byte* _window;
    private readonly bool _lowestFirst;
    private readonly long _end;
    private long _next;
    private int _zeros;
    private byte* _at;
    private byte* _stop;

    // The bits held, the next one highest. Below them lie the first bits of the byte at _at, which is taken next.
    private ulong _bits;
    private int _count;

    /// <param name="source">The file.</param>
    /// <param name="start">The first byte.</param>
    /// <param name="length">The bytes of the range, inside the file.</param>
    /// <param name="window"><see cref="WindowBytes"/> bytes that stay in their place.</param>
    /// <param name="lowestFirst">Whether the lowest bit of each byte comes first instead.</param>
    public WindowBits(IByteSource source, long start, long length, byte* window, bool lowestFirst = false)
    {
        _source = source;
        _window = window;
        _lowestFirst = lowestFirst;
        _end = start + length;
        _next = start;
        _at = window;
        _stop = window;
    }

    /// <summary>
    /// Whether the bits read are the range's. They may end up to seven bits into the byte after its last one.
    /// </summary>
    public readonly bool IsWithinRange => (_next + _zeros - (_stop - _at)) * 8 - _count < (_end + 1) * 8;

    /// <summary>The zeros before the next one, which is taken too.</summary>
    /// <exception cref="MalformedFileException">The range ends before a one, or the zeros are more than a code has.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Unary()
    {
        int zeros = 0;
        while (true)
        {
            Fill();
            int leading = BitOperations.LeadingZeroCount(_bits);
            if (leading < _count)
            {
                _bits = _bits << leading << 1;
                _count -= leading + 1;
                return zeros + leading;
            }

            zeros += _count;
            if (zeros > MostUnary)
                ThrowNoCode();
            _bits = 0;
            _count = 0;
        }
    }

    /// <summary>As <see cref="Unary()"/>, but at most <paramref name="most"/> zeros, after which no one is taken.</summary>
    /// <exception cref="MalformedFileException">The range ends before either.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Unary(int most)
    {
        int zeros = 0;
        while (true)
        {
            Fill();
            int leading = BitOperations.LeadingZeroCount(_bits);
            if (leading < _count && zeros + leading < most)
            {
                _bits = _bits << leading << 1;
                _count -= leading + 1;
                return zeros + leading;
            }

            if (zeros + Math.Min(leading, _count) >= most)
            {
                Skip(most - zeros);
                return most;
            }

            zeros += _count;
            _bits = 0;
            _count = 0;
        }
    }

    /// <summary>The next 32 bits, the first one highest in the 64; they stay the next ones. More may follow them.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong Peek32()
    {
        Fill();
        return _bits;
    }

    /// <summary>Goes past <paramref name="count"/> bits a peek has shown, 0-32.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Skip(int count)
    {
        _bits <<= count;
        _count -= count;
    }

    /// <summary>The next <paramref name="count"/> bits, 0-16.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Read(int count)
    {
        Fill();
        int value = (int)(_bits >> 1 >> (63 - count));
        Skip(count);
        return value;
    }

    private static void ThrowNoCode() =>
        throw new MalformedFileException($"The raw samples hold more than {MostUnary} zeros in a row, which start no code.");

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Fill()
    {
        const int Enough = 32;
        if (_count >= Enough)
            return;
        if (_stop - _at < sizeof(ulong))
            Load();

        ulong next = Unsafe.ReadUnaligned<ulong>(_at);
        _bits |= (BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(next) : next) >> _count;
        int taken = (63 - _count) >> 3;
        _at += taken;
        _count += taken * 8;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Load()
    {
        int left = (int)(_stop - _at);
        new ReadOnlySpan<byte>(_at, left).CopyTo(new Span<byte>(_window, WindowBytes));
        _at = _window;
        _stop = _window + left;

        int wanted = (int)Math.Min(WindowBytes - left, _end - _next);
        if (_source.ReadAt(_next, new Span<byte>(_stop, wanted)) != wanted)
            throw new MalformedFileException($"The file ends inside the raw samples at {_next}.");
        if (_lowestFirst)
            TurnBytes(_stop, wanted);
        _next += wanted;
        _stop += wanted;

        int missing = sizeof(ulong) - (left + wanted);
        if (missing <= 0)
            return;

        _zeros += missing;
        if (_zeros > MostZeros)
            throw new MalformedFileException($"The raw samples end at {_end}, before their picture does.");
        new Span<byte>(_stop, missing).Clear();
        _stop += missing;
    }

    private static void TurnBytes(byte* bytes, int count)
    {
        const ulong Ones = 0x5555_5555_5555_5555;
        const ulong Pairs = 0x3333_3333_3333_3333;
        const ulong Nibbles = 0x0F0F_0F0F_0F0F_0F0F;
        for (int i = 0; i < count; i += sizeof(ulong))
        {
            int there = Math.Min(sizeof(ulong), count - i);
            ulong word = 0;
            Unsafe.CopyBlockUnaligned(&word, bytes + i, (uint)there);
            word = (word >> 1 & Ones) | (word & Ones) << 1;
            word = (word >> 2 & Pairs) | (word & Pairs) << 2;
            word = (word >> 4 & Nibbles) | (word & Nibbles) << 4;
            Unsafe.CopyBlockUnaligned(bytes + i, &word, (uint)there);
        }
    }
}
