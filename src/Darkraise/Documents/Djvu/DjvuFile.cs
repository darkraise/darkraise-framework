using System.Buffers.Binary;
using System.Text;
using Darkraise.Documents.Djvu.Coding;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Djvu;

/// <summary>What a component of a document is.</summary>
internal enum DjvuComponentKind : byte
{
    Shared,
    Page,
    Thumbnails,
}

/// <summary>A component of a document: a page, or what pages share.</summary>
/// <param name="Name">What other components call it.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Start">Where it begins in the file; negative when it is a file of its own.</param>
internal sealed record DjvuComponent(string Name, DjvuComponentKind Kind, long Start);

/// <summary>A part of a component, whose data is read when it is asked for.</summary>
internal readonly record struct DjvuPart(string Name, IByteSource Source, long Start, int Length)
{
    internal byte[] Read() => Read(Length);

    /// <summary>Reads the beginning; less than asked for when the part is shorter.</summary>
    internal byte[] Read(int length)
    {
        byte[] data = new byte[Math.Min(length, Length)];
        return DjvuFile.ReadUpTo(Source, Start, data) == data.Length ? data : throw DjvuFile.Damaged("a part ends too early");
    }
}

/// <summary>The container of a DjVu document: forms with parts in them (DjVu 3 specification, sections 6 to 8).</summary>
internal sealed class DjvuFile : IDisposable
{
    private const int MaxParts = 1 << 17;
    private const int MaxIncluded = 1 << 10;
    private const int MaxNameBytes = 1 << 24;

    // How many components a page may be made of, one in another.
    private const int MaxDepth = 8;

    private readonly IByteSource _source;
    private readonly DjvuOptions _options;
    private readonly Dictionary<string, DjvuComponent> _byName = new(StringComparer.Ordinal);
    private readonly List<DjvuComponent> _pages = [];
    private readonly Dictionary<DjvuComponent, int> _places = new(ReferenceEqualityComparer.Instance);
    private readonly bool _isPageAlone;
    private bool _isClosed;

    internal DjvuFile(IByteSource source, DjvuOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        (_source, _options) = (source, options);
        Span<byte> start = stackalloc byte[16];
        int read = ReadUpTo(source, 0, start);
        // The mark in front of the first form is not a part of it.
        int form = start[..read].StartsWith("AT&T"u8) ? 4 : 0;
        if (read < form + 12 || !start[form..].StartsWith("FORM"u8))
            throw new UnsupportedFormatException("The file is not a DjVu document.");
        ReadOnlySpan<byte> kind = start.Slice(form + 8, 4);
        if (kind.SequenceEqual("DJVM"u8))
            ReadDirectory(form, cancellationToken);
        else if (KindOf(kind) == DjvuComponentKind.Page)
            _isPageAlone = true;
        if (_isPageAlone)
            _pages.Add(new DjvuComponent("", DjvuComponentKind.Page, form));
        if (_pages.Count == 0)
            throw Damaged("it has no pages");
        for (int i = 0; i < _pages.Count; i++)
            _places.Add(_pages[i], i);
    }

    internal List<DjvuComponent> Pages => _pages;

    /// <summary>The part with the contents; null when there are none.</summary>
    internal DjvuPart? Contents { get; private set; }

    internal DjvuOptions Options => _options;

    internal static MalformedFileException Damaged(string reason) => new($"The DjVu file is damaged: {reason}.");

    /// <summary>The component of a name; null when there is none.</summary>
    private DjvuComponent? Find(string name) => _byName.GetValueOrDefault(name);

    // A page of a document in several files that is opened alone has no list of the others.
    private DjvuComponent? FindIncluded(string name)
    {
        if (Find(name) is { } known)
            return known;
        if (!_isPageAlone || !IsPlain(name))
            return null;
        var component = new DjvuComponent(name, DjvuComponentKind.Shared, -1);
        _byName.Add(name, component);
        return component;
    }

    /// <summary>The place among the pages of the one a name stands for; null when there is none.</summary>
    internal int? FindPage(string name) =>
        Find(name) is { } component && _places.TryGetValue(component, out int place) ? place : null;

