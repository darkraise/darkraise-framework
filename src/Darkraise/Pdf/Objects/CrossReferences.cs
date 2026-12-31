namespace Darkraise.Pdf.Objects;

internal enum PdfEntryKind
{
    /// <summary>The object was deleted.</summary>
    Free,

    /// <summary>The object is at an offset of the file.</summary>
    Plain,

    /// <summary>The object is in an object stream.</summary>
    Packed,
}

/// <summary>Where an object is.</summary>
/// <param name="Kind">How it is stored.</param>
/// <param name="Place">Its offset, or the number of the object stream it is in.</param>
/// <param name="Index">Its generation, or its index in the object stream.</param>
internal readonly record struct PdfEntry(PdfEntryKind Kind, long Place, int Index);

/// <summary>Where the objects of a file are, and its trailer.</summary>
internal sealed class CrossReferences
{
    private readonly Dictionary<int, PdfEntry> _entries = [];
    private readonly Dictionary<string, PdfObject> _trailer = [];

    internal PdfDictionary Trailer => new(_trailer);

    /// <summary>Where the newest section is, from the header; 0 when they were found by a search.</summary>
    internal long Start { get; set; }

    /// <summary>Whether the newest section is a stream.</summary>
    internal bool IsStream { get; init; }

    internal IReadOnlyDictionary<int, PdfEntry> Entries => _entries;

    /// <summary>Adds a section that is older than what is there, which stays.</summary>
    internal void AddOlder(CrossReferences section)
    {
        foreach ((int number, PdfEntry entry) in section._entries)
            _entries.TryAdd(number, entry);
        AddOlder(section.Trailer);
    }

    internal void AddOlder(PdfDictionary trailer)
    {
        foreach ((string key, PdfObject value) in trailer.Entries)
            _trailer.TryAdd(key, value);
    }

    /// <summary>
    /// Adds the objects that a table hides from readers that know no object streams, by saying that they are deleted.
    /// </summary>
    internal void AddHidden(CrossReferences section)
    {
        foreach ((int number, PdfEntry entry) in section._entries)
        {
            if (!_entries.TryGetValue(number, out PdfEntry known) || known.Kind == PdfEntryKind.Free)
                _entries[number] = entry;
        }
    }

    internal void Set(int number, PdfEntry entry) => _entries[number] = entry;

    internal void SetTrailer(PdfDictionary trailer)
    {
        _trailer.Clear();
        AddOlder(trailer);
    }
}
