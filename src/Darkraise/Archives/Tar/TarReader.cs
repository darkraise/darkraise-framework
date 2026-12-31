using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Archives.Compression;
using Darkraise.Archives.Reading;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.Tar;

/// <summary>Reads tar archives: the old form, ustar, pax, and what GNU tar adds, files with holes included.</summary>
internal sealed class TarReader : ArchiveReader
{
    private const int Block = 512;
    private const int MaxExtent = 1 << 20;

    private static readonly HashSet<string> s_paxNames =
    [
        "path",
        "linkpath",
        "size",
        "mtime",
        "GNU.sparse.name",
        "GNU.sparse.major",
        "GNU.sparse.realsize",
        "GNU.sparse.size",
        "GNU.sparse.map",
    ];

    private readonly IByteSource _source;
    private readonly ArchiveOptions _options;
    private readonly List<TarFile> _files = [];
    private readonly Dictionary<string, string> _global = new(StringComparer.Ordinal);
    private Dictionary<string, string> _local = new(StringComparer.Ordinal);
    private List<Extent> _paxExtents = [];
    private long _headerBytes;
    private bool _isPax;

    internal TarReader(IByteSource source, ArchiveOptions options, CancellationToken cancellationToken)
    {
        _source = source;
        _options = options;
        Entries = [.. ReadEntries(cancellationToken)];
    }

    internal override ArchiveFormat Format => ArchiveFormat.Tar;

    internal static bool IsTar(ReadOnlySpan<byte> start) =>
        start.Length == Block && (IsHeader(start) || !start.ContainsAnyExcept((byte)0));

    internal override OpenedEntry Open(ArchiveEntry entry, CancellationToken cancellationToken)
    {
        TarFile file = _files[entry.Index];
        var stored = new SourceStream(_source, file.At, file.Size);
        return new OpenedEntry(
            file.Extents is null ? stored : new HoleStream(stored, file.Extents, file.Length),
            file.Length,
            null
        );
    }

    private static bool IsHeader(ReadOnlySpan<byte> header)
    {
        // Some old programs added the bytes as signed ones.
        int unsigned = 8 * ' ',
            signed = unsigned;
        for (int i = 0; i < Block; i++)
        {
            if (i is >= 148 and < 156)
                continue;
            unsigned += header[i];
            signed += (sbyte)header[i];
        }

        long sum = Number(header.Slice(148, 8));
        return sum > 0 && (sum == unsigned || sum == signed);
    }

    private static MalformedFileException Damaged() => new("A header of the tar archive is damaged.");

    private List<ArchiveEntry> ReadEntries(CancellationToken cancellationToken)
    {
        var entries = new List<ArchiveEntry>();
        byte[] header = new byte[Block];
        string? longName = null,
            longLink = null;
        long at = 0;
        while (at <= _source.Length - Block && _source.ReadAt(at, header) == Block)
        {
            cancellationToken.ThrowIfCancellationRequested();
            at += Block;
            if (!header.AsSpan().ContainsAnyExcept((byte)0))
                break;
            if (!IsHeader(header))
                throw Damaged();
            char type = (char)header[156];
            long size = Number(header.AsSpan(124, 12));
            if (type is 'x' or 'X' or 'g' or 'L' or 'K')
            {
                byte[] text = ReadText(at, size);
                at += Padded(size);
                switch (type)
                {
                    case 'L':
                        longName = Text(text);
                        break;
                    case 'K':
                        longLink = Text(text);
                        break;
                    case 'x':
                    case 'X':
                        _local = new(StringComparer.Ordinal);
                        _paxExtents = [];
                        _isPax = true;
                        ReadPax(text, _local);
                        break;
                    default:
                        ReadPax(text, _global);
                        break;
                }

                continue;
            }

            if (entries.Count == _options.MaxEntries)
                throw new ImageLimitExceededException($"The archive has more than {_options.MaxEntries} entries.");
            if (Pax("size") is { } declared && !TryNumber(declared, out size))
                throw Damaged();
            // Links and folders may name a size that is not there; only pax may keep the content of a hard link.
            long stored = type is '2' or '3' or '4' or '5' or '6' || (type == '1' && !HasContent(at)) ? 0 : size;
            if (stored < 0)
                throw Damaged();
            string path = Pax("GNU.sparse.name") ?? Pax("path") ?? longName ?? NameOf(header);
            TarFile file = ReadContent(header, type, ref at, stored);
            if (type is not ('V' or 'M' or 'N' or 'A'))
            {
                _files.Add(file);
                entries.Add(EntryOf(entries.Count, path, type, header, file, Pax("linkpath") ?? longLink));
            }

            longName = longLink = null;
            _local = new(StringComparer.Ordinal);
            _paxExtents = [];
            _isPax = false;
        }

        return entries;
    }

    private bool HasContent(long at)
    {
        byte[] next = new byte[Block];
        return _isPax || (_source.ReadAt(at, next) == Block && next.AsSpan().ContainsAnyExcept((byte)0) && !IsHeader(next));
    }