    /// <summary>Lists the parts of a component with those of the ones it includes, in the order they are meant to be read.</summary>
    internal List<DjvuPart> ReadParts(DjvuComponent component)
    {
        var parts = new List<DjvuPart>();
        // What two components include is there once.
        var read = new HashSet<DjvuComponent>(ReferenceEqualityComparer.Instance) { component };
        int count = 0;
        Read(component, 0);
        return parts;

        void Read(DjvuComponent one, int depth)
        {
            List<DjvuPart> own = ReadOwnParts(one);
            count += own.Count;
            if (count > MaxParts)
                throw TooManyParts();
            foreach (DjvuPart part in own)
            {
                if (part.Name != "INCL")
                {
                    parts.Add(part);
                }
                else if (FindIncluded(ReadName(part)) is not { } other)
                {
                    throw Damaged($"\"{ReadName(part)}\" is not there");
                }
                else
                {
                    if (!read.Add(other))
                        continue;
                    if (depth == MaxDepth || read.Count > MaxIncluded)
                        throw new ImageLimitExceededException("A page of the DjVu file is made of too many components.");
                    Read(other, depth + 1);
                }
            }
        }

        static string ReadName(DjvuPart part) => Encoding.UTF8.GetString(part.Read(1024)).Trim('\0', ' ', '\r', '\n', '\t');
    }

    public void Dispose()
    {
        _isClosed = true;
        _source.Dispose();
    }

    /// <summary>Reads until there is no more; gives how much there was.</summary>
    internal static int ReadUpTo(IByteSource source, long offset, Span<byte> destination)
    {
        int read = 0;
        while (read < destination.Length && source.ReadAt(offset + read, destination[read..]) is var count and > 0)
            read += count;
        return read;
    }

    private static DjvuComponentKind KindOf(ReadOnlySpan<byte> form) =>
        form.SequenceEqual("DJVU"u8) || form.SequenceEqual("BM44"u8) || form.SequenceEqual("PM44"u8) ? DjvuComponentKind.Page
        : form.SequenceEqual("THUM"u8) ? DjvuComponentKind.Thumbnails
        : DjvuComponentKind.Shared;

    private static ImageLimitExceededException TooManyParts() => new("A page of the DjVu file has too many parts.");

    /// <summary>Lists the parts of a component alone.</summary>
    internal List<DjvuPart> ReadOwnParts(DjvuComponent component)
    {
        ObjectDisposedException.ThrowIf(_isClosed, typeof(DjvuDocument));
        if (component.Start >= 0)
            return ReadForm(_source, component.Start);
        IByteSource file =
            _options.OpenFile?.Invoke(component.Name)
            ?? throw new UnsupportedFormatException(
                $"The DjVu document needs its file \"{component.Name}\", which is not there."
            );
        // Many pages would hold many files open.
        using (file)
        {
            if (file.Length > _options.MaxPartBytes)
                throw new ImageLimitExceededException($"The file \"{component.Name}\" of the DjVu document is too large.");
            byte[] data = new byte[file.Length];
            int length = ReadUpTo(file, 0, data);
            IByteSource copy = ByteSource.FromMemory(data.AsMemory(0, length));
            return ReadForm(copy, data.AsSpan(0, length).StartsWith("AT&T"u8) ? 4 : 0);
        }
    }

    // Stops where the form is cut off, so that what there is can be shown.
    private List<DjvuPart> ReadForm(IByteSource source, long start)
    {
        Span<byte> header = stackalloc byte[12];
        if (ReadUpTo(source, start, header) < 12 || !header.StartsWith("FORM"u8))
            throw Damaged("a page is not where it should be");
        long end = Math.Min(start + 8 + BinaryPrimitives.ReadUInt32BigEndian(header[4..]), source.Length);
        var parts = new List<DjvuPart>();
        int count = 0;
        for (long at = start + 12; at + 8 <= end; )
        {
            if (ReadUpTo(source, at, header[..8]) < 8)
                break;
            long length = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(header[4..]), end - at - 8);
            string name = Encoding.Latin1.GetString(header[..4]);
            // The pages of a document are forms in its form, whose parts are measured alone.
            if (name != "FORM")
            {
                if (length > _options.MaxPartBytes)
                    throw new ImageLimitExceededException($"A part of the DjVu file has {length} bytes.");
                parts.Add(new DjvuPart(name, source, at + 8, (int)length));
            }

            if (++count > MaxParts)
                throw TooManyParts();
            at += 8 + length + (length & 1);
        }

