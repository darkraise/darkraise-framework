using System.Diagnostics;
using System.IO.Compression;
using Darkraise.IO;
using Darkraise.IO.Compression;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Tiff;

// D14's running totals of one Decode or DecodeFrames call: what its pages decompress or deliver and what its open
// segments hold beside them, against MaxDecompressedBytes, and the bytes it reads for their segments and later pages'
// ICC profiles, against MaxInputBytes, so neither pages nor segments that share their data can multiply the work.
internal sealed class TiffBudget(DecodeLimits limits)
{
    private long _decompressed;
    private long _held;
    private long _read;

    public void Decompress(Int128 bytes, string what)
    {
        if (bytes > limits.MaxDecompressedBytes - _decompressed - _held)
        {
            string before = _decompressed > 0 ? $", after {_decompressed} bytes of the pages before it" : "";
            throw new ImageLimitExceededException(
                $"{what}{before}; the MaxDecompressedBytes limit is {limits.MaxDecompressedBytes}."
            );
        }

        _decompressed += (long)bytes;
    }

    // A buffer an open segment holds beside the page's rows, which the page's charge does not cover: counted from
    // Acquire until its Release, so the segments open at once and what they decode with share what the call has left.
    public void Acquire(long bytes, string what)
    {
        Hold(bytes, what);
        _held += bytes;
    }

    public void Release(long bytes) => _held -= bytes;

    // A buffer held only while one segment decodes: checked against what the call has left, and not kept.
    public void Hold(long bytes, string what)
    {
        if (bytes > limits.MaxDecompressedBytes - _decompressed - _held)
        {
            throw new ImageLimitExceededException(
                $"{what} needs {bytes} bytes beside the {_decompressed + _held} its pages and open segments take; the MaxDecompressedBytes limit is {limits.MaxDecompressedBytes}."
            );
        }
    }

    public void Read(long bytes, string what)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes > limits.MaxInputBytes - _read)
        {
            throw new ImageLimitExceededException(
                $"{what} brings the bytes read to {(Int128)_read + bytes}; the MaxInputBytes limit is {limits.MaxInputBytes}."
            );
        }

        _read += bytes;
    }
}

// The offsets and byte counts of a page's strips or tiles (D14): read into arrays sized by what the page needs, the
// entries past them unread, after the arrays and the page's bytes are charged to the call's MaxDecompressedBytes. A
// segment is opened only when it lies inside the file, and its bytes are charged to MaxInputBytes as it opens.
internal sealed class TiffSegmentTable
{
    private readonly long[] _offsets;
    private readonly long[] _counts;
    private readonly TiffPage _page;
    private readonly TiffBudget _budget;
    private readonly DecodeLimits _limits;
    private readonly long _segmentRowBytes;
    private CcittFaxDecoder? _fax;
    private byte[]? _jpegTables;

    private TiffSegmentTable(
        TiffPage page,
        long[] offsets,
        long[] counts,
        TiffBudget budget,
        DecodeLimits limits,
        long segmentRowBytes
    )
    {
        _page = page;
        _offsets = offsets;
        _counts = counts;
        _budget = budget;
        _limits = limits;
        _segmentRowBytes = segmentRowBytes;
    }

    // Whether the page's LZW data is the old LSB-first variant: libtiff decides it once a page, from the first two bytes
    // of the first segment it reads, which for the reference tool is segment 0.
    public bool LegacyLzw { get; private init; }

    // The page's first damaged line of CCITT data (D8), as its segment and the fax decoder name it, or null.
    public string? FaxDamage { get; private set; }

    // The page's first damaged JPEG segment (D9), or null.
    public string? JpegDamage { get; private set; }

