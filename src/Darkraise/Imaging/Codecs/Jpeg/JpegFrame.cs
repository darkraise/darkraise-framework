// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jpeglib.h
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>A frame header (SOFn) with the geometry libjpeg's <c>initial_setup</c> derives from it.</summary>
internal sealed class JpegFrame
{
    public required int Marker { get; init; }

    /// <summary>The byte offset of the SOFn marker.</summary>
    public required long Offset { get; init; }

    public required int Precision { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required JpegComponent[] Components { get; init; }
    public required bool Progressive { get; init; }
    public required bool Arithmetic { get; init; }
    public required bool Lossless { get; init; }
    public required int MaxH { get; init; }
    public required int MaxV { get; init; }

    /// <summary>MCUs per row of a fully interleaved scan.</summary>
    public required int McusPerLine { get; init; }

    /// <summary>MCU rows of a fully interleaved scan (libjpeg's <c>total_iMCU_rows</c>).</summary>
    public required int McuRows { get; init; }

    /// <summary>The samples per side of a data unit: 8 for DCT frames, 1 for lossless ones.</summary>
    public int DataUnit => Lossless ? 1 : 8;
}

/// <summary>One frame component; blocks are data units, so lossless "blocks" are single samples.</summary>
internal sealed class JpegComponent
{
    public required int Id { get; init; }
    public required int Index { get; init; }
    public required int H { get; init; }
    public required int V { get; init; }
    public required int QuantTable { get; init; }
    public required int BlocksPerLine { get; init; }
    public required int BlockRows { get; init; }
}

/// <summary>A scan header (SOS); <see cref="DcTable"/> and <see cref="AcTable"/> are indexed like <see cref="Components"/>.</summary>
internal sealed class JpegScan
{
    public required JpegComponent[] Components { get; init; }
    public required int Ss { get; init; }
    public required int Se { get; init; }
    public required int Ah { get; init; }
    public required int Al { get; init; }
    public required int[] DcTable { get; init; }
    public required int[] AcTable { get; init; }

    /// <summary>The offset of the first entropy-coded byte, just past the SOS segment.</summary>
    public required long DataOffset { get; init; }
}

/// <summary>A DHT table as stored: <see cref="Bits"/>[1..16] code counts per length, <see cref="Values"/> the symbols.</summary>
internal sealed class JpegHuffmanTable(byte[] bits, byte[] values)
{
    public byte[] Bits { get; } = bits;
    public byte[] Values { get; } = values;
}

/// <summary>The DAC conditioning values of the 16 arithmetic tables, with the defaults SOI sets (L 0, U 1, Kx 5).</summary>
internal sealed class JpegArithmeticConditioning
{
    public const int Tables = 16;

    public byte[] DcL { get; } = new byte[Tables];
    public byte[] DcU { get; } = [.. Enumerable.Repeat((byte)1, Tables)];
    public byte[] AcK { get; } = [.. Enumerable.Repeat((byte)5, Tables)];
}

/// <summary>Everything the marker reader collected up to and including the first SOS header.</summary>
internal sealed class JpegHeaders
{
    public JpegFrame Frame { get; set; } = null!;

    /// <summary>The quantization tables in natural order.</summary>
    public ushort[]?[] QuantTables { get; } = new ushort[]?[4];
    public JpegHuffmanTable?[] HuffmanDc { get; } = new JpegHuffmanTable?[4];
    public JpegHuffmanTable?[] HuffmanAc { get; } = new JpegHuffmanTable?[4];
    public JpegArithmeticConditioning ArithmeticConditioning { get; } = new();
    public int RestartInterval { get; set; }

    /// <summary>The last JFIF APP0 read before the first scan, or null.</summary>
    public JfifInfo? Jfif { get; set; }

    /// <summary>The last Adobe APP14 read before the first scan, or null.</summary>
    public AdobeInfo? Adobe { get; set; }

    /// <summary>The metadata blocks read before the first scan.</summary>
    public JpegMetadata Metadata { get; set; } = new();

    /// <summary>The offset of the first SOS marker's <c>FF</c>.</summary>
    public long FirstSosOffset { get; set; }
    public JpegScan FirstScan { get; set; } = null!;

    /// <summary>Bytes skipped while looking for a marker (libjpeg's <c>discarded_bytes</c>), summed.</summary>
    public long DiscardedBytes { get; set; }
}

/// <summary>
/// The bytes the marker reader walks: a whole file in memory for a decode, or an <see cref="IByteSource"/> for an identify,
/// read only as far as asked so that <see cref="BytesRead"/> ends where the reader stopped.
/// </summary>
internal sealed class JpegInput
{
    private readonly IByteSource? _source;
    private byte[] _window;
    private long _windowStart;
    private int _windowLength;

    public JpegInput(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _window = data;
        _windowLength = data.Length;
        Length = data.Length;
    }

    public JpegInput(IByteSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _window = [];
        Length = source.Length;
    }

    public long Length { get; }
    public long Position { get; set; }

    /// <summary>The end of the furthest byte read so far.</summary>
    public long BytesRead { get; private set; }

    /// <summary>
    /// When set, the bytes past the end read as <c>FF D9</c> repeated, as libjpeg's source manager supplies them once the
    /// file runs out, and a position past the end is kept rather than clamped.
    /// </summary>
    public bool PadWithEoi { get; set; }

    /// <summary>True once a read in <see cref="PadWithEoi"/> mode has gone past the end.</summary>
    public bool ReadPastEnd { get; private set; }

    /// <summary>Makes the next <paramref name="count"/> bytes available with one read, so the reads that follow cost none.</summary>
    public void Prefetch(int count) => Ensure(count);

    /// <summary>The next byte, or -1 at the end (never in <see cref="PadWithEoi"/> mode).</summary>
    public int ReadByte()
    {
        if (Ensure(1) < 1)
            return PadWithEoi ? Pad(Position++) : -1;
        return _window[(int)(Position++ - _windowStart)];
    }

    /// <summary>
    /// Up to <paramref name="count"/> bytes; fewer only at the end, and never fewer in <see cref="PadWithEoi"/> mode.
    /// Valid until the next read.
    /// </summary>
    public ReadOnlySpan<byte> Read(int count)
    {
        int available = Ensure(count);
        if (available < count && PadWithEoi)
        {
            byte[] padded = new byte[count];
            if (available > 0)
                _window.AsSpan((int)(Position - _windowStart), available).CopyTo(padded);
            for (int i = available; i < count; i++)
                padded[i] = (byte)Pad(Position + i);
            Position += count;
            return padded;
        }
        var span = _window.AsSpan((int)(Position - _windowStart), Math.Min(count, available));
        Position += span.Length;
        return span;
    }

    private int Pad(long position)
    {
        ReadPastEnd = true;
        return ((position - Length) & 1) == 0 ? 0xFF : 0xD9;
    }

    private int Ensure(int count)
    {
        if (Position >= Length)
            return 0;
        long end = Math.Min(Position + count, Length);
        if (Position >= _windowStart && end <= _windowStart + _windowLength)
        {
            BytesRead = Math.Max(BytesRead, end);
            return (int)(end - Position);
        }
        if (_source is null || Position >= Length)
            return (int)Math.Max(0, end - Position);
        int want = (int)(end - Position);
        if (_window.Length < want)
            _window = AllocationHook.Allocate<byte>(want);
        _windowStart = Position;
        _windowLength = _source.ReadAt(Position, _window.AsSpan(0, want));
        BytesRead = Math.Max(BytesRead, _windowStart + _windowLength);
        return _windowLength;
    }
}
