// Origin: https://dechifro.org/dcraw/dcraw.c (ljpeg_start, ljpeg_diff, ljpeg_row, lossless_dng_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>
/// Reads one lossless JPEG stream (SOF3) row by row from top to bottom, holding one row and a bounded window of the file,
/// so that a file with one segment for the whole picture costs no second copy of it. The caller puts the samples where its
/// format wants them: DNG tiles, CR2 slices, ARW and 3FR tiles. Not for use from two threads at once.
/// </summary>
/// <remarks>
/// A row holds <see cref="Width"/> units after each other. A unit is one MCU: the samples of the first component, row by row
/// of its block, then one sample of each other component. With sampling factors of 1 it is one sample of each component.
/// Canon's sRAW and mRAW streams have a first component of 2x1 or 2x2 and two others; each luma sample but the row's first
/// is then predicted from the luma sample before it.
/// </remarks>
internal sealed class LosslessJpegReader : IDisposable
{
    /// <summary>The most bytes of the file held at once.</summary>
    internal const int WindowBytes = 64 * 1024;

    /// <summary>The most components a stream may have.</summary>
    internal const int MaxComponents = 4;

    private const int Soi = 0xD8;
    private const int Eoi = 0xD9;
    private const int LosslessHuffman = 0xC3;
    private const int DefineTables = 0xC4;
    private const int StartOfScan = 0xDA;
    private const int DefineRestart = 0xDD;

    private readonly IByteSource _source;
    private readonly RawDecodeContext _context;
    private readonly bool _category16HasBits;
    private readonly bool _ownsBuffers;
    private byte[]? _window;
    private byte[]? _above;

    // The table of each sample of a unit.
    private readonly LosslessJpegTable[] _tables = new LosslessJpegTable[6];
    private int _predictor;
    private int _rowsPerRestart;
    private int _row;

    // The next byte to load lies at _position of the window, which holds _filled bytes; the file goes on at _next.
    private long _next;
    private readonly long _end;
    private long _bytesLeft;
    private int _position;
    private int _filled;

    // The next bit is the highest one. Once the entropy-coded data ends, zeros follow it, which _padding counts.
    private ulong _bits;
    private int _count;
    private long _padding;
    private int _marker = -1;

    private LosslessJpegReader(
        IByteSource source,
        long offset,
        long length,
        bool category16HasBits,
        RawDecodeContext context,
        byte[]? window,
        byte[]? above
    )
    {
        _source = source;
        _context = context;
        _category16HasBits = category16HasBits;
        _ownsBuffers = window is null;
        _above = above;
        _next = offset;
        _end = offset < 0 || length < 0 || offset > source.Length ? offset : offset + Math.Min(length, source.Length - offset);
        _bytesLeft = context.Limits.MaxInputBytes;
        _window = window ?? CodecBuffers.Rent(WindowBytes);
    }

    /// <summary>The units in a row: the frame's width over the first component's horizontal factor, rounded up.</summary>
    public int Width { get; private set; }

    /// <summary>The rows of units: the frame's height over the first component's vertical factor, rounded up.</summary>
    public int Height { get; private set; }

    /// <summary>The samples of a unit, 1-6: <see cref="LumaSamples"/> and one for each further component.</summary>
    public int SamplesPerUnit { get; private set; }

    /// <summary>The samples the first component has in a unit: 1, 2 or 4. The other components have one.</summary>
    public int LumaSamples { get; private set; }

    /// <summary>
    /// The bits of a sample, 1-16: the frame's precision less the scan's point transform. Samples are not scaled, and may be
    /// larger than that: the differences count modulo 2^16, and writers exist that state too low a precision.
    /// </summary>
    public int Precision { get; private set; }

    /// <summary>Reads the headers of the stream at <paramref name="offset"/>.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The bytes the stream may take; it may end before them.</param>
    /// <param name="maxSamples">The most samples the caller can use; a frame of more is refused before allocating.</param>
    /// <param name="maxRowBytes">The most bytes the reader may hold beside its window: a row of samples.</param>
    /// <param name="category16HasBits">See <see cref="RawSegmentLayout.Category16HasBits"/>.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="UnsupportedFormatException">
    /// The frame is not lossless Huffman JPEG, or has sampling factors the remarks do not name.
    /// </exception>
    public static LosslessJpegReader Open(
        IByteSource source,
        long offset,
        long length,
        long maxSamples,
        long maxRowBytes,
        bool category16HasBits,
        RawDecodeContext context
    ) =>
        TryOpen(source, offset, length, maxSamples, category16HasBits, context, null, null, maxRowBytes)
        ?? throw new UnsupportedFormatException($"The JPEG frame at offset {offset} is not lossless.");

