using System.Buffers;
using Darkraise.IO;

namespace Darkraise.Pdf.Objects;

/// <summary>Finds the objects of a file whose cross-references are damaged by looking for each <c>obj</c>.</summary>
internal sealed class ObjectSearch(IByteSource source, PdfFile file, long origin) : IDisposable
{
    private const int WindowSize = 65_536;

    // The longest text before "obj" that is looked at: two numbers of ten digits and the blanks between them.
    private const int Before = 32;

    private readonly byte[] _window = ArrayPool<byte>.Shared.Rent(WindowSize);
    private readonly List<int> _containers = [];
    private PdfReference? _catalog;
    private long _windowStart;
    private int _windowLength;

    public void Dispose() => ArrayPool<byte>.Shared.Return(_window);

    /// <summary>
    /// The objects at offsets, the last of each number, and a trailer put together from what is there. The objects inside
    /// object streams follow with <see cref="AddPacked"/>, once the file can be decrypted.
    /// </summary>
    internal CrossReferences Find(CancellationToken cancellationToken)
    {
        var found = new CrossReferences();
        var trailers = new Stack<PdfDictionary>();
        using var reader = new PdfReader(source, file);
        for (long at = 0; FindWord(at, cancellationToken) is { } word; )
        {
            at = word.End;
            reader.Position = word.End;
            if (word.IsTrailer)
            {
                if (reader.ReadObject(null) is PdfDictionary trailer)
                    trailers.Push(trailer);
                continue;
            }

            if (GetNumbers(word.End - 3) is not { } head)
                continue;
            PdfObject value;
            try
            {
                value = reader.ReadBody(head.Number, head.Generation, mayUseObjectStreams: false).Value;
            }
            catch (Imaging.MalformedFileException)
            {
                continue;
            }

            found.Set(head.Number, new PdfEntry(PdfEntryKind.Plain, head.Start - origin, head.Generation));
            PdfDictionary? dictionary = (value as PdfStream)?.Dictionary ?? value as PdfDictionary;
            string? type = (dictionary?.GetWritten("Type") as PdfName)?.Value;
            if (type == "Catalog")
                _catalog = new PdfReference(file, head.Number, head.Generation);
            if (value is not PdfStream)
                continue;
            // What is in a stream is no object of the file.
            at = Math.Max(reader.Position, at);
            _containers.Remove(head.Number);
            if (type == "ObjStm")
                _containers.Add(head.Number);
            else if (type == "XRef")
                trailers.Push(dictionary!);
        }

        foreach (PdfDictionary trailer in trailers)
            found.AddOlder(trailer);
        if (_catalog is not null)
            found.AddOlder(new PdfDictionary(new Dictionary<string, PdfObject> { ["Root"] = _catalog }));
        return found;
    }

    /// <summary>Adds the objects inside object streams; those that are at an offset too stay there.</summary>
    internal void AddPacked(CrossReferences found, CancellationToken cancellationToken)
    {
        // Later streams hold newer objects.
        foreach (int container in Enumerable.Reverse(_containers))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.GetObjectStream(container) is not { } objects)
                continue;
            for (int i = 0; i < objects.Numbers.Count; i++)
            {
                if (!found.Entries.ContainsKey(objects.Numbers[i]))
                    found.Set(objects.Numbers[i], new PdfEntry(PdfEntryKind.Packed, container, i));
            }
        }

        if (found.Trailer["Root"] is PdfDictionary root && (_catalog is null || root["Pages"] is PdfDictionary))
            return;
        if (_catalog is not null)
        {
            SetRoot(found, _catalog);
            return;
        }

        foreach (int number in found.Entries.Where(entry => entry.Value.Kind == PdfEntryKind.Packed).Select(entry => entry.Key))
        {
            if (file.Load(number) is PdfDictionary dictionary && dictionary.GetName("Type") == "Catalog")
            {
                SetRoot(found, new PdfReference(file, number, 0));
                return;
            }
        }
    }

    private static void SetRoot(CrossReferences found, PdfReference root) =>
        found.SetTrailer(new PdfDictionary(new Dictionary<string, PdfObject>(found.Trailer.Entries) { ["Root"] = root }));

    // The next "obj" or "trailer" that is a word, or ends one that begins with digits.
    private (long End, bool IsTrailer)? FindWord(long from, CancellationToken cancellationToken)
    {
        while (Fill(from) is { Length: > 0 } window)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int obj = window.IndexOf("obj"u8),
                trailer = window[..(obj < 0 ? window.Length : obj)].IndexOf("trailer"u8);
            if (obj < 0 && trailer < 0)
            {
                if (_windowStart + _windowLength >= source.Length)
                    return null;
                from += Math.Max(window.Length - 6, 1);
                continue;
            }

            int start = trailer >= 0 ? trailer : obj,
                length = trailer >= 0 ? 7 : 3;
            if (start + length == window.Length && _windowStart + _windowLength < source.Length && start > 0)
            {
                from += start;
                continue;
            }

            from += start + length;
            bool isWord = start + length >= window.Length || !PdfReader.IsRegular(window[start + length]);
            if (isWord && (start == 0 || window[start - 1] != 'd'))
                return (from, trailer >= 0);
        }

        return null;
    }

    // The two numbers that end at an offset.
    private (int Number, int Generation, long Start)? GetNumbers(long end)
    {
        long start = Math.Max(end - Before, 0);
        ReadOnlySpan<byte> before = Fill(start)[..(int)(end - start)];
        if (TakeNumber(ref before) is not { } generation || TakeNumber(ref before) is not (> 0 and var number))
            return null;
        return (number, generation, start + before.Length);

        static int? TakeNumber(ref ReadOnlySpan<byte> text)
        {
            while (text.Length > 0 && PdfReader.IsBlank(text[^1]))
                text = text[..^1];
            int first = text.Length;
            while (first > 0 && text[first - 1] is >= (byte)'0' and <= (byte)'9')
                first--;
            bool isNumber = int.TryParse(text[first..], System.Globalization.CultureInfo.InvariantCulture, out int value);
            text = text[..first];
            return isNumber ? value : null;
        }
    }

    private ReadOnlySpan<byte> Fill(long from)
    {
        const int Ahead = 64;
        bool isThere = from >= _windowStart && from + Ahead <= _windowStart + _windowLength;
        bool isLast = from >= _windowStart && _windowLength > 0 && _windowStart + _windowLength >= source.Length;
        if (!isThere && !isLast)
        {
            // What lies before a word is asked for next.
            _windowStart = Math.Max(from - Before, 0);
            _windowLength = 0;
            while (_windowLength < WindowSize)
            {
                int read = source.ReadAt(_windowStart + _windowLength, _window.AsSpan(_windowLength, WindowSize - _windowLength));
                if (read == 0)
                    break;
                _windowLength += read;
            }

            file.Structure.Charge(_windowLength);
        }

        long skipped = from - _windowStart;
        return skipped >= _windowLength ? [] : _window.AsSpan((int)skipped, _windowLength - (int)skipped);
    }
}