        return parts;
    }

    private void ReadDirectory(long form, CancellationToken cancellationToken)
    {
        List<DjvuPart> parts = ReadForm(_source, form);
        Contents = parts.Find(part => part.Name == "NAVM") is { Name: not null } contents ? contents : null;
        DjvuPart directory = parts.Find(part => part.Name == "DIRM");
        byte[] data = directory.Name is null ? [] : directory.Read();
        if (data.Length < 3)
            throw Damaged("it has no directory");
        bool isTogether = (data[0] & 0x80) != 0;
        int count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(1)),
            at = isTogether ? 3 + (count * 4) : 3;
        if (data.Length < at)
            throw Damaged("its directory ends too early");
        byte[] names = ReadNames(data.AsSpan(at), count, isTogether, cancellationToken);
        // Three bytes of size and one of flags for each come first.
        int next = count * 4;
        // One place for many pages would make a small file a long document.
        var starts = new HashSet<long>();
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long start = isTogether ? BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(3 + (i * 4))) : -1;
            byte flags = names.Length > 0 ? names[(count * 3) + i] : (byte)0;
            string name = NextText(names, ref next);
            string? other = (flags & 0x80) != 0 ? NextText(names, ref next) : null,
                title = (flags & 0x40) != 0 ? NextText(names, ref next) : null;
            DjvuComponentKind kind =
                names.Length == 0
                    ? KindAt(start)
                    : (flags & 0x3F) switch
                    {
                        1 => DjvuComponentKind.Page,
                        2 => DjvuComponentKind.Thumbnails,
                        _ => DjvuComponentKind.Shared,
                    };
            // A name is one of a file beside this one, and never leads elsewhere.
            if (!isTogether && !IsPlain(name))
                throw Damaged("a name in its directory is not one of a file");
            if (isTogether && kind == DjvuComponentKind.Page && !starts.Add(start))
                throw Damaged("two pages are at the same place");
            var component = new DjvuComponent(name, kind, start);
            if (kind == DjvuComponentKind.Page)
                _pages.Add(component);
            _byName.TryAdd(name, component);
            if (other is not null)
                _byName.TryAdd(other, component);
            if (title is not null)
                _byName.TryAdd(title, component);
        }
    }

    // Pages can be shown without the names, unless they are files of their own.
    private byte[] ReadNames(ReadOnlySpan<byte> data, int count, bool isTogether, CancellationToken cancellationToken)
    {
        try
        {
            byte[] names = BzzDecoder.Decode(
                data,
                Math.Min(MaxNameBytes, _options.MaxPartBytes),
                cancellationToken: cancellationToken
            );
            if (names.Length >= count * 4)
                return names;
        }
        catch (MalformedFileException) when (isTogether) { }

        return isTogether ? [] : throw Damaged("its directory ends too early");
    }

    private DjvuComponentKind KindAt(long start)
    {
        Span<byte> header = stackalloc byte[12];
        return ReadUpTo(_source, start, header) == 12 ? KindOf(header[8..]) : DjvuComponentKind.Shared;
    }

    private static string NextText(byte[] data, ref int at)
    {
        ReadOnlySpan<byte> rest = data.AsSpan(Math.Min(at, data.Length));
        int length = rest.IndexOf((byte)0);
        length = length < 0 ? rest.Length : length;
        at += length + 1;
        return Encoding.UTF8.GetString(rest[..length]);
    }

    private static bool IsPlain(string name) =>
        name is not ("" or "." or "..") && name.AsSpan().IndexOfAny("/\\:\0") < 0 && !IsDevice(name);

    // Windows opens a device by these names in any folder, whatever follows a point.
    private static bool IsDevice(string name)
    {
        ReadOnlySpan<char> stem = name.AsSpan();
        int point = stem.IndexOf('.');
        stem = (point < 0 ? stem : stem[..point]).TrimEnd(' ');
        if (stem.Length == 4 && (char.IsAsciiDigit(stem[3]) || stem[3] is '\u00b9' or '\u00b2' or '\u00b3'))
            return Is(stem[..3], "COM") || Is(stem[..3], "LPT");
        return Is(stem, "CON") || Is(stem, "PRN") || Is(stem, "AUX") || Is(stem, "NUL");

        static bool Is(ReadOnlySpan<char> name, string device) => name.Equals(device, StringComparison.OrdinalIgnoreCase);
    }
}