    // segmentRowBytes is a stored row of one segment: a strip's or a tile's width of one plane, or of every sample, or
    // a row of data units, which holds rowsPerStored rows of pixels. deliveredPixelBytes is the largest pixel the page
    // may be delivered in.
    public static TiffSegmentTable Read(
        IByteSource source,
        TiffReader reader,
        TiffPage page,
        long segmentRowBytes,
        int rowsPerStored,
        int deliveredPixelBytes,
        TiffBudget budget,
        DecodeLimits limits
    )
    {
        Charge(page, segmentRowBytes, rowsPerStored, deliveredPixelBytes, budget);
        long[] offsets = AllocationHook.Allocate<long>(page.SegmentCount);
        long[] counts = AllocationHook.Allocate<long>(page.SegmentCount);
        reader.ReadInt64s(page.OffsetsEntry, offsets);
        long segmentBytes = segmentRowBytes * ((page.SegmentHeight + (long)rowsPerStored - 1) / rowsPerStored);
        if (page.ByteCountsEntry is { } entry)
        {
            reader.ReadInt64s(entry, counts);
            if (
                page.Compression == 1
                && !page.Tiled
                && page.SegmentCount == 1
                && LooksBad(offsets[0], counts[0], segmentBytes, source.Length)
            )
            {
                counts[0] = segmentBytes;
            }
        }
        else if (page.Compression == 1)
        {
            Array.Fill(counts, segmentBytes);
        }
        else
        {
            throw new MalformedFileException(
                $"TIFF page {page.Index}: {(page.Tiled ? "TileByteCounts" : "StripByteCounts")} is missing; it is derived for uncompressed data only."
            );
        }

        var table = new TiffSegmentTable(page, offsets, counts, budget, limits, segmentRowBytes)
        {
            LegacyLzw = page.Compression == 5 && StartsLegacyLzw(source, offsets[0], counts[0], page.ReverseBits),
        };
        if (page.JpegTables is { } tables)
        {
            // libtiff ignores a JPEGTables it cannot read, so the segments must then hold their own tables. The extent is
            // checked before the charge, so the size charged lies inside the file.
            try
            {
                reader.ReadBytes(tables, []);
                budget.Read((long)tables.StoredSize, $"TIFF page {page.Index}, JPEGTables");
                table._jpegTables = reader.ReadBytes(tables);
            }
            catch (MalformedFileException)
            {
                table._jpegTables = null;
            }
        }

        return table;
    }

    // cancellationToken is checked before each line of CCITT data (D14).
    public TiffSegmentDecoder Open(IByteSource source, long segment, CancellationToken cancellationToken)
    {
        long offset = _offsets[segment];
        long count = _counts[segment];
        string name = $"TIFF page {_page.Index}, {(_page.Tiled ? "tile" : "strip")} {segment}";
        if (offset < 0 || count < 0 || offset > source.Length || count > source.Length - offset)
        {
            throw new MalformedFileException(
                $"{name} at {offset} with {count} bytes lies past the end of the file, which holds {source.Length} bytes."
            );
        }

        if (count == 0)
        {
            throw new MalformedFileException($"{name} holds no bytes.");
        }

        // A JPEG segment is read whole with the page's tables spliced in front, each time it opens.
        _budget.Read(count + (_page.Compression == 7 ? _jpegTables?.Length ?? 0 : 0), name);

        // The JPEG codec asks libtiff for no bit reversal: its bytes are read as stored.
        var input = new TiffSegmentInput(source, offset, count, _page.ReverseBits && _page.Compression != 7, name);
        return _page.Compression switch
        {
            1 => new TiffSegmentDecoder.Raw(input, name),
            32773 => new TiffSegmentDecoder.PackBits(input, name),
            5 => new TiffSegmentDecoder.Lzw(input, LegacyLzw, name),
            8 or 32946 => new TiffSegmentDecoder.Deflate(input, name),
            2 or 3 or 4 => OpenFax(input, count, name, cancellationToken),
            7 => OpenJpeg(input, count, segment, name, cancellationToken),
            _ => throw new UnreachableException($"Compression {_page.Compression} has no row decoder."),
        };
    }

    internal void NoteFaxDamage(string what) => FaxDamage ??= what;

