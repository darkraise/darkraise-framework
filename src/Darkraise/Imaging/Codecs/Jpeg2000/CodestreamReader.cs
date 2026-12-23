// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/j2k.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Reads a codestream's main header and every tile-part header.
internal static class CodestreamReader
{
    // offset, length: the codestream within the source; length may pass the end of a truncated source.
    // Reads marker segments only, never packets. Before anything is sized from them it checks the picture's size
    // against limits.CheckImage, the segments it keeps besides the main COD and QCD (PPM, PPT, POC, COC, QCC, RGN and a
    // tile's own coding) with what they are resolved into against MaxMetadataBytes in all, and the tiles against 65535;
    // a tile-part takes at least its header's 12 bytes of the file. The resolutions of all components in all tiles,
    // with what a tile's progression changes take beside them, are held to a sixteenth of MaxPixels.
    // COM, CRG, TLM, PLM, PLT and unknown segments are stepped over by their length and never read into memory.
    // Throws MalformedFileException when the main header is unusable, UnsupportedFormatException for a Part 2 feature
    // (MCT, MCC, MCO, CBD, a precision over 31, mixed high throughput blocks). Either of them once a tile-part is read
    // ends the reading and keeps the tile-parts before it; no tile-part at all is malformed. warnings gets
    // Jpeg2000Warnings.Damaged for it, or Jpeg2000Warnings.Truncated when Truncated is set: the last tile-part passes
    // the end, or a tile, or a tile-part a tile announced, is not there.
    internal static CodestreamIndex Read(
        IByteSource source,
        long offset,
        long length,
        DecodeLimits limits,
        List<DecodeWarning> warnings,
        CancellationToken cancellationToken
    ) => new Session(source, offset, length, limits, warnings, cancellationToken).Read();

