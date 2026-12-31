using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Security;
using Darkraise.Pdf.Signatures;

namespace Darkraise.Pdf.Writing;

/// <summary>
/// Writes the objects of a file one after the other, then where each of them is. It starts a file, or goes on with one that
/// is there.
/// </summary>
internal sealed class PdfFileWriter : IDisposable
{
    private const int MostPacked = 100;

    // Four numbers of at most 19 digits.
    private const int RangeLength = 84;

    // ISO 32000-1, annex C.
    private const int LargestNumber = 8_388_607;

    private readonly Stream _output;
    private readonly PdfFile? _source;
    private readonly bool _packs;
    private readonly bool _usesStream;
    private readonly bool _keepsGenerations = true;
    private readonly CompressionLevel _compression;
    private readonly SyntaxWriter _syntax = new();
    private readonly SortedDictionary<int, PdfEntry> _places = [];
    private readonly List<(int Number, int Start)> _packed = [];
    private readonly SyntaxWriter _pack = new();
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly PdfSecurity? _security;
    private readonly HashSet<int>? _taken;
    private readonly int _largest;
    private readonly int _encryption;
    private readonly PdfWork _work = new(long.MaxValue, "streams");
    private int _count;
    private long _position;

    // What a signature is made over but for its own bytes, which are known when the file is whole.
    private IncrementalHash? _signed;
    private MemoryStream? _held;
    private long _heldStart;
    private long _rangeAt;
    private long _messageAt;
    private int _messageBytes;

    /// <summary>Starts a new file.</summary>
    internal PdfFileWriter(
        Stream output,
        bool packs,
        CompressionLevel compression,
        PdfSecurity? security,
        HashAlgorithmName? signed
    )
    {
        if (signed is { } digest)
            _signed = IncrementalHash.CreateHash(digest);
        (_output, _packs, _usesStream, _compression, _security) = (output, packs, packs, compression, security);
        _count = 1;
        Start(security is not null ? "2.0" : "1.7");
    }

    /// <summary>
    /// Goes on with a file: its bytes come first as they are, or, when it is damaged, its objects as far as they were found.
    /// </summary>
    internal PdfFileWriter(
        Stream output,
        PdfFile source,
        CompressionLevel compression,
        HashAlgorithmName? signed,
        CancellationToken cancellationToken
    )
    {
        if (signed is { } digest)
            _signed = IncrementalHash.CreateHash(digest);
        (_output, _source, _compression, _security) = (output, source, compression, source.Security);
        // Other programs open no file with numbers past the limit; those objects are left out.
        int[] numbers = [.. source.Numbers.Where(IsUsable)];
        bool canAppend =
            !source.IsRepaired && source.LastSection > 0 && numbers.Length == source.Numbers.Count(number => number > 0);
        _usesStream = !canAppend || source.EndsInStream;
        _packs = _usesStream;
        _largest = numbers.LastOrDefault();
        int size = source.Trailer.GetInt32("Size");
        // A file that comes near the limit gets the numbers that it left out.
        if (_largest > LargestNumber / 2)
            _taken = [.. numbers];
        // The size may be any number, but no file has more objects than bytes.
        else
            _count =
                canAppend && size <= Math.Min(source.Source.Length, LargestNumber / 2) ? Math.Max(size - 1, _largest) : _largest;
        _count++;
        _work = new PdfWork(checked(source.Limits.MaxStructureBytes + (4 * source.Source.Length)), "streams");
        IsAppended = canAppend;
        _encryption = source.Trailer.GetWritten("Encrypt") is PdfReference encryption ? encryption.Number : 0;
        if (canAppend)
        {
            Copy(source.Source, source.Origin, cancellationToken);
            Write("\n"u8);
            return;
        }

        _keepsGenerations = false;
        Start(string.CompareOrdinal(source.HeaderVersion, "1.7") > 0 ? "2.0" : "1.7");
        foreach (int number in numbers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PdfObject value = source.Load(number);
            if (value is not PdfNull && !IsPlaces(value))
                Write(number, value, number == _encryption);
        }
    }

    private static readonly HashSet<string> PlaceKeys =
    [
        "Type",
        "Length",
        "Filter",
        "DecodeParms",
        "DL",
        "N",
        "First",
        "Extends",
        "Size",
        "Index",
        "Prev",
        "W",
        "Root",
        "Info",
        "ID",
        "Encrypt",
    ];

    // Whether an object only said where others were. In a damaged file one with other entries can be the catalog too, or a note.
    private static bool IsPlaces(PdfObject value) =>
        value is PdfStream { Dictionary: var dictionary }
        && dictionary.GetName("Type") is "XRef" or "ObjStm"
        && dictionary.Entries.Keys.All(PlaceKeys.Contains);

