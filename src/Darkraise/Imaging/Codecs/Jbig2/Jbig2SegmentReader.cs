using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Jbig2;

// Splits a file (T.88 Annex D) or a PDF's streams into segments. It reads headers only, and of the data what the length
// of a region of unknown length needs. Each segment is charged against the work before it is kept.
internal sealed class Jbig2SegmentReader
{
    private const uint UnknownLength = uint.MaxValue;

    // A segment number, flags, the short count without references, a one-byte page and the data length. Fewer bytes at the
    // end of a file or stream are no segment, but a line end or a zero some writers add, or what is left of a cut one.
    private const int ShortestHeader = 11;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly List<Jbig2Segment> _segments;
    private readonly Jbig2Work _work;

    // The page every segment is taken to belong to, or null where each names its own.
    private readonly uint? _page;
    private int _position;

    private Jbig2SegmentReader(ReadOnlyMemory<byte> data, List<Jbig2Segment> segments, Jbig2Work work, uint? page = null)
    {
        _data = data;
        _segments = segments;
        _work = work;
        _page = page;
    }

    public static ReadOnlySpan<byte> Signature => [0x97, 0x4A, 0x42, 0x32, 0x0D, 0x0A, 0x1A, 0x0A];

    private int Left => _data.Length - _position;

    // A file in the sequential (D.1) or the random access organisation (D.2). The page count in its header is not
    // compared with the pages: several encoders write 0.
    public static List<Jbig2Segment> ReadFile(ReadOnlyMemory<byte> file, Jbig2Work work)
    {
        if (!file.Span.StartsWith(Signature))
        {
            throw new MalformedFileException("The data does not start with the JBIG2 signature.");
        }

        var reader = new Jbig2SegmentReader(file, [], work) { _position = Signature.Length };
        const string header = "The JBIG2 file ends inside its header.";
        byte flags = reader.Take(1, header)[0];
        if ((flags & 2) == 0)
        {
            reader.Take(4, header);
        }

        if ((flags & 1) != 0)
        {
            reader.ReadSequential();
        }
        else
        {
            reader.ReadRandomAccess();
        }

        return reader._segments;
    }

    // The streams of a PDF image (D.3, ISO 32000-1 7.4.7): segments one after the other, without a file header. The page
    // each names is not looked at: the globals belong to no page and the others to the image's only one, which is how
    // PDFium, jbig2dec and poppler read them.
    public static List<Jbig2Segment> ReadEmbedded(ReadOnlyMemory<byte> globals, ReadOnlyMemory<byte> page, Jbig2Work work)
    {
        List<Jbig2Segment> segments = [];
        new Jbig2SegmentReader(globals, segments, work, page: 0).ReadStream();
        new Jbig2SegmentReader(page, segments, work, page: 1).ReadStream();
        return segments;
    }

    private void ReadSequential()
    {
        while (Left >= ShortestHeader)
        {
            (Jbig2Segment segment, uint length) = ReadHeader();
            ReadData(segment, length);
            if (segment.Type == Jbig2SegmentType.EndOfFile)
            {
                return;
            }
        }
    }

    // All headers, then all data. The end of file segment is the last header; without one the headers end where the data
    // they declare leaves no room for another. It is read where it stands even then, or the data of a cut file would
    // begin with it.
    private void ReadRandomAccess()
    {
        List<uint> lengths = [];
        long declared = 0;
        while (Left >= ShortestHeader && (Left - declared is < 0 or >= ShortestHeader || AtEndOfFile()))
        {
            (Jbig2Segment segment, uint length) = ReadHeader();
            lengths.Add(length);
            declared += length;
            if (segment.Type == Jbig2SegmentType.EndOfFile)
            {
                break;
            }
        }

        for (int i = 0; i < lengths.Count; i++)
        {
            ReadData(_segments[i], lengths[i]);
        }
    }

    // Whether the next bytes are the header of an end of file segment, which never has data.
    private bool AtEndOfFile()
    {
        ReadOnlySpan<byte> next = _data.Span.Slice(_position, ShortestHeader);
        return (Jbig2SegmentType)(next[4] & 0x3F) == Jbig2SegmentType.EndOfFile && next[^4..].IndexOfAnyExcept((byte)0) < 0;
    }