    // D9 and D14: a segment's samples are decoded whole, at most the larger of MaxPixels and 1,048,576 pixels, into
    // rows the segment decoder hands out one at a time. A strip holds its own rows, the page's last one as few as are
    // left; a tile holds every row of the tile. A strip's rows lie inside what the page's charge covers, because its band
    // is at most BandBytes; a tile's come beside a band of a whole row of tiles, one tile a plane, so they are acquired
    // from the call's budget until the segment closes.
    private TiffSegmentDecoder.Jpeg OpenJpeg(
        TiffSegmentInput input,
        long count,
        long segment,
        string name,
        CancellationToken cancellationToken
    )
    {
        int width = _page.SegmentWidth;
        long strip = segment % _page.SegmentsDown;
        int height = _page.Tiled
            ? _page.SegmentHeight
            : (int)Math.Min(_page.SegmentHeight, _page.Height - (strip * _page.SegmentHeight));
        long pixels = (long)width * _page.SegmentHeight;
        long cap = Math.Max(_limits.MaxPixels, 1L << 20);
        if (pixels > cap)
        {
            input.Dispose();
            throw new ImageLimitExceededException(
                $"{name} holds {width}x{_page.SegmentHeight} pixels of JPEG data; a JPEG strip or tile is limited to {cap} pixels."
            );
        }

        if (_segmentRowBytes * height > Array.MaxLength)
        {
            input.Dispose();
            throw new ImageLimitExceededException(
                $"{name} decodes to {_segmentRowBytes * height} bytes of samples, more than an array holds."
            );
        }

        long rowsBytes = _segmentRowBytes * height;
        long acquired = 0;
        if (_page.Tiled)
        {
            try
            {
                _budget.Acquire(rowsBytes, $"{name}: its decoded JPEG samples");
            }
            catch
            {
                input.Dispose();
                throw;
            }

            acquired = rowsBytes;
        }

        byte[] data;
        try
        {
            data = ReadWhole(input, count, name, "JPEG");
        }
        catch
        {
            _budget.Release(acquired);
            throw;
        }

        byte[] rows = CodecBuffers.Rent((int)rowsBytes);
        try
        {
            string? damage = TiffJpegStream.Decode(
                data.AsSpan(0, (int)count),
                _jpegTables,
                _page,
                width,
                height,
                !_page.Tiled && strip == _page.SegmentsDown - 1,
                rows,
                (int)_segmentRowBytes,
                _limits,
                _budget,
                name,
                cancellationToken
            );
            if (damage is not null)
            {
                JpegDamage ??= damage;
            }
        }
        catch
        {
            CodecBuffers.Return(rows);
            _budget.Release(acquired);
            throw;
        }
        finally
        {
            CodecBuffers.Return(data);
        }

        return new TiffSegmentDecoder.Jpeg(rows, (int)_segmentRowBytes, _budget, acquired, name);
    }

    // A segment's bytes, whole, in a rented buffer.
    private static byte[] ReadWhole(TiffSegmentInput input, long count, string name, string kind)
    {
        if (count > Array.MaxLength)
        {
            input.Dispose();
            throw new ImageLimitExceededException($"{name} holds {count} bytes of {kind} data, more than an array holds.");
        }

        byte[] data = CodecBuffers.Rent((int)count);
        try
        {
            if (input.ReadAtLeast(data.AsSpan(0, (int)count), (int)count, throwOnEndOfStream: false) < count)
            {
                throw new MalformedFileException($"{name} ends before its {count} bytes.");
            }
        }
        catch
        {
            CodecBuffers.Return(data);
            throw;
        }
        finally
        {
            input.Dispose();
        }

        return data;
    }

    // A CCITT segment's bytes are read whole (D8) into the page's one fax decoder, which carries from one segment to the
    // next what libtiff carries across a directory's strips.
    private TiffSegmentDecoder.Fax OpenFax(TiffSegmentInput input, long count, string name, CancellationToken cancellationToken)
    {
        byte[] data = ReadWhole(input, count, name, "CCITT");
        ReadOnlyMemory<byte> bytes = data.AsMemory(0, (int)count);
        if (_fax is null)
        {
            CcittFaxCoding coding = _page.Compression switch
            {
                2 => CcittFaxCoding.ModifiedHuffman,
                3 when (_page.T4Options & 1) != 0 => CcittFaxCoding.Group3TwoDimensional,
                3 => CcittFaxCoding.Group3OneDimensional,
                _ => CcittFaxCoding.Group4,
            };
            _fax = new CcittFaxDecoder(bytes, new CcittFaxOptions(coding), _page.SegmentWidth);
        }
        else
        {
            _fax.Restart(bytes);
        }

        return new TiffSegmentDecoder.Fax(this, _fax, data, name, cancellationToken);
    }

