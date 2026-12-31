using System.Buffers.Binary;
using Darkraise.Documents.Kindle.Ion;
using Darkraise.Documents.Kindle.Mobi;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

/// <summary>
/// The parts of a KFX file: values of Ion by their kind and name, and the bytes of pictures and fonts. After the description of
/// the format in kfx_converter (MIT; Drew Developer).
/// </summary>
internal sealed class KfxContainer
{
    private const int HeaderBytes = 18;
    private const int EntryBytes = 24;
    private const int PartHeaderBytes = 10;
    private const int MaxHeaderBytes = 1 << 16;
    private const int StartBytes = 2048;

    // The names of Ion itself have the first numbers.
    private const int IonNames = 9;

    private readonly IByteSource _source;
    private readonly long _maxResourceBytes;
    private readonly Dictionary<(int Kind, int Name), IonValue> _values = [];
    private readonly List<(int Kind, int Name)> _order = [];
    private readonly Dictionary<int, (long Start, long Length)> _files = [];
    private readonly List<string?> _names = [];
    private int _firstName;

    internal KfxContainer(IByteSource source, KindleOptions options, CancellationToken cancellationToken)
    {
        (_source, _maxResourceBytes) = (source, options.MaxResourceBytes);
        byte[] header = Read(0, HeaderBytes);
        long start = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(6));
        long infoLength = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(14));
        if (infoLength > MaxHeaderBytes)
            throw PalmDatabase.Damaged("what it tells about itself is too long");
        IonValue info = IonValue.ReadFirst(Read(BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(10)), infoLength));
        RefuseProtected(info);
        long left = options.MaxTextBytes;
        ReadNames(info, ref left);
        byte[] index = Read(info[IndexStart].Integer ?? 0, Spend(ref left, info[IndexLength].Integer ?? 0));
        // Parts that lie on each other would make much of a small file.
        long unread = source.Length;
        for (int at = 0; at + EntryBytes <= index.Length; at += EntryBytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> entry = index.AsSpan(at, EntryBytes);
            uint name = BinaryPrimitives.ReadUInt32LittleEndian(entry),
                kind = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
            ulong place = BinaryPrimitives.ReadUInt64LittleEndian(entry[8..]),
                length = BinaryPrimitives.ReadUInt64LittleEndian(entry[16..]);
            if (name > int.MaxValue || kind > int.MaxValue || place > int.MaxValue * 1024UL || length > int.MaxValue)
                throw PalmDatabase.Damaged("a part of it is nowhere");
            unread -= (long)length;
            if (unread < 0)
                throw PalmDatabase.Damaged("its parts are longer than the file");
            ReadPart((int)kind, (int)name, start + (long)place, (long)length, ref left);
        }

        PlaceNames();
    }

    /// <summary>The names of the files that are there.</summary>
    internal IEnumerable<int> Files => _files.Keys;

    /// <summary>Whether a file is a container. The names that begin other files may begin with the same letters.</summary>
    internal static bool IsContainer(ReadOnlySpan<byte> start) =>
        start.Length >= 6 && start.StartsWith("CONT"u8) && start[4] is 1 or 2 && start[5] == 0;

    /// <summary>Whether a file is a container that only a device with its key can open.</summary>
    internal static bool IsProtected(ReadOnlySpan<byte> start) => start.StartsWith(ProtectedMark);

    /// <summary>A part by its kind and name; no value when it is not there.</summary>
    internal IonValue Find(int kind, int name) => _values.GetValueOrDefault((kind, name));

    /// <summary>All parts of a kind, in the order of the file.</summary>
    internal IEnumerable<(int Name, IonValue Value)> All(int kind) =>
        _order.Where(one => one.Kind == kind).Select(one => (one.Name, _values[one]));

    /// <summary>The text of a name that the file gives itself; null for one that it does not.</summary>
    internal string? NameOf(int number) =>
        number >= _firstName && number - _firstName < _names.Count ? _names[number - _firstName] : null;

    /// <summary>The first bytes of a file.</summary>
    internal byte[] StartOf(int file) => Read(_files[file].Start, Math.Min(_files[file].Length, StartBytes));

    internal byte[] ReadFile(int file)
    {
        (long start, long length) = _files[file];
        return length <= _maxResourceBytes
            ? Read(start, length)
            : throw new ImageLimitExceededException($"A file of the book has more than {_maxResourceBytes} bytes.");
    }

    private static ReadOnlySpan<byte> ProtectedMark =>
        [0xEA, (byte)'D', (byte)'R', (byte)'M', (byte)'I', (byte)'O', (byte)'N', 0xEE];

    private static void RefuseProtected(IonValue header)
    {
        if (header[ChunkProtection].Integer is not (null or 0))
            throw KindleBook.Protected();
        if (header[ChunkPacking].Integer is not (null or 0))
            throw new UnsupportedFormatException("The book is packed in a way that is not known.");
    }

    private static long Spend(ref long left, long length)
    {
        if (length > left)
            throw new ImageLimitExceededException("The text of the book is longer than the limit.");
        left -= Math.Max(length, 0);
        return length;
    }

    private void ReadPart(int kind, int name, long start, long length, ref long left)
    {
        byte[] header = Read(start, Math.Min(length, PartHeaderBytes));
        if (header.Length < PartHeaderBytes || !header.AsSpan().StartsWith("ENTY"u8))
            throw PalmDatabase.Damaged("a part of it has no header");
        long headerLength = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(6));
        if (headerLength < PartHeaderBytes || headerLength > Math.Min(length, MaxHeaderBytes))
            throw PalmDatabase.Damaged("a part of it has no content");
        RefuseProtected(IonValue.ReadFirst(Read(start + PartHeaderBytes, headerLength - PartHeaderBytes)));
        (start, length) = (start + headerLength, length - headerLength);
        if (kind is RawMedia or RawFont)
        {
            _files.TryAdd(name, (start, length));
            return;
        }

        if (_values.TryAdd((kind, name), IonValue.ReadFirst(Read(start, Spend(ref left, length)))))
            _order.Add((kind, name));
    }

    private void ReadNames(IonValue info, ref long left)
    {
        long length = info[SymbolsLength].Integer ?? 0;
        if (length == 0)
            return;
        IonValue table = IonValue.ReadFirst(Read(info[SymbolsStart].Integer ?? 0, Spend(ref left, length)));
        _firstName = 1;
        foreach (IonValue import in table[Imports].Items)
            _firstName = (int)Math.Clamp(_firstName + (import[MaxId].Integer ?? 0), 1, int.MaxValue / 2);
        _names.AddRange(table[Symbols].Items.Select(name => name.Text));
    }

    // Ion counts the names of a table that is taken over from behind its own ones on. Writers of KFX count them in, or do not:
    // the names of the files, which the book tells as text too, show which it is.
    private void PlaceNames()
    {
        HashSet<string> places =
        [
            .. All(ExternalResource).Concat(All(Font)).Select(one => one.Value[Location].Text).OfType<string>(),
        ];
        int first = _firstName,
            asWritten = _files.Keys.Count(IsNamed);
        _firstName = first + IonNames;
        if (_files.Keys.Count(IsNamed) <= asWritten)
            _firstName = first;

        bool IsNamed(int file) => NameOf(file) is { } name && places.Contains(name);
    }

    private byte[] Read(long start, long length)
    {
        if (start < 0 || length < 0 || length > int.MaxValue || start > _source.Length - length)
            throw PalmDatabase.Damaged("it is not whole");
        byte[] bytes = new byte[length];
        return _source.ReadAt(start, bytes) == length ? bytes : throw PalmDatabase.Damaged("it is not whole");
    }
}