    /// <summary>
    /// <see cref="Open"/> for a caller that has another decoder for other frames, and may lend the buffers.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The bytes the stream may take.</param>
    /// <param name="maxSamples">The most samples the caller can use.</param>
    /// <param name="category16HasBits">See <see cref="RawSegmentLayout.Category16HasBits"/>.</param>
    /// <param name="context">The decode.</param>
    /// <param name="window">A buffer of at least <see cref="WindowBytes"/>, or null to rent both.</param>
    /// <param name="above">A buffer for the longest row the caller takes; a frame of longer rows is refused.</param>
    /// <param name="maxRowBytes">The most bytes the row may take that the reader rents without <paramref name="above"/>.</param>
    /// <returns>Null when the frame is of any other kind, which another decoder may read.</returns>
    internal static LosslessJpegReader? TryOpen(
        IByteSource source,
        long offset,
        long length,
        long maxSamples,
        bool category16HasBits,
        RawDecodeContext context,
        byte[]? window,
        byte[]? above,
        long maxRowBytes = long.MaxValue
    )
    {
        var reader = new LosslessJpegReader(source, offset, length, category16HasBits, context, window, above);
        bool ready = false;
        try
        {
            ready = reader.ReadHeaders(maxSamples, maxRowBytes);
            return ready ? reader : null;
        }
        finally
        {
            if (!ready)
                reader.Dispose();
        }
    }

    /// <summary>Decodes the next row; at most <see cref="Height"/> calls. A caller that needs fewer rows stops calling.</summary>
    /// <param name="samples">Gets <see cref="Width"/> times <see cref="SamplesPerUnit"/> samples.</param>
    /// <exception cref="MalformedFileException">The stream is damaged or ends inside the row.</exception>
    public void ReadRow(Span<ushort> samples)
    {
        ObjectDisposedException.ThrowIf(_window is null || _above is null, this);
        ArgumentOutOfRangeException.ThrowIfNotEqual(samples.Length, Width * SamplesPerUnit, nameof(samples));
        if (_row >= Height)
            throw new InvalidOperationException($"All {Height} rows of the lossless JPEG stream are read.");

        _context.CancellationToken.ThrowIfCancellationRequested();
        bool first = _row == 0 || (_rowsPerRestart != 0 && _row % _rowsPerRestart == 0);
        if (first && _row != 0)
            Restart();

        Span<ushort> above = MemoryMarshal.Cast<byte, ushort>(_above.AsSpan())[..samples.Length];
        ReadDifferences(samples);
        if (_count < _padding)
            throw Damaged($"ends inside row {_row} of {Height}");

        if (LumaSamples > 1)
            PredictSubsampled(samples, above, first);
        else
            Predict(samples, above, first);

        samples.CopyTo(above);
        _row++;
    }

    public void Dispose()
    {
        if (_ownsBuffers)
        {
            if (_window is not null)
                CodecBuffers.Return(_window);
            if (_above is not null)
                CodecBuffers.Return(_above);
        }

        _window = null;
        _above = null;
    }

    private static MalformedFileException Damaged(string how) => new($"A lossless JPEG stream {how}.");

