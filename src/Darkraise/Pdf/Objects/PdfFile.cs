using System.Collections.Concurrent;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Security;

namespace Darkraise.Pdf.Objects;

/// <summary>The objects of a PDF file, each read when it is first asked for, by any number of threads.</summary>
/// <remarks>
/// A file whose cross-references cannot be followed is searched for its objects. When they can be followed and one object is
/// not where they say, the file is searched for that one's sake, and the others stay.
/// </remarks>
internal sealed class PdfFile : IDisposable
{
    private const int HeaderWithin = 1024;
    private const int MaxReferences = 32;

    // Set while an object stream is unpacked: what its dictionary refers to may not be in another one, or in itself.
    [ThreadStatic]
    private static bool s_isUnpacking;

    // What stops the search that a reference may start, wherever it is followed.
    [ThreadStatic]
    private static CancellationToken s_stopping;

    private readonly IByteSource _source;
    private readonly long _origin;
    private readonly ConcurrentDictionary<int, PdfObject> _objects = new();
    private readonly ConcurrentDictionary<int, ObjectStream?> _objectStreams = new();
    private readonly ConcurrentDictionary<int, bool> _missed = new();
    private readonly SharedValue<CrossReferences> _searched = new();
    private CrossReferences _places = new();

    private PdfFile(IByteSource source, PdfLimits limits, long origin, string version)
    {
        _source = source;
        _origin = origin;
        Limits = limits;
        Fonts = new Fonts.FontCache(this);
        Colors = new Color.ColorSpaces(this);
        HeaderVersion = version;
        Structure = new PdfWork(checked(limits.MaxStructureBytes + (4 * source.Length)), "objects");
    }

    /// <summary>The token of what this thread is doing.</summary>
    internal static CancellationToken Stopping => s_stopping;

    internal PdfLimits Limits { get; }

    internal IByteSource Source => _source;

    /// <summary>Where the header is, from which every place counts.</summary>
    internal long Origin => _origin;

    /// <summary>Where the newest cross-references are; 0 when the file was searched for its objects.</summary>
    internal long LastSection => _places.Start;

    /// <summary>Whether the newest cross-references are a stream.</summary>
    internal bool EndsInStream => _places.IsStream;

    internal Fonts.FontCache Fonts { get; }

    internal Color.ColorSpaces Colors { get; }

    /// <summary>What the objects have cost so far.</summary>
    internal PdfWork Structure { get; }

    internal PdfSecurity? Security { get; private set; }

    internal PdfDictionary Trailer { get; private set; } = PdfDictionary.Empty;

    internal PdfDictionary Root => Trailer.GetDictionary("Root") ?? PdfDictionary.Empty;

    /// <summary>The version the first line names, such as 1.7.</summary>
    internal string HeaderVersion { get; }

    /// <summary>Whether the file was searched for its objects.</summary>
    internal bool IsRepaired { get; private set; }

    /// <summary>
    /// Whether the file does not say where its objects are, which is known when it is open. That it was searched for one of
    /// them turns out only when that one is read.
    /// </summary>
    internal bool IsRebuilt { get; private set; }

    /// <summary>The numbers of all objects that are not deleted.</summary>
    internal IEnumerable<int> Numbers =>
        _places.Entries.Where(entry => entry.Value.Kind != PdfEntryKind.Free).Select(entry => entry.Key).Order();

    internal static PdfFile Open(IByteSource source, string password, PdfLimits limits, CancellationToken cancellationToken)
    {
        byte[] start = new byte[Math.Min(source.Length, HeaderWithin + 8)];
        int origin = start.AsSpan(0, source.ReadAt(0, start)).IndexOf("%PDF"u8);
        if (origin < 0)
            throw new MalformedFileException("The file is no PDF file.");
        ReadOnlySpan<byte> version = start.AsSpan(origin + 4).TrimStart((byte)'-');
        int length = 0;
        while (length < Math.Min(version.Length, 3) && version[length] is (>= (byte)'0' and <= (byte)'9') or (byte)'.')
            length++;
        var file = new PdfFile(source, limits, origin, System.Text.Encoding.ASCII.GetString(version[..length]));
        file.Open(password, cancellationToken);
        return file;
    }

    public void Dispose() => _source.Dispose();

    /// <summary>Lets a token stop what this thread reads of any file, until the result is disposed.</summary>
    internal static Stop StopWith(CancellationToken cancellationToken)
    {
        var stop = new Stop(s_stopping);
        s_stopping = cancellationToken;
        return stop;
    }