    private sealed class Session(
        IByteSource source,
        long offset,
        long length,
        DecodeLimits limits,
        List<DecodeWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        private const int TilePartHeaderBytes = 12;

        // What a kept PPM or PPT segment takes besides its bytes.
        private const int SegmentBytes = 64;

        // The bytes looked at together for the end marker.
        private const int EndWindowBytes = 4096;

        // A decode lays out every resolution of every component of a tile, empty ones too, whatever it is asked for, and
        // that takes as long as decoding some pixels. MinResolutions are allowed under any limit.
        private const int PixelsPerResolution = 16;
        private const long MinResolutions = 1 << 16;

        // Every tile goes over all progression changes, whether they give it packets or not. ChangesPerLayout of them take
        // less time than laying out the tile's resolutions and ResolutionsPerChanges more.
        private const int ChangesPerLayout = 128;
        private const int ResolutionsPerChanges = 16;

        private readonly long _start = offset;
        private readonly long _end = offset + Math.Clamp(source.Length - offset, 0, length);
        private readonly Dictionary<int, CodestreamCoding> _tileCodings = [];

        // The packet headers of each tile that stand apart from its packets, in order.
        private readonly Dictionary<int, List<ReadOnlyMemory<byte>>> _tileHeaders = [];
        private long _position = offset;
        private long _markers;
        private long _metadata;
        private byte[] _segment = [];
        private CodestreamCoding _mainCoding = new(0);
        private CodestreamPackedHeaders? _packedHeaders;
        private TileIndexEntry[] _tiles = [];

        // The tile-parts each tile announced, 0 while none did.
        private byte[] _announced = [];
        private int _tileParts;

        internal CodestreamIndex Read()
        {
            CodestreamHeader header = ReadMainHeader();
            TileCoding coding = _mainCoding.Resolve(null, Keep);
            _packedHeaders?.Join();
            _tiles = new TileIndexEntry[header.TilesWide * header.TilesHigh];
            for (int i = 0; i < _tiles.Length; i++)
                _tiles[i] = new TileIndexEntry(coding);
            _announced = new byte[_tiles.Length];

            bool truncated = false;
            try
            {
                truncated = ReadTileParts(header.Components.Count);
                if (_tileParts == 0)
                    throw CodestreamSegments.Malformed("codestream holds no tile-part");
            }
            catch (FileFormatException damage)
                when (_tileParts > 0 && damage is MalformedFileException or UnsupportedFormatException)
            {
                warnings.Add(new DecodeWarning(Jpeg2000Warnings.Damaged, damage.Message));
            }
            if (truncated)
                warnings.Add(
                    new DecodeWarning(
                        Jpeg2000Warnings.Truncated,
                        "The JPEG 2000 codestream ends before its last tile-part does; the picture lacks what is missing."
                    )
                );

            foreach (var (tile, headers) in _tileHeaders)
            {
                _tiles[tile].PackedHeaders = CodestreamPackedHeaders.Concatenate(headers);
                headers.Clear();
            }
            foreach (var (tile, segments) in _tileCodings)
                _tiles[tile].Coding = segments.Resolve(_mainCoding, Keep);
            return new CodestreamIndex(header, coding, _tiles, truncated) { LeastLevels = CheckCodings() };
        }

        // Holds the resolutions of the tiles that are there to their limit and returns the fewest levels among them.
        private int CheckCodings()
        {
            int least = int.MaxValue;
            long total = 0;
            long resolutions = 0;
            TileCoding? counted = null;
            foreach (TileIndexEntry tile in _tiles)
            {
                if (tile.Parts.Count == 0)
                    continue;
                if (!ReferenceEquals(tile.Coding, counted))
                {
                    counted = tile.Coding;
                    resolutions = 0;
                    foreach (ComponentCoding component in counted.Components)
                    {
                        least = Math.Min(least, component.Levels);
                        resolutions += component.Levels + 1;
                    }
                    resolutions += (resolutions + ResolutionsPerChanges) * counted.Changes.Count / ChangesPerLayout;
                }
                total += resolutions;
            }
            long most = Math.Max(limits.MaxPixels / PixelsPerResolution, MinResolutions);
            return total <= most
                ? least
                : throw new ImageLimitExceededException(
                    $"The JPEG 2000 codestream's tiles count as {total} resolutions with their progression changes; the limit is {most}."
                );
        }

        // Leaves _position at the first SOT.
        private CodestreamHeader ReadMainHeader()
        {
            Span<byte> marker = stackalloc byte[2];
            if (!TryRead(_position, marker) || U16(marker) != CodestreamMarkers.StartOfCodestream)
                throw CodestreamSegments.Malformed("codestream does not begin with a SOC marker");
            _position += 2;

            CodestreamHeader? header = null;
            while (true)
            {
                Check();
                if (!TryRead(_position, marker))
                    throw EndsInMainHeader();
                int code = U16(marker);
                if (code == CodestreamMarkers.StartOfTilePart)
                    break;
                if (!TryReadSegment(_position, _end, out Segment segment))
                    throw EndsInMainHeader();
                _position = segment.End;
                if (code == CodestreamMarkers.Size)
                {
                    if (header is not null)
                        throw CodestreamSegments.Malformed("main header holds two SIZ segments");
                    header = CodestreamSegments.ReadSize(Load(segment), limits);
                    _mainCoding = new CodestreamCoding(header.Components.Count);
                }
                else if (CodestreamCoding.Takes(code))
                {
                    if (header is null)
                        throw CodestreamSegments.Malformed("main header does not begin with a SIZ segment");
                    if (code is not (CodestreamMarkers.CodingDefault or CodestreamMarkers.QuantizationDefault))
                        Keep(CodestreamCoding.KeptBytes(segment.Length));
                    _mainCoding.Read(code, Load(segment));
                }
                else if (code == CodestreamMarkers.PackedHeadersMain)
                {
                    _packedHeaders ??= new CodestreamPackedHeaders();
                    var (index, data) = LoadPackedHeaders(segment);
                    _packedHeaders.Add(index, data);
                }
                else if (code == CodestreamMarkers.PackedHeadersTile)
                {
                    throw CodestreamSegments.Malformed("main header holds a PPT segment");
                }
            }
            if (header is null || !_mainCoding.HasDefaults || !_mainCoding.HasQuantization)
                throw CodestreamSegments.Malformed("main header lacks its SIZ, COD or QCD segment");
            return header;
        }

        // Returns whether the codestream ends too early.
        private bool ReadTileParts(int componentCount)
        {
            Span<byte> marker = stackalloc byte[2];
            while (true)
            {
                Check();
                if (!TryRead(_position, marker) || U16(marker) == CodestreamMarkers.EndOfCodestream)
                    return IsMissingTileParts();
                if (U16(marker) != CodestreamMarkers.StartOfTilePart)
                    throw CodestreamSegments.Malformed(
                        $"codestream holds 0x{U16(marker):X4} where a tile-part or its end was expected"
                    );
                if (!ReadTilePart(componentCount))
                    return true;
            }
        }

        // An end marker is not needed when everything is there.
        private bool IsMissingTileParts()
        {
            for (int i = 0; i < _tiles.Length; i++)
                if (_tiles[i].Parts.Count < Math.Max((int)_announced[i], 1))
                    return true;
            return false;
        }

        // Returns whether the whole tile-part is there; its header may be too short to keep the tile-part.
        private bool ReadTilePart(int componentCount)
        {
            Span<byte> start = stackalloc byte[TilePartHeaderBytes];
            if (!TryRead(_position, start))
                return false;
            int tile = U16(start[4..]);
            uint declared = BinaryPrimitives.ReadUInt32BigEndian(start[6..]);
            int part = start[10];
            if (U16(start[2..]) != 10)
                throw CodestreamSegments.Malformed("codestream holds a SOT segment of the wrong length");
            if (tile >= _tiles.Length)
                throw CodestreamSegments.Malformed($"codestream holds a tile-part of tile {tile} of {_tiles.Length}");
            TileIndexEntry entry = _tiles[tile];
            if (part != entry.Parts.Count)
                throw CodestreamSegments.Malformed(
                    $"codestream holds tile-part {part} of tile {tile} where part {entry.Parts.Count} was expected"
                );
            // 12 is a tile-part of nothing but its SOT, which OpenJPEG lets pass.
            if (declared is > 0 and < TilePartHeaderBytes + 2 and not TilePartHeaderBytes)
                throw CodestreamSegments.Malformed($"codestream holds a tile-part of {declared} bytes");

            bool whole = declared > 0 && declared <= _end - _position;
            long end = whole ? _position + declared : _end;
            long position = _position + TilePartHeaderBytes;
            if (declared != TilePartHeaderBytes && !ReadTilePartHeader(tile, componentCount, end, ref position))
                return whole
                    ? throw CodestreamSegments.Malformed($"codestream holds a tile-part of tile {tile} without a SOD marker")
                    : false;

            if (declared == 0 && FindEndMarker(position) is { } marker)
                (whole, end) = (true, marker);
            if (_packedHeaders is not null)
                AddTileHeaders(tile, [_packedHeaders.Next()]);
            // TNsot is only what the file announces: OpenJPEG mends one that is a tile-part short, and 0 says nothing.
            if (start[11] != 0)
                _announced[tile] = start[11];
            entry.Parts.Add(new TilePart(position, end - position));
            _tileParts++;
            _position = end;
            return whole;
        }

        // Where the packets of a last tile-part without a length end: at the last EOC after start, because other bytes may
        // follow it. Packets hold no byte over 0x8F behind an 0xFF.
        private long? FindEndMarker(long start)
        {
            Span<byte> window = stackalloc byte[EndWindowBytes];
            ReadOnlySpan<byte> marker = [0xFF, 0xD9];
            for (long end = _end; end - start >= marker.Length; end -= window.Length - 1)
            {
                cancellationToken.ThrowIfCancellationRequested();
                window = window[..(int)Math.Min(window.Length, end - start)];
                if (!TryRead(end - window.Length, window))
                    return null;
                int found = window.LastIndexOf(marker);
                if (found >= 0)
                    return end - window.Length + found;
            }
            return null;
        }

        private void AddTileHeaders(int tile, IEnumerable<ReadOnlyMemory<byte>> headers)
        {
            if (!_tileHeaders.TryGetValue(tile, out List<ReadOnlyMemory<byte>>? all))
                _tileHeaders.Add(tile, all = []);
            all.AddRange(headers);
        }

        // Reads the segments up to SOD and leaves position after it, at the packets. False when end comes first.
        private bool ReadTilePartHeader(int tile, int componentCount, long end, ref long position)
        {
            Span<byte> marker = stackalloc byte[2];
            SortedDictionary<int, ReadOnlyMemory<byte>>? packedHeaders = null;
            while (true)
            {
                Check();
                if (end - position < 2 || !TryRead(position, marker))
                    return false;
                int code = U16(marker);
                if (code == CodestreamMarkers.StartOfData)
                    break;
                if (!TryReadSegment(position, end, out Segment segment))
                    return false;
                position = segment.End;
                if (CodestreamCoding.Takes(code))
                {
                    if (!_tileCodings.TryGetValue(tile, out CodestreamCoding? coding))
                    {
                        Keep(CodestreamCoding.TileBytes);
                        _tileCodings.Add(tile, coding = new CodestreamCoding(componentCount));
                    }
                    Keep(CodestreamCoding.KeptBytes(segment.Length));
                    coding.Read(code, Load(segment));
                }
                else if (code == CodestreamMarkers.PackedHeadersTile)
                {
                    if (_packedHeaders is not null)
                        throw CodestreamSegments.Malformed("codestream holds both PPM and PPT segments");
                    var (index, data) = LoadPackedHeaders(segment);
                    packedHeaders ??= [];
                    if (!packedHeaders.TryAdd(index, data))
                        throw CodestreamSegments.Malformed($"codestream holds PPT segment {index} twice in a tile-part");
                }
                else if (code is CodestreamMarkers.Size or CodestreamMarkers.PackedHeadersMain)
                {
                    throw CodestreamSegments.Malformed("codestream holds a segment of the main header in a tile-part");
                }
            }
            position += 2;
            if (packedHeaders is not null)
                AddTileHeaders(tile, packedHeaders.Values);
            return true;
        }

        // Reads the head of the segment whose marker is at position and refuses what no header may hold. False when end
        // comes before the segment's.
        private bool TryReadSegment(long position, long end, out Segment segment)
        {
            Span<byte> head = stackalloc byte[4];
            segment = default;
            if (!TryRead(position, head[..2]))
                return false;
            int marker = U16(head);
            if (marker < 0xFF00 || CodestreamMarkers.Delimits(marker))
                throw CodestreamSegments.Malformed($"codestream holds 0x{marker:X4} where a marker segment was expected");
            if (
                marker
                is CodestreamMarkers.TransformData
                    or CodestreamMarkers.TransformCollection
                    or CodestreamMarkers.TransformOrder
                    or CodestreamMarkers.ComponentBitDepths
            )
                throw new UnsupportedFormatException(
                    "The JPEG 2000 codestream uses a component transform of Part 2, which is not supported."
                );
            if (CodestreamMarkers.StandsAlone(marker))
            {
                segment = new Segment(position + 2, 0);
                return true;
            }
            if (end - position < 4 || !TryRead(position, head))
                return false;
            int size = U16(head[2..]);
            if (size < 2)
                throw CodestreamSegments.Malformed($"codestream holds a marker segment of {size} bytes");
            segment = new Segment(position + 4, size - 2);
            return segment.End <= end;
        }

        // The segment's contents, valid until the next call.
        private ReadOnlySpan<byte> Load(Segment segment)
        {
            if (_segment.Length < segment.Length)
                _segment = AllocationHook.Allocate<byte>(segment.Length);
            Span<byte> data = _segment.AsSpan(0, segment.Length);
            if (!TryRead(segment.Start, data))
                throw CodestreamSegments.Malformed("codestream ends inside a marker segment");
            return data;
        }

        // The index (Zppm or Zppt) and the packet headers of a PPM or PPT segment.
        private (int Index, byte[] Data) LoadPackedHeaders(Segment segment)
        {
            if (segment.Length < 2)
                throw CodestreamSegments.Malformed("codestream holds an empty PPM or PPT segment");
            Keep(segment.Length + SegmentBytes);
            ReadOnlySpan<byte> data = Load(segment);
            return (data[0], data[1..].ToArray());
        }

        private void Keep(long bytes)
        {
            if (bytes > limits.MaxMetadataBytes - _metadata)
                throw new ImageLimitExceededException(
                    $"The JPEG 2000 codestream's headers need more than the limit of {limits.MaxMetadataBytes} bytes."
                );
            AllocationHook.Report(bytes);
            _metadata += bytes;
        }

        // False when the codestream ends before destination is full.
        private bool TryRead(long position, Span<byte> destination)
        {
            if (position < _start || destination.Length > _end - position)
                return false;
            for (int done = 0; done < destination.Length; )
            {
                int read = source.ReadAt(position + done, destination[done..]);
                if (read <= 0)
                    return false;
                done += read;
            }
            return true;
        }

        private void Check() => Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Marker, _markers++, cancellationToken);

        private static MalformedFileException EndsInMainHeader() =>
            CodestreamSegments.Malformed("codestream ends inside its main header");

        private static int U16(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16BigEndian(data);

        // The contents of a marker segment, after its length.
        private readonly record struct Segment(long Start, int Length)
        {
            internal long End => Start + Length;
        }
    }
}