    /// <summary>
    /// Writes a signature that has its message when the file is finished, until when it and all that follows are held back.
    /// </summary>
    internal void WriteSignature(int number, PdfDictionary dictionary, int messageBytes)
    {
        WritePack();
        (_held, _heldStart, _messageBytes) = (new MemoryStream(), _position, messageBytes);
        _places[number] = new PdfEntry(PdfEntryKind.Plain, _position, 0);
        _syntax.Clear();
        _syntax.Integer(number).Raw("0 obj\n").Value(dictionary, _security?.ForStrings(number, 0), _keepsGenerations);
        // The entries that end the dictionary have places of a fixed size.
        ReadOnlySpan<byte> start = _syntax.Written.Span;
        Write(start[..start.LastIndexOf(">>"u8)]);
        Write("/ByteRange "u8);
        _rangeAt = _position;
        Write(new string(' ', RangeLength).Select(one => (byte)one).ToArray());
        Write("/Contents "u8);
        _messageAt = _position;
        byte[] message = new byte[(2 * messageBytes) + 2];
        message.AsSpan().Fill((byte)'0');
        (message[0], message[^1]) = ((byte)'<', (byte)'>');
        Write(message);
        Write(" >>\nendobj\n"u8);
    }

    private void Sign(Func<byte[], byte[]> sign)
    {
        byte[] held = _held!.ToArray();
        int message = (int)(_messageAt - _heldStart),
            after = message + (2 * _messageBytes) + 2;
        string range = string.Create(
            CultureInfo.InvariantCulture,
            $"[0 {_messageAt} {_heldStart + after} {_position - _heldStart - after}]"
        );
        System.Text.Encoding.ASCII.GetBytes(range, held.AsSpan((int)(_rangeAt - _heldStart)));
        _signed!.AppendData(held, 0, message);
        _signed.AppendData(held, after, held.Length - after);
        byte[] made = sign(_signed.GetHashAndReset());
        if (made.Length > _messageBytes)
            throw new InvalidOperationException(
                $"The signature takes {made.Length} bytes, and {_messageBytes} are kept for it. {nameof(PdfSigning.ReservedBytes)} keeps more."
            );
        System.Text.Encoding.ASCII.GetBytes(Convert.ToHexString(made), held.AsSpan(message + 1));
        _output.Write(held);
    }

    /// <summary>Whether the bytes of the source came first, so that only what changed has to be written.</summary>
    internal bool IsAppended { get; }

    internal bool IsEncrypted => _security is not null;

    /// <summary>Whether an object can have a number; those that cannot are left out of the file.</summary>
    internal static bool IsUsable(int number) => number is > 0 and <= LargestNumber;

    /// <summary>Takes a number for an object that is written later.</summary>
    internal PdfReference Reserve()
    {
        SkipTaken();
        var reference = new PdfReference(null, _count, 0);
        _count++;
        return reference;
    }

    internal PdfReference Add(PdfObject value)
    {
        PdfReference reference = Reserve();
        Write(reference.Number, value);
        return reference;
    }

    /// <summary>Adds what is not encrypted because it says how the rest is.</summary>
    internal PdfReference AddPlain(PdfObject value)
    {
        PdfReference reference = Reserve();
        Write(reference.Number, value, true);
        return reference;
    }

    internal PdfReference AddStream(PdfDictionary dictionary, ReadOnlyMemory<byte> data, bool isPacked = true)
    {
        PdfReference reference = Reserve();
        WriteStream(reference.Number, dictionary, data, isPacked);
        return reference;
    }

    /// <summary>Adds data that means something only when it is unpacked, as with a predictor.</summary>
    internal PdfReference AddFiltered(PdfDictionary dictionary, ReadOnlyMemory<byte> data)
    {
        PdfReference reference = Reserve();
        byte[] packed = Pack(data);
        dictionary = dictionary.With(("Filter", Values.Name("FlateDecode")));
        Write(reference.Number, new PdfStream(dictionary, ByteSource.FromMemory(packed), 0, packed.Length, null));
        return reference;
    }

    /// <summary>Writes a stream, packed when that makes it smaller.</summary>
    internal void WriteStream(int number, PdfDictionary dictionary, ReadOnlyMemory<byte> data, bool isPacked = true)
    {
        if (isPacked && _compression != CompressionLevel.NoCompression && Pack(data) is { } packed && packed.Length < data.Length)
        {
            data = packed;
            dictionary = dictionary.With(("Filter", Values.Name("FlateDecode")));
        }

        Write(number, new PdfStream(dictionary, ByteSource.FromMemory(data), 0, data.Length, null));
    }