    // Whether the frame is lossless; its fields are then set and the entropy-coded data is next.
    private bool ReadHeaders(long maxSamples, long maxRowBytes)
    {
        if (ReadByte() != 0xFF || ReadByte() != Soi)
            throw Damaged("does not start with an SOI marker");

        var tables = new LosslessJpegTable?[MaxComponents];
        int components = 0;
        int interval = 0;
        while (true)
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            int marker = NextMarker();
            if (marker is Soi or Eoi or (>= 0xD0 and <= 0xD7))
                throw Damaged($"has marker {marker:X2} before its scan");

            int length = ReadUInt16() - 2;
            if (length < 0)
                throw Damaged($"has a {marker:X2} segment of {length + 2} bytes");

            switch (marker)
            {
                case DefineTables:
                    ReadTables(tables, length);
                    break;
                case LosslessHuffman:
                    if (components != 0)
                        throw Damaged("has two frames");
                    components = ReadFrame(length, maxSamples, maxRowBytes);
                    break;
                case >= 0xC0 and <= 0xCF and not (0xC8 or 0xCC):
                    return false;
                case DefineRestart:
                    if (length < 2)
                        throw Damaged("has a restart interval without a value");
                    interval = ReadUInt16();
                    Skip(length - 2);
                    break;
                case StartOfScan:
                    if (components == 0)
                        throw Damaged("has a scan before its frame");
                    ReadScan(tables, components, length);
                    if (interval % Width != 0)
                        throw Damaged($"restarts every {interval} units, which is not whole rows of {Width}");
                    _rowsPerRestart = interval / Width;
                    return true;
                default:
                    Skip(length);
                    break;
            }
        }
    }

    private void ReadTables(LosslessJpegTable?[] tables, int length)
    {
        Span<byte> counts = stackalloc byte[LosslessJpegTable.LongestCode];
        while (length > 0)
        {
            int name = ReadByte();
            int total = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                counts[i] = (byte)ReadByte();
                total += counts[i];
            }

            length -= 1 + counts.Length + total;
            if (length < 0 || total > 256)
                throw Damaged($"has a Huffman table of {total} codes that its segment does not hold");

            var values = new byte[total];
            for (int i = 0; i < values.Length; i++)
                values[i] = (byte)ReadByte();

            // Class 1 is for the AC coefficients of DCT frames.
            if (name < MaxComponents)
            {
                tables[name] =
                    LosslessJpegTable.Create(counts, values)
                    ?? throw Damaged($"has a Huffman table {name} of more codes than their lengths allow");
            }
        }
    }

    private int ReadFrame(int length, long maxSamples, long maxRowBytes)
    {
        if (length < 6)
            throw Damaged("has a frame header that is cut short");
        int precision = ReadByte();
        int height = ReadUInt16();
        int width = ReadUInt16();
        int components = ReadByte();
        if (precision is < 2 or > 16 || width == 0 || height == 0 || components == 0 || length < 6 + 3 * components)
            throw Damaged($"has a frame of {width}x{height} with {components} components of {precision} bits");
        if (components > MaxComponents)
            throw new UnsupportedFormatException($"A lossless JPEG frame has {components} components; at most 4 are read.");

        int factors = 0x11;
        bool others = true;
        for (int i = 0; i < components; i++)
        {
            ReadByte();
            int both = ReadByte();
            ReadByte();
            if (i == 0)
                factors = both;
            else
                others &= both == 0x11;
        }

        Skip(length - 6 - 3 * components);

        // The unit of a scan of one component is one sample, whatever its factors (T.81 A.2.2).
        if (components == 1)
            factors = 0x11;
        if (factors is not (0x11 or 0x21 or 0x22) || !others || (factors != 0x11 && components != 3))
        {
            throw new UnsupportedFormatException(
                $"A lossless JPEG frame has {components} components, the first with sampling factors {factors:X2}."
            );
        }

        int across = factors >> 4;
        int down = factors & 15;
        Precision = precision;
        LumaSamples = across * down;
        SamplesPerUnit = LumaSamples + components - 1;
        Width = (width + across - 1) / across;
        Height = (height + down - 1) / down;
        int rowSamples = Width * SamplesPerUnit;
        long samples = (long)rowSamples * Height;
        if (samples > maxSamples)
        {
            throw new ImageLimitExceededException(
                $"A lossless JPEG frame of {width}x{height} with {components} components holds {samples} samples; its place takes {maxSamples}."
            );
        }

        if (_ownsBuffers && rowSamples * sizeof(ushort) > maxRowBytes)
        {
            throw new ImageLimitExceededException(
                $"A row of a lossless JPEG frame takes {rowSamples * sizeof(ushort)} bytes; the limit leaves {maxRowBytes}."
            );
        }

        if (_ownsBuffers)
            _above = CodecBuffers.Rent(rowSamples * sizeof(ushort));
        else if (rowSamples > _above!.Length / sizeof(ushort))
            throw Damaged($"has rows of {rowSamples} samples, longer than its place");
        return components;
    }

    // The tables are taken by position: writers exist whose scan names other components than their frame.
    private void ReadScan(LosslessJpegTable?[] tables, int components, int length)
    {
        int count = length < 1 ? 0 : ReadByte();
        if (length < 4 + 2 * count)
            throw Damaged("has a scan header that is cut short");
        if (count != components)
            throw new UnsupportedFormatException($"A lossless JPEG scan holds {count} of its frame's {components} components.");

        int sample = 0;
        for (int i = 0; i < count; i++)
        {
            ReadByte();
            int name = ReadByte() >> 4;
            LosslessJpegTable table =
                (name < MaxComponents ? tables[name] : null)
                ?? throw Damaged($"names Huffman table {name}, which it does not hold");
            for (int k = i == 0 ? LumaSamples : 1; k > 0; k--)
                _tables[sample++] = table;
        }

        _predictor = ReadByte();
        ReadByte();
        int transform = ReadByte() & 15;
        Skip(length - 4 - 2 * count);
        if (_predictor is < 1 or > 7 || transform >= Precision)
            throw Damaged($"has predictor {_predictor} and point transform {transform} for {Precision} bits");
        if (LumaSamples > 1 && _predictor != 1)
        {
            throw new UnsupportedFormatException(
                $"A lossless JPEG stream with subsampled components uses predictor {_predictor}; only 1 is read."
            );
        }

        Precision -= transform;
    }

    // Every restart interval is whole rows. dcraw applies the selected predictor to the row after a marker, which T.81
    // H.1.2.1 gives predictor 1, as it does the stream's first row.
    private void Restart()
    {
        int marker = _marker >= 0 ? _marker : NextMarker();
        if (marker is < 0xD0 or > 0xD7)
            throw Damaged($"has marker {marker:X2} in place of the restart before row {_row}");
        _marker = -1;
        _bits = 0;
        _count = 0;
        _padding = 0;
    }

    private void ReadDifferences(Span<ushort> samples)
    {
        ReadOnlySpan<LosslessJpegTable> tables = _tables.AsSpan(0, SamplesPerUnit);
        byte[] window = _window!;
        ulong bits = _bits;
        int count = _count;
        int position = _position;
        int lastWhole = LastWhole();
        int unit = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            // A code and its difference take at most 32 bits.
            if (count < 32)
            {
                ulong next =
                    position <= lastWhole ? BinaryPrimitives.ReadUInt64BigEndian(window.AsSpan(position)) : ulong.MaxValue;
                if (HasMarkerByte(next))
                {
                    _bits = bits;
                    _count = count;
                    _position = position;
                    Load();
                    bits = _bits;
                    count = _count;
                    position = _position;
                    lastWhole = LastWhole();
                }
                else
                {
                    // The part of a byte that is loaded without being counted is loaded again, onto itself.
                    bits |= next >> count;
                    int bytes = (63 - count) >> 3;
                    position += bytes;
                    count += bytes << 3;
                }
            }

            LosslessJpegTable table = tables[unit];
            if (++unit == tables.Length)
                unit = 0;

            int entry = table.Lookup[(int)(bits >> (64 - LosslessJpegTable.LookupBits))];
            if ((entry & LosslessJpegTable.WholeDifference) != 0)
            {
                int length = entry & LosslessJpegTable.LengthMask;
                bits <<= length;
                count -= length;
                samples[i] = (ushort)(entry >> LosslessJpegTable.DifferenceShift);
                continue;
            }

            int code = entry & LosslessJpegTable.LengthMask;
            int category = entry >> LosslessJpegTable.CategoryShift;
            if (entry == 0 && !table.TryFindLong((int)(bits >> 48), out code, out category))
                throw Damaged($"holds a code that is in no table, in row {_row}");
            bits <<= code;
            count -= code;
            if (category == 0)
            {
                samples[i] = 0;
                continue;
            }

            if (category >= LosslessJpegTable.LargestCategory)
            {
                if (category > LosslessJpegTable.LargestCategory)
                    throw Damaged($"holds a difference of category {category}, in row {_row}");
                if (!_category16HasBits)
                {
                    samples[i] = 0x8000;
                    continue;
                }
            }

            samples[i] = (ushort)LosslessJpegTable.Extend((int)(bits >> (64 - category)), category);
            bits <<= category;
            count -= category;
        }

        _bits = bits;
        _count = count;
        _position = position;
    }

    // The last position eight bytes can be taken from at once: none when a marker has ended the data.
    private int LastWhole() => _marker >= 0 ? -1 : _filled - 8;

    private static bool HasMarkerByte(ulong bytes) => ((~bytes - 0x0101010101010101UL) & bytes & 0x8080808080808080UL) != 0;

    private void Predict(Span<ushort> row, ReadOnlySpan<ushort> above, bool first)
    {
        int unit = SamplesPerUnit;
        for (int c = 0; c < unit; c++)
            row[c] += first ? (ushort)(1 << (Precision - 1)) : above[c];

        // The samples one unit to the left, above, and above that one: Ra, Rb and Rc of T.81 table H.1.
        Span<ushort> x = row[unit..];
        Span<ushort> a = row[..x.Length];
        ReadOnlySpan<ushort> b = above.Slice(unit, x.Length);
        ReadOnlySpan<ushort> c0 = above[..x.Length];
        switch (first ? 1 : _predictor)
        {
            case 1:
                for (int i = 0; i < x.Length; i++)
                    x[i] += a[i];
                break;
            case 2:
                for (int i = 0; i < x.Length; i++)
                    x[i] += b[i];
                break;
            case 3:
                for (int i = 0; i < x.Length; i++)
                    x[i] += c0[i];
                break;
            case 4:
                for (int i = 0; i < x.Length; i++)
                    x[i] += (ushort)(a[i] + b[i] - c0[i]);
                break;
            case 5:
                for (int i = 0; i < x.Length; i++)
                    x[i] += (ushort)(a[i] + ((b[i] - c0[i]) >> 1));
                break;
            case 6:
                for (int i = 0; i < x.Length; i++)
                    x[i] += (ushort)(b[i] + ((a[i] - c0[i]) >> 1));
                break;
            default:
                for (int i = 0; i < x.Length; i++)
                    x[i] += (ushort)((a[i] + b[i]) >> 1);
                break;
        }
    }

    private void PredictSubsampled(Span<ushort> row, ReadOnlySpan<ushort> above, bool first)
    {
        var start = (ushort)(1 << (Precision - 1));
        ushort luma = first ? start : above[0];
        for (int c = LumaSamples; c < SamplesPerUnit; c++)
            row[c] += first ? start : above[c];

        for (int x = 0; x < row.Length; x += SamplesPerUnit)
        {
            for (int c = 0; c < LumaSamples; c++)
                luma = row[x + c] += luma;
            if (x == 0)
                continue;
            for (int c = LumaSamples; c < SamplesPerUnit; c++)
                row[x + c] += row[x + c - SamplesPerUnit];
        }
    }

    // Loads bytes one at a time, for those that need a look: FF 00 is a byte FF, fill bytes before it or before a marker
    // are dropped, and a marker or the end of the stream ends the data.
    private void Load()
    {
        while (_count <= 56)
        {
            int value = _marker >= 0 ? -1 : ReadByteOrEnd();
            if (value == 0xFF)
            {
                int next;
                do next = ReadByteOrEnd();
                while (next == 0xFF);
                if (next > 0)
                    _marker = next;
                if (next != 0)
                    value = -1;
            }

            if (value >= 0)
                _bits |= (ulong)value << (56 - _count);
            else
                _padding += 8;
            _count += 8;
        }
    }

    // The code of the next marker, past any bytes before it.
    private int NextMarker()
    {
        while (true)
        {
            while (ReadByte() != 0xFF) { }
            int code;
            do code = ReadByte();
            while (code == 0xFF);
            if (code != 0)
                return code;
        }
    }

    private int ReadUInt16() => ReadByte() << 8 | ReadByte();

    private void Skip(int bytes)
    {
        for (; bytes > 0; bytes--)
            ReadByte();
    }

    private int ReadByte()
    {
        int value = ReadByteOrEnd();
        return value >= 0 ? value : throw Damaged("ends before its data does");
    }

    private int ReadByteOrEnd() => _position < _filled || FillWindow() ? _window![_position++] : -1;

    // Moves on in the file with the bytes not used yet at the front, so that eight can be read at once but at its end.
    private bool FillWindow()
    {
        _context.CancellationToken.ThrowIfCancellationRequested();
        int kept = _filled - _position;
        _window.AsSpan(_position, kept).CopyTo(_window);
        _position = 0;
        _filled = kept;
        int wanted = (int)Math.Min(WindowBytes - kept, _end - _next);
        int read = wanted <= 0 ? 0 : _source.ReadAt(_next, _window.AsSpan(kept, wanted));
        if (read <= 0)
            return false;
        _next += read;
        _filled += read;
        _bytesLeft -= read;
        return _bytesLeft >= 0
            ? true
            : throw new ImageLimitExceededException(
                $"A lossless JPEG stream is longer than the {_context.Limits.MaxInputBytes} bytes a decode may read."
            );
    }
}
