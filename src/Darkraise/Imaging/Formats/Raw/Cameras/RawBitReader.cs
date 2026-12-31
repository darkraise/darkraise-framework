// Origin: https://dechifro.org/dcraw/dcraw.c (getbithuff, ph1_bithuff, ljpeg_diff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>How the bits of a maker's stream follow each other.</summary>
internal enum RawBitOrder
{
    /// <summary>Byte after byte, the highest bit of each first.</summary>
    Bytes,

    /// <summary>Little-endian 32-bit words counted from the start of the range, the highest bit of each first.</summary>
    LittleEndianWords,

    /// <summary>Big-endian 32-bit words, likewise. The bits come as in <see cref="Bytes"/>; whole words are taken.</summary>
    BigEndianWords,
}

/// <summary>
/// Reads bits from one range of a file through a window of <see cref="WindowBytes"/>. For one thread; the caller disposes it.
/// </summary>
/// <remarks>
/// Past the range it reads zeros, for makers' streams end up to <see cref="Overrun"/> bytes short of what their decoders
/// ask for; past those it throws <see cref="MalformedFileException"/>. A new <see cref="Seek"/> counts anew.
/// </remarks>
internal sealed class RawBitReader : IDisposable
{
    /// <summary>The most bytes of the file held at once.</summary>
    public const int WindowBytes = 64 * 1024;

    /// <summary>The zero bytes given past the range.</summary>
    public const int Overrun = 16;

    private readonly IByteSource _source;
    private readonly RawBitOrder _order;
    private readonly bool _isJpeg;
    private readonly CancellationToken _cancellationToken;
    private readonly long _start;
    private readonly long _end;
    private byte[]? _window;
    private long _windowStart;
    private int _windowLength;
    private int _at;

    // The bits held, the next one highest. Below them lie at most the first bits of the byte at _at, which is taken next.
    private ulong _bits;
    private int _count;

    // Of the bytes taken last, the newest lowest: whether a zero that is no data came after it.
    private ulong _stuffed;
    private bool _atMarker;
    private int _zeros;

    /// <param name="source">The file.</param>
    /// <param name="offset">The first byte.</param>
    /// <param name="length">The bytes of the range; it is cut to the file.</param>
    /// <param name="order">How the bits follow each other.</param>
    /// <param name="skipZeroAfterFF">
    /// Whether a zero byte after 0xFF is no data, as in a JPEG stream; only with <see cref="RawBitOrder.Bytes"/>. A marker,
    /// 0xFF with another byte after it, then ends the data as the end of the range does.
    /// </param>
    /// <param name="context">The decode; the token is checked at each new window.</param>
    /// <exception cref="MalformedFileException">The range starts outside the file.</exception>
    /// <exception cref="ImageLimitExceededException">The range is longer than MaxInputBytes.</exception>
    public RawBitReader(
        IByteSource source,
        long offset,
        long length,
        RawBitOrder order,
        bool skipZeroAfterFF,
        RawDecodeContext context
    )
    {
        if (skipZeroAfterFF && order != RawBitOrder.Bytes)
            throw new ArgumentException("Only a stream of bytes has zeros that are no data.", nameof(skipZeroAfterFF));
        if (offset < 0 || offset >= source.Length || length < 0)
        {
            throw new MalformedFileException(
                $"The raw samples, {length} bytes at {offset}, are not in the file of {source.Length} bytes."
            );
        }

        length = Math.Min(length, source.Length - offset);
        if (length > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw samples take {length} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        _source = source;
        _order = order;
        _isJpeg = skipZeroAfterFF;
        _cancellationToken = context.CancellationToken;
        _start = offset;
        _end = offset + length;
        _windowStart = offset;
        _window = CodecBuffers.Rent(WindowBytes);
    }

    /// <summary>
    /// The offset in the file of the byte that holds the next bit; with words, the end of the last word taken. A word is
    /// taken only when a read asks for more bits than are left.
    /// </summary>
    public long Position
    {
        get
        {
            long next = _windowStart + _at;
            if (_order != RawBitOrder.Bytes)
                return next;

            int held = Math.Max((_count + 7) / 8 - _zeros, 0);
            ulong stuffed = held == 0 ? 0 : _stuffed << (64 - held);
            return next - held - BitOperations.PopCount(stuffed);
        }
    }

    /// <summary>The next <paramref name="count"/> bits, 0-25, the first one highest.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Bits(int count)
    {
        if (_count < count)
            Fill(count);
        uint value = (uint)(_bits >> 1 >> (63 - count));
        _bits <<= count;
        _count -= count;
        return value;
    }

    /// <summary>The value of the next code of <paramref name="table"/>.</summary>
    /// <remarks>It asks for as many bits as the table's longest code has, and takes those of the code it finds.</remarks>
    /// <exception cref="MalformedFileException">The bits start no code.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Symbol(RawHuffmanTable table)
    {
        int longest = table.Longest;
        if (_count < longest)
            Fill(longest);
        int entry = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(table.Entries), (nuint)(_bits >> (64 - longest)));
        if (entry == 0)
            ThrowNoCode();
        _bits <<= entry >> 8;
        _count -= entry >> 8;
        return (byte)entry;
    }