    internal void Write(int number, PdfObject value) => Write(number, value, false);

    /// <summary>Writes where the objects are, and what a reader begins with.</summary>
    internal void Finish(PdfDictionary trailer, Func<byte[], byte[]>? sign = null)
    {
        WritePack();
        SkipTaken();
        long size = Math.Max(_count, _largest + 1) + (_usesStream ? 1 : 0);
        byte[] id = _hash.GetHashAndReset()[..16];
        PdfString first =
            _source?.Trailer.GetArray("ID")?[0] as PdfString
            // Older ciphers make the key with it.
            ?? new PdfString(_source?.Security is null ? id : [], true);
        trailer = trailer.With(
            ("Size", Values.Integer(size)),
            ("ID", Values.Array(first, new PdfString(id, true))),
            ("Prev", IsAppended ? Values.Integer(_source!.LastSection) : null)
        );
        long start = _position;
        if (_usesStream)
            WritePlacesStream(trailer);
        else
            WritePlacesTable(trailer);
        _syntax.Clear();
        _syntax.Raw("startxref\n").Integer(start).Raw("\n%%EOF\n");
        Write(_syntax.Written.Span);
        if (sign is not null)
            Sign(sign);
        _output.Flush();
    }

    public void Dispose()
    {
        _hash.Dispose();
        _signed?.Dispose();
        _held?.Dispose();
    }

    // To the next number that no object has, and that nothing means which was read so far.
    private void SkipTaken()
    {
        while (_taken?.Contains(_count) == true || _source?.IsMissed(_count) == true)
            _count++;
    }

    private void Start(string version)
    {
        // Bytes that show programs which copy it that the file is not text.
        Write(System.Text.Encoding.Latin1.GetBytes($"%PDF-{version}\n%\u00E2\u00E3\u00CF\u00D3\n"));
    }

    private void Write(int number, PdfObject value, bool isPlain)
    {
        if (number == _encryption && !isPlain)
            throw new MalformedFileException("An object of the PDF file that would change is also its encryption.");
        int generation = _keepsGenerations ? Math.Min(_source?.GetGeneration(number) ?? 0, ushort.MaxValue) : 0;
        if (_packs && !isPlain && generation == 0 && value is not PdfStream)
        {
            _packed.Add((number, _pack.Length));
            // The strings of an object stream are encrypted with it.
            _pack.Value(value, null, _keepsGenerations).Raw("\n");
            if (_packed.Count == MostPacked)
                WritePack();
            return;
        }

        _places[number] = new PdfEntry(PdfEntryKind.Plain, _position, generation);
        PdfCipher? cipher = isPlain ? null : _security?.ForStrings(number, generation);
        _syntax.Clear();
        _syntax.Integer(number).Integer(generation).Raw("obj\n");
        if (value is not PdfStream stream)
        {
            _syntax.Value(value, cipher, _keepsGenerations).Raw("\nendobj\n");
            Write(_syntax.Written.Span);
            return;
        }

        byte[] data = stream.ReadRaw(_work);
        if (_security?.ForStream(number, generation, stream.Dictionary) is { } own)
            data = own.Encrypt(data);
        _syntax.Value(stream.Dictionary.With(("Length", Values.Integer(data.Length))), cipher, _keepsGenerations);
        _syntax.Raw("\nstream\n");
        Write(_syntax.Written.Span);
        Write(data);
        Write("\nendstream\nendobj\n"u8);
    }

    // Puts the objects that wait into one stream.
    private void WritePack()
    {
        if (_packed.Count == 0)
            return;
        PdfReference pack = Reserve();
        var head = new SyntaxWriter();
        for (int i = 0; i < _packed.Count; i++)
        {
            head.Integer(_packed[i].Number).Integer(_packed[i].Start);
            _places[_packed[i].Number] = new PdfEntry(PdfEntryKind.Packed, pack.Number, i);
        }

        byte[] data = [.. head.Written.Span, .. _pack.Written.Span];
        PdfDictionary dictionary = Values.Dictionary(
            ("Type", Values.Name("ObjStm")),
            ("N", Values.Integer(_packed.Count)),
            ("First", Values.Integer(head.Length))
        );
        _packed.Clear();
        _pack.Clear();
        WriteStream(pack.Number, dictionary, data);
    }