    // D14: the page's bytes and 16 bytes for each segment's offset and count, before either is allocated. A page's bytes
    // are the larger of what it delivers and what its segments decompress to: a page can store many samples it does not
    // deliver, and every stored byte is decompressed. Strips decompress the page's rows; tiles every row of every tile;
    // a row of data units counts once for the rows of pixels it holds.
    private static void Charge(TiffPage page, long segmentRowBytes, int rowsPerStored, int deliveredPixelBytes, TiffBudget budget)
    {
        long rows = page.Tiled
            ? ((page.SegmentHeight + (long)rowsPerStored - 1) / rowsPerStored) * page.SegmentCount
            : ((page.Height + (long)rowsPerStored - 1) / rowsPerStored) * (page.SegmentCount / page.SegmentsDown);
        Int128 stored = (Int128)segmentRowBytes * rows;
        Int128 delivered = (Int128)page.Width * page.Height * deliveredPixelBytes;
        Int128 arrays = (Int128)page.SegmentCount * 16;
        budget.Decompress(
            Int128.Max(stored, delivered) + arrays,
            $"TIFF page {page.Index} decompresses to {stored} bytes and decodes to {delivered}, and has {page.SegmentCount} {(page.Tiled ? "tiles" : "strips")}, 16 bytes each to locate"
        );
    }

    // libtiff's ByteCountLooksBad for a single uncompressed strip (owner choice 2): no count, one that runs past the
    // file, or one too small for the strip, unless the offset is 0.
    private static bool LooksBad(long offset, long count, long needed, long fileLength) =>
        offset != 0 && (count == 0 || (offset <= fileLength && count > fileLength - offset) || count < needed);

    private static bool StartsLegacyLzw(IByteSource source, long offset, long count, bool reverseBits)
    {
        Span<byte> first = stackalloc byte[2];
        if (count < 2 || offset < 0 || offset > source.Length - 2 || TiffSegmentInput.ReadFully(source, offset, first) < 2)
        {
            return false;
        }

        if (reverseBits)
        {
            TiffSegmentInput.Reverse(first);
        }

        return first[0] == 0 && (first[1] & 1) != 0;
    }
}

// The bytes of one strip or tile, read from the file as its decoder asks for them. FillOrder 2's bits are reversed as
// they arrive: libtiff reverses a segment's raw bytes before every decoder but JPEG's reads them.
internal sealed class TiffSegmentInput(IByteSource source, long offset, long count, bool reverseBits, string name) : Stream
{
    private readonly long _end = offset + count;
    private long _position = offset;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    // Reads from the current position without moving it.
    public int Peek(Span<byte> destination) => ReadAt(_position, destination);

    public override int Read(Span<byte> buffer)
    {
        int read = ReadAt(_position, buffer);
        _position += read;
        return read;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    internal static int ReadFully(IByteSource source, long position, Span<byte> destination)
    {
        int done = 0;
        while (done < destination.Length)
        {
            int read = source.ReadAt(position + done, destination[done..]);
            if (read <= 0)
            {
                break;
            }

            done += read;
        }

        return done;
    }

    internal static void Reverse(Span<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            uint b = bytes[i];
            b = ((b & 0xF0) >> 4) | ((b & 0x0F) << 4);
            b = ((b & 0xCC) >> 2) | ((b & 0x33) << 2);
            b = ((b & 0xAA) >> 1) | ((b & 0x55) << 1);
            bytes[i] = (byte)b;
        }
    }

    // The range was checked against the source's length when the segment opened, so a source that ends inside it has
    // changed or lied about its length.
    private int ReadAt(long position, Span<byte> buffer)
    {
        int wanted = (int)Math.Min(buffer.Length, _end - position);
        int read = ReadFully(source, position, buffer[..wanted]);
        if (read < wanted)
        {
            throw new MalformedFileException($"{name} ends at byte {position + read} of the file, inside its {count} bytes.");
        }

        if (reverseBits)
        {
            Reverse(buffer[..read]);
        }

        return read;
    }
}

// Decodes one segment's stored rows in order, each whole: a segment that ends before its last row or does not
// decompress fails with MalformedFileException (D10). Each decoder keeps its state between rows, so only the row being
// read is held, whatever the segment's size.
internal abstract class TiffSegmentDecoder : IDisposable
{
    private const int InputChunkBytes = 16 * 1024;

    private TiffSegmentDecoder(string name) => Name = name;

    protected string Name { get; }

    public abstract void ReadRow(Span<byte> row);

    // After the segment's last row.
    public virtual void Finish() { }

    public void Dispose()
    {
        Release();
        GC.SuppressFinalize(this);
    }

    protected abstract void Release();

    private MalformedFileException EndedEarly() => new($"{Name} ends before its last row.");

    internal sealed class Raw(TiffSegmentInput input, string name) : TiffSegmentDecoder(name)
    {
        public override void ReadRow(Span<byte> row)
        {
            if (input.ReadAtLeast(row, row.Length, throwOnEndOfStream: false) < row.Length)
            {
                throw EndedEarly();
            }
        }