    private ArchiveEntry EntryOf(int index, string path, char type, byte[] header, TarFile file, string? link)
    {
        DateTimeOffset? time = null;
        if (
            Pax("mtime") is { } text
            && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal seconds)
        )
        {
            decimal whole = Math.Floor(seconds);
            if (Math.Abs(whole) < 1_000_000_000_000)
                time = ArchiveTime.FromUnix((long)whole, (int)((seconds - whole) * 1_000_000_000));
        }

        bool isLink = type is '1' or '2';
        return new ArchiveEntry(index, path)
        {
            Kind =
                type is '5' or 'D' || (type is '0' or '\0' && path.EndsWith('/')) ? ArchiveEntryKind.Folder
                : isLink ? ArchiveEntryKind.Link
                : type is '3' or '4' or '6' ? ArchiveEntryKind.Other
                : ArchiveEntryKind.File,
            Length = file.Length,
            Modified = time ?? ArchiveTime.FromUnix(Number(header.AsSpan(136, 12))),
            LinkTarget = isLink ? link ?? Text(header.AsSpan(157, 100)) : null,
        };
    }

    private TarFile ReadContent(byte[] header, char type, ref long at, long size)
    {
        long start = at;
        List<Extent>? extents = null;
        long length = size;
        if (type == 'S')
        {
            length = Number(header.AsSpan(483, 12));
            extents = ReadOldExtents(header, ref start);
        }
        else if (Pax("GNU.sparse.major") == "1")
        {
            if (!TryNumber(Pax("GNU.sparse.realsize"), out length))
                throw Damaged();
            extents = ReadExtentsInContent(ref start, at + size);
        }
        else if (Pax("GNU.sparse.map") is { } map)
        {
            if (!TryNumber(Pax("GNU.sparse.size"), out length))
                throw Damaged();
            extents = ReadMap(map);
        }
        else if (_paxExtents.Count > 0)
        {
            if (!TryNumber(Pax("GNU.sparse.size"), out length))
                throw Damaged();
            extents = _paxExtents;
        }

        long end = type == 'S' ? start + size : at + size;
        if (length < 0 || end < 0 || end > long.MaxValue - Block)
            throw Damaged();
        at = Padded(end);
        if (extents is not null)
            Check(extents, end - start, length);
        return new TarFile(start, end - start, length, extents);
    }

    private static void Check(List<Extent> extents, long stored, long length)
    {
        long at = 0,
            sum = 0;
        foreach (Extent extent in extents)
        {
            if (extent.Offset < at || extent.Length < 0 || extent.Length > length || extent.Offset > length - extent.Length)
                throw Damaged();
            at = extent.Offset + extent.Length;
            sum += extent.Length;
        }

        if (sum > stored)
            throw Damaged();
    }

    private List<Extent> ReadOldExtents(byte[] header, ref long at)
    {
        var extents = new List<Extent>();
        Add(header.AsSpan(386), 4);
        bool goesOn = header[482] != 0;
        byte[] more = new byte[Block];
        while (goesOn)
        {
            if (_source.ReadAt(at, more) != Block || extents.Count > MaxExtent)
                throw Damaged();
            at += Block;
            Account(Block);
            Add(more, 21);
            goesOn = more[504] != 0;
        }

        return extents;

        void Add(ReadOnlySpan<byte> table, int count)
        {
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> entry = table.Slice(i * 24, 24);
                if (entry[0] != 0)
                    extents.Add(new Extent(Number(entry[..12]), Number(entry[12..])));
            }
        }
    }

    // The table stands before the content, as decimal numbers in lines.
    private List<Extent> ReadExtentsInContent(ref long at, long end)
    {
        var numbers = new List<long>();
        byte[] block = new byte[Block];
        long value = 0,
            count = -1;
        int digits = 0;
        bool isComment = false;
        while (count < 0 || numbers.Count < count * 2)
        {
            if (at > end - Block || _source.ReadAt(at, block) != Block)
                throw Damaged();
            at += Block;
            Account(Block);
            foreach (byte letter in block)
            {
                if (isComment || (letter == '#' && digits == 0))
                {
                    isComment = letter != '\n';
                    continue;
                }

                if (letter is >= (byte)'0' and <= (byte)'9' && ++digits < 19)
                {
                    value = (value * 10) + letter - '0';
                    continue;
                }

                if (letter != '\n' || digits == 0)
                    throw Damaged();
                if (count < 0)
                    count = value <= MaxExtent ? value : throw Damaged();
                else
                    numbers.Add(value);
                value = digits = 0;
                if (numbers.Count == count * 2)
                    break;
            }
        }

        return [.. numbers.Chunk(2).Select(pair => new Extent(pair[0], pair[1]))];
    }

    private static List<Extent> ReadMap(string map)
    {
        var extents = new List<Extent>();
        long? offset = null;
        foreach (Range part in map.AsSpan().Split(','))
        {
            if (!TryNumber(map.AsSpan(part), out long number) || extents.Count == MaxExtent)
                throw Damaged();
            if (offset is { } start)
                extents.Add(new Extent(start, number));
            offset = offset is null ? number : null;
        }

        return extents;
    }

    // What a global header says of one file only cannot be meant for all of them.
    private string? Pax(string name) =>
        _local.GetValueOrDefault(name) ?? (name == "mtime" ? _global.GetValueOrDefault(name) : null);

    private void ReadPax(ReadOnlySpan<byte> text, Dictionary<string, string> into)
    {
        long offset = 0;
        while (!text.IsEmpty && text[0] != 0)
        {
            int space = text.IndexOf((byte)' ');
            if (space < 1 || !TryNumber(Encoding.ASCII.GetString(text[..Math.Min(space, 20)]), out long length))
                throw Damaged();
            if (length <= space + 1 || length > text.Length)
                throw Damaged();
            ReadOnlySpan<byte> line = text[(space + 1)..(int)length];
            text = text[(int)length..];
            int equals = line.IndexOf((byte)'=');
            if (equals < 1)
                throw Damaged();
            string name = equals > 32 ? "" : Encoding.UTF8.GetString(line[..equals]);
            if (!s_paxNames.Contains(name) && name is not ("GNU.sparse.offset" or "GNU.sparse.numbytes"))
                continue;
            ReadOnlySpan<byte> bytes = line[(equals + 1)..];
            if (bytes is [.., (byte)'\n'])
                bytes = bytes[..^1];
            string value = ArchiveNames.Decode(bytes, isUtf8: false, _options);
            // The oldest form of files with holes repeats these two.
            if (name == "GNU.sparse.offset")
                TryNumber(value, out offset);
            else if (name == "GNU.sparse.numbytes" && TryNumber(value, out long count) && _paxExtents.Count < MaxExtent)
                _paxExtents.Add(new Extent(offset, count));
            else if (value.Length == 0)
                into.Remove(name);
            else
                into[name] = value;
        }
    }

    private byte[] ReadText(long at, long size)
    {
        Account(Math.Max(size, 0));
        if (size < 0 || size > _source.Length - at)
            throw Damaged();
        byte[] text = new byte[size];
        return _source.ReadAt(at, text) == size ? text : throw Damaged();
    }

    private void Account(long size)
    {
        _headerBytes += size;
        if (_headerBytes > _options.MaxHeaderBytes)
            throw ArchiveFile.TooManyHeaders(_options);
    }

    private string NameOf(byte[] header)
    {
        string name = Text(header.AsSpan(0, 100));
        // GNU tar keeps other things where ustar has the start of a long path.
        bool isUstar = header.AsSpan(257, 6).SequenceEqual("ustar\0"u8);
        string start = isUstar ? Text(header.AsSpan(345, 155)) : "";
        return start.Length == 0 ? name : $"{start}/{name}";
    }

    private string Text(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        return ArchiveNames.Decode(end < 0 ? field : field[..end], isUtf8: false, _options);
    }

    private static long Padded(long size) => (size + Block - 1) & ~(Block - 1L);

    private static bool TryNumber(ReadOnlySpan<char> text, out long value) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    /// <summary>A number in octal digits, or in binary when its first bit is set.</summary>
    private static long Number(ReadOnlySpan<byte> field)
    {
        if ((field[0] & 0x80) != 0)
        {
            long value = field[0] == 0xFF ? -1 : field[0] & 0x3F;
            foreach (byte part in field[1..])
            {
                if (value is > (long.MaxValue >> 8) or < (long.MinValue >> 8))
                    throw Damaged();
                value = (value << 8) | part;
            }

            return value;
        }

        long number = 0;
        foreach (byte digit in field.TrimStart(" \0"u8))
        {
            if (digit is < (byte)'0' or > (byte)'7')
                break;
            number = (number << 3) | (long)(digit - '0');
        }

        return number;
    }

    private readonly record struct Extent(long Offset, long Length);

    private sealed record TarFile(long At, long Size, long Length, List<Extent>? Extents);

    /// <summary>A file whose holes are not stored.</summary>
    private sealed class HoleStream(Stream input, List<Extent> extents, long length) : DecodingStream
    {
        private int _next;
        private long _position;

        public override int Read(Span<byte> buffer)
        {
            while (_next < extents.Count && _position >= extents[_next].Offset + extents[_next].Length)
                _next++;
            bool isHole = _next == extents.Count || _position < extents[_next].Offset;
            long end =
                _next == extents.Count ? length
                : isHole ? extents[_next].Offset
                : extents[_next].Offset + extents[_next].Length;
            int count = (int)Math.Min(buffer.Length, end - _position);
            if (count <= 0)
                return 0;
            if (isHole)
                buffer[..count].Clear();
            else
                count = input.Read(buffer[..count]);
            _position += count;
            return count;
        }
    }
}