    /// <summary>Goes back to the token there was before.</summary>
    internal readonly struct Stop(CancellationToken before) : IDisposable
    {
        public void Dispose() => s_stopping = before;
    }

    /// <summary>The file as it was when it ended earlier; null when it was none that ends there.</summary>
    internal PdfFile? OpenRevision(long length, CancellationToken cancellationToken)
    {
        var file = new PdfFile(new Beginning(_source, length), Limits, _origin, HeaderVersion);
        if (file.TryReadPlaces(cancellationToken) is not { } places)
            return null;
        file._places = places;
        file.Trailer = places.Trailer;
        file.Security = Security;
        file.Forget(file.Trailer.GetDictionary("Encrypt"));
        return file.HasPages() ? file : null;
    }

    /// <summary>An object by its number; <see cref="PdfNull"/> when it is missing, deleted or damaged.</summary>
    internal PdfObject Load(int number)
    {
        if (_objects.TryGetValue(number, out PdfObject? known))
            return known;
        PdfObject value = PdfNull.Instance;
        for (int i = 0, next = number; i < MaxReferences; i++)
        {
            value = Read(next);
            if (value is not PdfReference reference)
                break;
            next = reference.Number;
            value = PdfNull.Instance;
        }

        // While one is unpacked, null may only mean that this is not the time.
        return s_isUnpacking ? value : _objects.GetOrAdd(number, value);
    }

    internal bool Has(int number) => _places.Entries.TryGetValue(number, out PdfEntry entry) && entry.Kind != PdfEntryKind.Free;

    /// <summary>Whether something that was read so far refers to an object that is not there, which a new one must not become.</summary>
    internal bool IsMissed(int number) => _missed.ContainsKey(number);

    internal void NoteReference(int number)
    {
        if (!Has(number))
            _missed.TryAdd(number, true);
    }

    /// <summary>The generation of an object, which is 0 of most.</summary>
    internal int GetGeneration(int number) =>
        _places.Entries.TryGetValue(number, out PdfEntry entry) && entry.Kind == PdfEntryKind.Plain ? entry.Index : 0;

    /// <summary>An object stream by its number; null when there is none.</summary>
    internal ObjectStream? GetObjectStream(int number)
    {
        if (_objectStreams.TryGetValue(number, out ObjectStream? known))
            return known;
        if (s_isUnpacking)
            return null;
        ObjectStream? objects = null;
        s_isUnpacking = true;
        try
        {
            if (Find(number, mayUseObjectStreams: false) is PdfStream stream)
                objects = ObjectStream.Read(this, stream);
        }
        finally
        {
            s_isUnpacking = false;
        }

        return _objectStreams.GetOrAdd(number, objects);
    }

    /// <summary>The length a stream says it has, or -1.</summary>
    /// <param name="written">The length, or a reference to it.</param>
    /// <param name="mayUseObjectStreams">Not while an object stream is read, whose own length may be in it.</param>
    internal long GetLength(PdfObject? written, bool mayUseObjectStreams)
    {
        if (written is PdfReference reference)
            written = FindNumber(reference.Number, mayUseObjectStreams);
        return written is PdfNumber { Value: >= 0 } number ? number.ToInt64() : -1;
    }

    private void Open(string password, CancellationToken cancellationToken)
    {
        if (TryReadPlaces(cancellationToken) is { } places)
        {
            Use(places, password);
            if (HasPages())
                return;
        }

        Security = null;
        _objects.Clear();
        _objectStreams.Clear();
        IsRepaired = IsRebuilt = true;
        using var search = new ObjectSearch(_source, this, _origin);
        CrossReferences found = search.Find(cancellationToken);
        Use(found, password);
        search.AddPacked(found, cancellationToken);
        PdfDictionary? encryption = Security is null ? null : Trailer.GetDictionary("Encrypt");
        Trailer = found.Trailer;
        Forget(encryption);
        if (Root.GetDictionary("Pages") is null)
            throw new MalformedFileException("The PDF file has no pages.");
    }

    private CrossReferences? TryReadPlaces(CancellationToken cancellationToken)
    {
        try
        {
            return new CrossReferenceReader(_source, this, _origin).Read(cancellationToken);
        }
        catch (Exception error) when (error is MalformedFileException or UnsupportedFormatException)
        {
            return null;
        }
    }