        protected override void Release() => input.Dispose();
    }

    // libtiff's PackBitsDecode over the whole segment: a run may cross rows, the -128 header is skipped, and a run that
    // passes the segment's end is cut there without complaint.
    internal sealed class PackBits(TiffSegmentInput input, string name) : TiffSegmentDecoder(name)
    {
        private readonly byte[] _buffer = CodecBuffers.Rent(InputChunkBytes);
        private int _start;
        private int _end;
        private int _literal;
        private int _run;
        private byte _value;

        public override void ReadRow(Span<byte> row)
        {
            int filled = 0;
            while (filled < row.Length)
            {
                if (_run > 0)
                {
                    int n = Math.Min(_run, row.Length - filled);
                    row.Slice(filled, n).Fill(_value);
                    _run -= n;
                    filled += n;
                }
                else if (_literal > 0)
                {
                    if (_start == _end && !Refill())
                    {
                        throw EndedEarly();
                    }

                    int n = Math.Min(Math.Min(_literal, row.Length - filled), _end - _start);
                    _buffer.AsSpan(_start, n).CopyTo(row[filled..]);
                    _start += n;
                    _literal -= n;
                    filled += n;
                }
                else
                {
                    if (!Next(out byte header))
                    {
                        throw EndedEarly();
                    }

                    int code = (sbyte)header;
                    if (code >= 0)
                    {
                        _literal = code + 1;
                    }
                    else if (code != -128)
                    {
                        if (!Next(out _value))
                        {
                            throw EndedEarly();
                        }

                        _run = 1 - code;
                    }
                }
            }
        }

        protected override void Release()
        {
            CodecBuffers.Return(_buffer);
            input.Dispose();
        }

        private bool Next(out byte value)
        {
            if (_start == _end && !Refill())
            {
                value = 0;
                return false;
            }

            value = _buffer[_start++];
            return true;
        }

        private bool Refill()
        {
            _start = 0;
            _end = input.Read(_buffer.AsSpan(0, InputChunkBytes));
            return _end > 0;
        }
    }

    // LzwDecoder does not say how much input it took when its output fills, so it is fed 16 bytes at a time into a
    // staging buffer no 16 bytes can overflow: at most 15 codes (eleven bits held over, then 9-bit codes) of at most
    // 4,096 bytes each. Every call then takes all its input. libtiff fails a segment whose first code is not a clear
    // code, in either variant, and stops at the segment's last row without needing its end code.
    internal sealed class Lzw : TiffSegmentDecoder
    {
        private const int Piece = 16;
        private const int StagingBytes = 64 * 1024;

        private readonly TiffSegmentInput _input;
        private readonly LzwDecoder _decoder;
        private readonly byte[] _chunk;
        private readonly byte[] _staging;
        private int _chunkStart;
        private int _chunkEnd;
        private int _stagedStart;
        private int _stagedEnd;
        private LzwStatus? _final;

        public Lzw(TiffSegmentInput input, bool legacy, string name)
            : base(name)
        {
            Span<byte> first = stackalloc byte[2];
            bool clear =
                input.Peek(first) == 2
                && (legacy ? first[0] == 0 && (first[1] & 1) != 0 : first[0] == 0x80 && (first[1] & 0x80) == 0);
            if (!clear)
            {
                throw new MalformedFileException($"{name}'s LZW data does not start with a clear code.");
            }

            _input = input;
            _decoder = new LzwDecoder(legacy ? LzwOptions.TiffLegacy : LzwOptions.Tiff);
            _chunk = CodecBuffers.Rent(InputChunkBytes);
            _staging = CodecBuffers.Rent(StagingBytes);
        }