    /// <summary>
    /// The next <paramref name="count"/> bits, 0-16, as JPEG codes a difference: a first bit of 0 means a negative number.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Difference(int count)
    {
        if (count == 0)
            return 0;

        int value = (int)Bits(count);
        return value >> (count - 1) != 0 ? value : value - (1 << count) + 1;
    }

    /// <summary>
    /// Drops the bits left in the current byte, or in the word taken last, then <paramref name="bytes"/> bytes of the file.
    /// Past the range it stays at its end.
    /// </summary>
    public void AlignAndSkip(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        _count = _order == RawBitOrder.Bytes ? _count & ~7 : 0;
        long next = Math.Min(Position + bytes, _end);
        MoveTo(next);
        if (next < _end)
            _zeros = 0;
    }

    /// <summary>
    /// Drops every bit held and goes on at <paramref name="offset"/> in the file, for streams with a table of their rows. Words
    /// count from there.
    /// </summary>
    /// <exception cref="MalformedFileException">The offset is outside the range.</exception>
    public void Seek(long offset)
    {
        if (offset < _start || offset >= _end)
            throw new MalformedFileException($"The raw samples' next part, at {offset}, is not within {_start} to {_end}.");

        MoveTo(offset);
        _zeros = 0;
    }

    public void Dispose()
    {
        if (_window is null)
            return;

        CodecBuffers.Return(_window);
        _window = null;
    }

    private static void ThrowNoCode() =>
        throw new MalformedFileException("The raw samples hold bits that are no code of their Huffman table.");

    private void MoveTo(long offset)
    {
        _bits = 0;
        _count = 0;
        _stuffed = 0;
        _atMarker = false;
        long at = offset - _windowStart;
        if (at >= 0 && at <= _windowLength)
        {
            _at = (int)at;
            return;
        }

        _windowStart = offset;
        _windowLength = 0;
        _at = 0;
    }

    // At least the bits asked for, at most 25, so that a word more always fits.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Fill(int needed)
    {
        if (_order != RawBitOrder.Bytes)
        {
            TakeWord();
            return;
        }

        Require(sizeof(ulong));
        if (_windowLength - _at >= sizeof(ulong))
        {
            ulong next = BinaryPrimitives.ReadUInt64BigEndian(_window.AsSpan(_at));
            if (!_isJpeg || !HasFF(next))
            {
                int taken = (63 - _count) >> 3;
                _bits |= next >> _count;
                _at += taken;
                _count += taken * 8;
                _stuffed <<= taken;
                return;
            }
        }

        while (_count < needed)
            TakeByte();
    }

    private static bool HasFF(ulong bytes) => (~bytes - 0x0101_0101_0101_0101 & bytes & 0x8080_8080_8080_8080) != 0;

    private void TakeByte()
    {
        const byte Marker = 0xFF;
        Require(2);
        if (_atMarker || _at == _windowLength)
        {
            TakeZeros(1);
            _count += 8;
            return;
        }

        byte value = _window![_at];
        bool isStuffed = _isJpeg && value == Marker;
        if (isStuffed && (_windowLength - _at < 2 || _window[_at + 1] != 0))
        {
            _atMarker = true;
            TakeByte();
            return;
        }

        _bits |= (ulong)value << (56 - _count);
        _count += 8;
        _at += isStuffed ? 2 : 1;
        _stuffed = _stuffed << 1 | (isStuffed ? 1u : 0);
    }

    private void TakeWord()
    {
        Require(sizeof(uint));
        int there = Math.Min(_windowLength - _at, sizeof(uint));
        uint word = 0;
        Span<byte> bytes = MemoryMarshal.AsBytes(new Span<uint>(ref word));
        _window.AsSpan(_at, there).CopyTo(bytes);
        if (there < sizeof(uint))
            TakeZeros(sizeof(uint) - there);

        word =
            _order == RawBitOrder.BigEndianWords
                ? BinaryPrimitives.ReadUInt32BigEndian(bytes)
                : BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        _bits |= (ulong)word << (32 - _count);
        _count += 32;
        _at += there;
    }

    private void TakeZeros(int count)
    {
        _zeros += count;
        if (_zeros > Overrun)
            throw new MalformedFileException($"The raw samples end at {_windowStart + _at}, before their picture does.");
    }

    // The window holds so many bytes from _at on, or all that are left.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Require(int bytes)
    {
        if (_windowLength - _at < bytes && _windowStart + _windowLength < _end)
            Load();
    }

    private void Load()
    {
        _cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_window is null, this);
        _windowStart += _at;
        _at = 0;
        _windowLength = (int)Math.Min(WindowBytes, _end - _windowStart);
        if (_source.ReadAt(_windowStart, _window.AsSpan(0, _windowLength)) != _windowLength)
            throw new MalformedFileException($"The file ends inside the {_windowLength} bytes at {_windowStart}.");
    }
}