    private void Use(CrossReferences places, string password)
    {
        _places = places;
        Trailer = places.Trailer;
        if (Trailer.GetWritten("Encrypt") is null or PdfNull)
            return;
        if (Trailer.GetDictionary("Encrypt") is not { } encryption)
        {
            // Without it nothing could be read, which a file with damaged places may still have elsewhere.
            if (IsRepaired)
                throw new MalformedFileException("The PDF file is encrypted, and says not how.");
            return;
        }

        byte[] id = Trailer.GetArray("ID")?[0] is PdfString first ? first.Bytes.ToArray() : [];
        Security = PdfSecurity.Open(encryption, id, password);
        Forget(encryption);
    }

    // It does not close the file.
    private sealed class Beginning(IByteSource source, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination) =>
            offset >= length ? 0 : source.ReadAt(offset, destination[..(int)Math.Min(destination.Length, length - offset)]);

        public void Dispose() { }
    }

    // Objects that were read before all was known are read again, but for the one that says how the others are encrypted:
    // its strings are the only ones that are not.
    private void Forget(PdfDictionary? encryption)
    {
        _objects.Clear();
        if (encryption is not null && Trailer.GetWritten("Encrypt") is PdfReference reference)
            _objects[reference.Number] = encryption;
    }

    private bool HasPages() =>
        (Trailer.GetWritten("Encrypt") is null or PdfNull || Security is not null) && Root.GetDictionary("Pages") is not null;

    private CrossReferences Search()
    {
        using var search = new ObjectSearch(_source, this, _origin);
        CrossReferences found = search.Find(s_stopping);
        IsRepaired = true;
        return found;
    }

    private PdfObject Read(int number)
    {
        if (!_places.Entries.TryGetValue(number, out PdfEntry entry) || entry.Kind == PdfEntryKind.Free)
            return PdfNull.Instance;
        if (entry.Kind == PdfEntryKind.Plain)
            return Find(number, mayUseObjectStreams: true) ?? PdfNull.Instance;
        try
        {
            return GetObjectStream((int)entry.Place)?.Load(entry.Index, number) ?? PdfNull.Instance;
        }
        catch (MalformedFileException)
        {
            return PdfNull.Instance;
        }
    }

    // An object at an offset, or where a search of the file finds it.
    private PdfObject? Find(int number, bool mayUseObjectStreams)
    {
        if (_places.Entries.TryGetValue(number, out PdfEntry entry) && entry.Kind == PdfEntryKind.Plain)
        {
            if (TryRead(entry, number, mayUseObjectStreams) is { } value)
                return value;
            if (!IsRebuilt && _searched.Get(Search, s_stopping).Entries.TryGetValue(number, out PdfEntry other) && other != entry)
                return TryRead(other, number, mayUseObjectStreams);
        }

        return null;
    }

    private PdfObject? TryRead(PdfEntry entry, int number, bool mayUseObjectStreams)
    {
        if (entry.Place > _source.Length - _origin)
            return null;
        using var reader = new PdfReader(_source, this) { Position = _origin + entry.Place };
        try
        {
            return reader.ReadIndirect(mayUseObjectStreams) is { } found && found.Number == number ? found.Value : null;
        }
        catch (MalformedFileException)
        {
            return null;
        }
    }

    // Reads no more than a number, so that no stream asks for its own length.
    private PdfNumber? FindNumber(int number, bool mayUseObjectStreams)
    {
        if (_objects.TryGetValue(number, out PdfObject? known))
            return known as PdfNumber;
        if (!_places.Entries.TryGetValue(number, out PdfEntry entry))
            return null;
        if (entry.Kind == PdfEntryKind.Packed)
            return mayUseObjectStreams ? GetObjectStream((int)entry.Place)?.Load(entry.Index, number) as PdfNumber : null;
        if (entry.Kind == PdfEntryKind.Free || entry.Place > _source.Length - _origin)
            return null;
        using var reader = new PdfReader(_source, this) { Position = _origin + entry.Place };
        long value = 0;
        bool isIt =
            reader.TryReadInteger(out long found)
            && found == number
            && reader.TryReadInteger(out _)
            && reader.Next() == PdfToken.Keyword
            && reader.IsKeyword("obj"u8)
            && reader.TryReadInteger(out value);
        return isIt ? PdfNumber.Create(value, true) : null;
    }
}
