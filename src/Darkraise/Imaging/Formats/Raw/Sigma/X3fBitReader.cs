// Origin: https://github.com/Kalpanika/x3f (src/x3f_io.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>
/// Reads one stream of an X3F file, the highest bit of each byte first, through a window of the file. It checks its place
/// once for a run of codes, not at each one. For one thread; the caller disposes it.
/// </summary>
/// <remarks>Past the stream's end it reads zeros, at most <see cref="Overrun"/> bytes of them.</remarks>
internal sealed class X3fBitReader : IDisposable
{
    /// <summary>The zero bytes given past the stream.</summary>
    public const int Overrun = 16;

    private const int LeastWindow = 64 * 1024;

    private readonly IByteSource _source;
    private readonly CancellationToken _cancellationToken;
    private readonly long _start;
    private readonly long _end;
    private readonly int _runBytes;
    private byte[]? _window;
    private long _windowStart;
    private int _held;
    private long _at;

    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The stream's bytes, inside the file.</param>
    /// <param name="runBits">The most bits taken between two calls of <see cref="Run"/>.</param>
    /// <param name="cancellationToken">Checked at each new window.</param>
    public X3fBitReader(IByteSource source, long offset, long length, long runBits, CancellationToken cancellationToken)
    {
        _source = source;
        _start = offset;
        _end = offset + length;
        _windowStart = offset;
        _runBytes = checked((int)RunBytes(runBits));
        _cancellationToken = cancellationToken;
        _window = CodecBuffers.Rent(checked((int)WindowBytes(runBits)));
        _window.AsSpan().Clear();
    }

    /// <summary>The memory a reader for runs of so many bits holds.</summary>
    public static long WindowBytes(long runBits) => FileBytes(RunBytes(runBits)) + Overrun + RunBytes(runBits);

    /// <summary>The next bits, as many as a run may take. <see cref="Leave"/> gives back what was not taken.</summary>
    public X3fBits Run()
    {
        ObjectDisposedException.ThrowIf(_window is null, this);
        if (_held - (_at >> 3) < _runBytes && _windowStart + _held < _end)
            Load();
        return new X3fBits(_window.AsSpan((int)(_at >> 3), _runBytes), (int)(_at & 7));
    }

    /// <summary>Goes on after the last bit taken from <paramref name="bits"/>, the last <see cref="Run"/>.</summary>
    /// <exception cref="MalformedFileException">More was taken than the stream holds.</exception>
    public void Leave(X3fBits bits)
    {
        _at = (_at & ~7L) + bits.At;
        if (_at > (_held + (long)Overrun) << 3)
            throw new MalformedFileException($"A stream of the X3F file ends at {_end}, before its data does.");
    }

    /// <summary>Goes on at a byte of the stream.</summary>
    /// <exception cref="MalformedFileException">The offset is outside the stream.</exception>
    public void Seek(long offset)
    {
        if (offset < 0 || offset >= _end - _start)
            throw new MalformedFileException($"A row of the X3F file starts at {offset} of {_end - _start} bytes.");

        long at = _start + offset - _windowStart;
        if (at >= 0 && at < _held)
        {
            _at = at << 3;
            return;
        }

        _windowStart = _start + offset;
        _held = 0;
        _at = 0;
    }

    public void Dispose()
    {
        if (_window is null)
            return;
        CodecBuffers.Return(_window);
        _window = null;
    }

    // With the bytes that a look at the last bit of a run touches.
    private static long RunBytes(long runBits) => (runBits + 7) / 8 + 1 + sizeof(ulong);

    private static long FileBytes(long runBytes) => Math.Max(LeastWindow, 2 * runBytes);

    private void Load()
    {
        _cancellationToken.ThrowIfCancellationRequested();
        Span<byte> window = _window;
        int taken = (int)(_at >> 3);
        window[taken.._held].CopyTo(window);
        _windowStart += taken;
        _held -= taken;
        _at &= 7;
        int count = (int)Math.Min(FileBytes(_runBytes) - _held, _end - _windowStart - _held);
        if (_source.ReadAt(_windowStart + _held, window.Slice(_held, count)) != count)
            throw new MalformedFileException($"The X3F file ends inside the {count} bytes at {_windowStart + _held}.");
        _held += count;
        window[_held..].Clear();
    }
}

/// <summary>The bits of one run of <see cref="X3fBitReader"/>, which bounds how many are taken.</summary>
internal ref struct X3fBits(ReadOnlySpan<byte> bytes, int at)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;

    /// <summary>The place of the next bit.</summary>
    public int At { get; private set; } = at;

    /// <summary>The value of the next code.</summary>
    /// <exception cref="MalformedFileException">The bits start no code.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Value(X3fCodes codes)
    {
        int entry = Entry(codes, Next());
        At += entry >> 16;
        return (ushort)entry;
    }

    /// <summary>
    /// The next code and the number it announces, in as many bits as the code's value, 0-16: a first bit of 0 means a negative
    /// one.
    /// </summary>
    /// <exception cref="MalformedFileException">The bits start no code.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Difference(X3fCodes codes)
    {
        ulong next = Next();
        int entry = Entry(codes, next);
        int bits = (ushort)entry;
        next <<= entry >> 16;
        At += (entry >> 16) + bits;
        int isNegative = (int)((long)~next >> 63);
        return (int)(next >> 1 >> (63 - bits)) - (isNegative & (1 << bits) - 1);
    }

    /// <summary>The next 32 bits, the first one highest.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Word()
    {
        uint word = (uint)(Next() >> 32);
        At += 32;
        return word;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Entry(X3fCodes codes, ulong next)
    {
        int entry = Unsafe.Add(
            ref MemoryMarshal.GetArrayDataReference(codes.Direct),
            (nuint)(next >> (64 - X3fCodes.DirectBits))
        );
        return entry != 0 ? entry : codes.Find((uint)(next >> 32));
    }

    // At least 57 bits.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly ulong Next() => BinaryPrimitives.ReadUInt64BigEndian(_bytes[(At >> 3)..]) << (At & 7);
}