    // What follows an end of page is not read.
    private void ReadStream()
    {
        while (Left >= ShortestHeader)
        {
            (Jbig2Segment segment, uint length) = ReadHeader();
            ReadData(segment, length);
            if (segment.Type is Jbig2SegmentType.EndOfPage or Jbig2SegmentType.EndOfFile)
            {
                return;
            }
        }
    }

    // 7.2.
    private (Jbig2Segment Segment, uint Length) ReadHeader()
    {
        uint number = ReadUInt32();
        _work.Check(Jbig2Checkpoint.Segment, number);
        _work.Charge(Jbig2Work.SegmentUnits);
        byte flags = ReadByte();
        uint count = (uint)ReadByte() >> 5;
        if (count == 7)
        {
            // The long form: 29 bits of count in the four bytes from here, then a retention bit for each and one more.
            _position--;
            count = ReadUInt32() & 0x1FFF_FFFF;
            Take((count >> 3) + 1);
        }
        else if (count > 4)
        {
            throw new MalformedFileException($"JBIG2 segment {number} gives {count} as the form of its reference count.");
        }

        int start = _position;
        Take((long)count * Jbig2Segment.ReferenceSize(number));
        ReadOnlyMemory<byte> references = _data[start.._position];
        uint page = (flags & 0x40) != 0 ? ReadUInt32() : ReadByte();
        var segment = new Jbig2Segment
        {
            Index = _segments.Count,
            Number = number,
            Type = (Jbig2SegmentType)(flags & 0x3F),
            Page = _page ?? page,
            References = references,
        };
        uint length = ReadUInt32();
        _segments.Add(segment);
        return (segment, length);
    }

    private void ReadData(Jbig2Segment segment, uint length)
    {
        if (length == UnknownLength)
        {
            FindEnd(segment);
            return;
        }

        if (length > Left)
        {
            throw segment.Malformed($"declares {length} bytes of data and the file holds {Left} more");
        }

        segment.Data = _data.Slice(_position, (int)length);
        _position += (int)length;
    }

    // 7.2.7: the data of an immediate generic region of unknown length ends at 00 00 with MMR and at FF AC without,
    // which the coded data cannot hold but the adaptive pixels before it can; its row count follows.
    private void FindEnd(Jbig2Segment segment)
    {
        if (segment.Type is not (Jbig2SegmentType.ImmediateGeneric or Jbig2SegmentType.ImmediateLosslessGeneric))
        {
            throw segment.Malformed("gives no data length, which only an immediate generic region may do");
        }

        ReadOnlySpan<byte> rest = _data.Span[_position..];
        var fields = new Jbig2SegmentFields(segment, _data[_position..]);
        fields.Skip(Jbig2SegmentFields.RegionBytes);
        byte flags = fields.ReadByte();
        bool mmr = (flags & 1) != 0;
        if (!mmr)
        {
            fields.Skip(2 * Jbig2SegmentFields.AdaptivePixels(flags >> 1 & 3));
        }

        int coded = rest.Length - fields.Rest.Length;
        int end = rest[coded..].IndexOf(mmr ? [0x00, 0x00] : (ReadOnlySpan<byte>)[0xFF, 0xAC]);
        int length = coded + end + 2;
        if (end < 0 || rest.Length - length < 4)
        {
            throw segment.Malformed("gives no data length, and its data does not end");
        }

        segment.Data = _data.Slice(_position, length);
        segment.RowCount = BinaryPrimitives.ReadUInt32BigEndian(rest[length..]);
        _position += length + 4;
    }

    private byte ReadByte() => Take(1)[0];

    private uint ReadUInt32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));

    private ReadOnlySpan<byte> Take(long count, string failure = "The JBIG2 data ends inside a segment header.")
    {
        if (count > Left)
        {
            throw new MalformedFileException(failure);
        }

        _position += (int)count;
        return _data.Span.Slice(_position - (int)count, (int)count);
    }
}