        public override void ReadRow(Span<byte> row)
        {
            int filled = 0;
            while (filled < row.Length)
            {
                if (_stagedStart < _stagedEnd)
                {
                    int n = Math.Min(_stagedEnd - _stagedStart, row.Length - filled);
                    _staging.AsSpan(_stagedStart, n).CopyTo(row[filled..]);
                    _stagedStart += n;
                    filled += n;
                    continue;
                }

                if (_final is { } final)
                {
                    throw new MalformedFileException(
                        final == LzwStatus.End
                            ? $"{Name}'s LZW data ends before its last row."
                            : $"{Name}'s LZW data uses a code not yet in its table."
                    );
                }

                if (_chunkStart == _chunkEnd)
                {
                    _chunkStart = 0;
                    _chunkEnd = _input.Read(_chunk.AsSpan(0, InputChunkBytes));
                    if (_chunkEnd == 0)
                    {
                        throw new MalformedFileException($"{Name}'s LZW data is not ended by its end code.");
                    }
                }

                int piece = Math.Min(Piece, _chunkEnd - _chunkStart);
                LzwResult result = _decoder.Decode(_chunk.AsSpan(_chunkStart, piece), _staging.AsSpan(0, StagingBytes));
                Debug.Assert(result.Status != LzwStatus.OutputFull, "16 bytes of codes overflowed the staging buffer.");
                _chunkStart += piece;
                _stagedStart = 0;
                _stagedEnd = result.Written;
                if (result.Status is LzwStatus.End or LzwStatus.Corrupt)
                {
                    _final = result.Status;
                }
            }
        }

        protected override void Release()
        {
            CodecBuffers.Return(_chunk);
            CodecBuffers.Return(_staging);
            _input.Dispose();
        }
    }

    internal sealed class Deflate : TiffSegmentDecoder
    {
        // FDICT: a preset dictionary, which libtiff's inflate refuses (Z_NEED_DICT) and ZLibStream reports with neither
        // InvalidDataException nor an end of data.
        private const byte PresetDictionaryFlag = 0x20;

        private readonly ZLibStream _zlib;

        public Deflate(TiffSegmentInput input, string name)
            : base(name)
        {
            Span<byte> header = stackalloc byte[2];
            if (input.Peek(header) == 2 && (header[1] & PresetDictionaryFlag) != 0)
            {
                throw new MalformedFileException($"{name}'s Deflate data asks for a preset dictionary.");
            }

            _zlib = new ZLibStream(input, CompressionMode.Decompress);
        }

        public override void ReadRow(Span<byte> row)
        {
            int read;
            try
            {
                read = _zlib.ReadAtLeast(row, row.Length, throwOnEndOfStream: false);
            }
            catch (InvalidDataException e)
            {
                throw new MalformedFileException($"{Name}'s Deflate data does not decompress: {e.Message}", e);
            }

            if (read < row.Length)
            {
                throw EndedEarly();
            }
        }

        // libtiff's inflate runs on past the segment's last byte for as long as it needs no room for more: through the
        // end of the block and the Adler-32 that ends the stream. One more byte asked for takes ZLibStream that far, and
        // at most one byte further, so a stream damaged after its last row fails here as it fails in libtiff.
        public override void Finish()
        {
            Span<byte> one = stackalloc byte[1];
            try
            {
                _ = _zlib.Read(one);
            }
            catch (InvalidDataException e)
            {
                throw new MalformedFileException($"{Name}'s Deflate data does not decompress: {e.Message}", e);
            }
        }

        protected override void Release() => _zlib.Dispose();
    }

    // A JPEG segment's rows, decoded whole when it opened; the bytes it acquired from the budget go back with them.
    internal sealed class Jpeg(byte[] rows, int rowBytes, TiffBudget budget, long acquired, string name)
        : TiffSegmentDecoder(name)
    {
        private int _row;

        public override void ReadRow(Span<byte> row)
        {
            rows.AsSpan(_row * rowBytes, rowBytes).CopyTo(row);
            _row++;
        }

        protected override void Release()
        {
            CodecBuffers.Return(rows);
            budget.Release(acquired);
        }
    }

    // One row a fax line. The bytes arrive first bit highest: libtiff leaves a fax segment's bytes as stored and its
    // decoder reads FillOrder 2's lowest bit first, which the input's reversal of them gives too. A damaged line is
    // completed as libtiff completes it and the rows after a premature end are zero samples (D8); the first damaged
    // line is noted on the table for the page's warning.
    internal sealed class Fax(
        TiffSegmentTable table,
        CcittFaxDecoder decoder,
        byte[] data,
        string name,
        CancellationToken cancellationToken
    ) : TiffSegmentDecoder(name)
    {
        private long _line;

        public override void ReadRow(Span<byte> row)
        {
            TiffCheckpoints.Check(TiffCheckpoint.FaxLine, _line, cancellationToken);
            if (decoder.ReadLine(row) == CcittFaxLine.Damaged)
            {
                table.NoteFaxDamage($"{Name}, line {_line}: {decoder.Problem}");
            }

            _line++;
        }

        protected override void Release() => CodecBuffers.Return(data);
    }
}