    private void WritePlacesStream(PdfDictionary trailer)
    {
        const int KindBytes = 1,
            IndexBytes = 2;
        PdfReference own = Reserve();
        _places[own.Number] = new PdfEntry(PdfEntryKind.Plain, _position, 0);
        AddFreeList();
        int placeBytes = 1;
        for (long largest = _places.Values.Max(entry => entry.Place); largest > byte.MaxValue; largest >>= 8)
            placeBytes++;
        int width = KindBytes + placeBytes + IndexBytes;
        byte[] rows = new byte[width * _places.Count];
        Span<byte> place = stackalloc byte[sizeof(long)];
        int at = 0;
        foreach (PdfEntry entry in _places.Values)
        {
            rows[at] = entry.Kind switch
            {
                PdfEntryKind.Free => 0,
                PdfEntryKind.Plain => 1,
                _ => 2,
            };
            BinaryPrimitives.WriteInt64BigEndian(place, entry.Place);
            place[^placeBytes..].CopyTo(rows.AsSpan(at + KindBytes));
            BinaryPrimitives.WriteUInt16BigEndian(rows.AsSpan(at + KindBytes + placeBytes), (ushort)entry.Index);
            at += width;
        }

        PdfDictionary dictionary = trailer.With(
            ("Type", Values.Name("XRef")),
            ("W", Values.Numbers(KindBytes, placeBytes, IndexBytes)),
            ("Index", Values.Numbers(GetSections().SelectMany(section => (double[])[section.First, section.Count])))
        );
        ReadOnlyMemory<byte> data = rows;
        if (_compression != CompressionLevel.NoCompression)
        {
            data = Pack(data);
            dictionary = dictionary.With(("Filter", Values.Name("FlateDecode")));
        }

        // It is never encrypted: a reader needs it before it has a key.
        _syntax.Clear();
        _syntax.Integer(own.Number).Raw("0 obj\n").Value(dictionary.With(("Length", Values.Integer(data.Length))));
        _syntax.Raw("\nstream\n").Raw(data.Span).Raw("\nendstream\nendobj\n");
        Write(_syntax.Written.Span);
    }

    private void WritePlacesTable(PdfDictionary trailer)
    {
        const long LargestPlace = 9_999_999_999;
        if (_position > LargestPlace)
            throw new InvalidOperationException("The file is too large to be written without object streams.");
        AddFreeList();
        _syntax.Clear();
        _syntax.Raw("xref\n");
        PdfEntry[] entries = [.. _places.Values];
        int at = 0;
        foreach ((int first, int count) in GetSections())
        {
            _syntax.Raw($"{first} {count}\n");
            for (int i = 0; i < count; i++, at++)
                _syntax.Raw(
                    $"{entries[at].Place:D10} {entries[at].Index:D5} {(entries[at].Kind == PdfEntryKind.Free ? 'f' : 'n')} \n"
                );
        }

        _syntax.Raw("trailer\n").Value(trailer).Raw("\n");
        Write(_syntax.Written.Span);
    }

    // The objects that are not there, each with the number of the next. A stream need not name them.
    private void AddFreeList()
    {
        const int Never = 65535;
        if (_source is not null)
        {
            if (!IsAppended)
                _places[0] = new PdfEntry(PdfEntryKind.Free, 0, Never);
            return;
        }

        int next = 0;
        for (int number = _count - 1; number >= 0; number--)
        {
            if (number > 0 && _places.ContainsKey(number))
                continue;
            _places[number] = new PdfEntry(PdfEntryKind.Free, next, Never);
            next = number;
        }
    }

    // The runs of numbers that follow each other.
    private List<(int First, int Count)> GetSections()
    {
        var sections = new List<(int First, int Count)>();
        foreach (int number in _places.Keys)
        {
            if (sections.Count > 0 && sections[^1].First + sections[^1].Count == number)
                sections[^1] = (sections[^1].First, sections[^1].Count + 1);
            else
                sections.Add((number, 1));
        }

        return sections;
    }

    private byte[] Pack(ReadOnlyMemory<byte> data)
    {
        using var packed = new MemoryStream();
        using (var deflater = new ZLibStream(packed, _compression, leaveOpen: true))
            deflater.Write(data.Span);
        return packed.ToArray();
    }

    // Places count from the header, which other bytes may lie before; those are left out.
    private void Copy(IByteSource source, long from, CancellationToken cancellationToken)
    {
        byte[] block = new byte[1 << 16];
        for (int read; (read = source.ReadAt(from, block)) > 0; from += read)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(block.AsSpan(0, read));
        }
    }

    private void Write(ReadOnlySpan<byte> bytes)
    {
        if (_held is not null)
        {
            _held.Write(bytes);
        }
        else
        {
            _output.Write(bytes);
            _signed?.AppendData(bytes);
        }

        _hash.AppendData(bytes);
        _position += bytes.Length;
    }
}
