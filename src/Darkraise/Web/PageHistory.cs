using Darkraise.Scripting.Runtime;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// Where a document of the history came from. Entries that share it are places of one document, which is loaded anew when
/// it is not the one shown.
/// </summary>
internal sealed class HistoryDocument
{
    /// <summary>Gets the path of a local file; null for any other document.</summary>
    public string? FilePath { get; init; }

    /// <summary>Gets the markup a host gave; null for any other document, and once it is not kept any more.</summary>
    public (string Html, string Folder)? Markup { get; set; }

    /// <summary>Gets whether the markup was given up for the sake of memory, for every entry of the document.</summary>
    public bool IsSpent { get; private set; }

    /// <summary>Gets or sets what its form fields were left with.</summary>
    public Dictionary<KeptFieldKey, KeptField> Fields { get; set; } = [];

    /// <summary>Gets or sets what a sandbox leaves the document, which holds when it is loaded again too.</summary>
    public SandboxAllows Allows { get; set; } = SandboxAllows.All;

    public long Bytes =>
        2L * (Markup?.Html.Length ?? 0)
        + Fields.Sum(kept => kept.Key.Bytes + 2L * (kept.Value.Value?.Length ?? 0) + 4L * (kept.Value.Chosen?.Length ?? 0));

    public HistoryDocument Copy() => (HistoryDocument)MemberwiseClone();

    public void Spend()
    {
        Fields = [];
        IsSpent |= Markup is not null;
        Markup = null;
    }

    /// <summary>Gets who asked for it, as it is asked for again.</summary>
    public NetworkInitiator? Initiator { get; init; }

    public string? Referrer { get; init; }

    /// <summary>Gets what the form that it came from was held to, as it is when it is sent again; null for no form.</summary>
    public LoadGate? FormGate { get; init; }

    /// <summary>Gets or sets the origin of the page that the address gave; null until it has given one.</summary>
    public WebOrigin? Origin { get; set; }

    /// <summary>
    /// Gets whether a page that the address gives now may be told what the entries hold: the same file or markup, or of the
    /// web the same origin, whatever its address is.
    /// </summary>
    public bool IsOf(PageIdentity page) =>
        FilePath is not null ? FilePath == page.FilePath
        : Markup is not null ? !page.IsWeb && page.FilePath is null
        : Origin is null || !Origin.IsOpaque && Origin.Equals(page.Origin);

    /// <summary>Gets whether this is the document of the same file or markup.</summary>
    public bool IsSameSource(HistoryDocument other) =>
        FilePath is not null && FilePath == other.FilePath || Markup is not null && Markup == other.Markup;
}

/// <summary>A place in the history: its address and what brings the page back to how it was left.</summary>
internal sealed class HistoryEntry(HistoryDocument document)
{
    public HistoryDocument Document { get; private set; } = document;

    // The address without its query and fragment, the query with its mark and the fragment with its.
    public string Location { get; set; } = "about:blank";

    public string Search { get; set; } = "";

    public string Hash { get; set; } = "";

    public string Address => Location + Search + Hash;

    public string Title { get; set; } = "";

    public (float X, float Y) Scroll { get; set; }

    public bool RestoresScroll { get; set; } = true;

    /// <summary>Gets or sets what a script gave the entry, which outlives its engine; null for <c>null</c>.</summary>
    public ClonedData? State { get; set; }

    /// <summary>Gets or sets what a form sent to get the document; null for an entry that is asked for with GET.</summary>
    public (ReadOnlyMemory<byte> Body, string? ContentType)? Posted { get; set; }

    /// <summary>Gets whether what brings the entry back was given up for the sake of memory.</summary>
    public bool IsSpent => _isSpent || Document.IsSpent;

    private bool _isSpent;

    /// <summary>
    /// Gets or sets whether a page went on from here before the user did anything on it: Back and Forward pass over it.
    /// </summary>
    public bool IsSkipped { get; set; }

    /// <summary>Gets the bytes that this entry alone holds.</summary>
    public long Bytes => (State?.Bytes ?? 0) + (Posted?.Body.Length ?? 0);

    /// <summary>Copies the entry for the history of another page: what one of them lets go of or changes, the other one keeps.</summary>
    public HistoryEntry Copy()
    {
        var copy = (HistoryEntry)MemberwiseClone();
        copy.Document = Document.Copy();
        return copy;
    }

    /// <summary>Lets go of what the entry holds beside its address.</summary>
    public void Spend()
    {
        State = null;
        Document.Spend();
        if (Posted is not { ContentType: var type })
            return;
        _isSpent = true;
        Posted = (default, type);
    }
}

/// <summary>The history of a page: its entries, oldest first, and which one is shown.</summary>
internal sealed class PageHistory(long maxBytes)
{
    // As Chrome keeps.
    public const int MaxEntries = 50;

    private readonly List<HistoryEntry> _entries = [];

    public IReadOnlyList<HistoryEntry> Entries => _entries;

    /// <summary>Gets the place of the entry shown; -1 before the first.</summary>
    public int Index { get; private set; } = -1;

    public HistoryEntry? Current => Index < 0 ? null : _entries[Index];

    /// <summary>Gets the entry some steps after or before the one shown, or null.</summary>
    public HistoryEntry? At(int by) => (long)Index + by is >= 0 and var at && at < _entries.Count ? _entries[(int)at] : null;

    /// <summary>Gets how far the next entry in a direction, -1 or 1, is that is not passed over; 0 for none.</summary>
    public int Offset(int direction)
    {
        int by = direction;
        while (At(by) is { IsSkipped: true })
            by += direction;
        return At(by) is null ? 0 : by;
    }

    /// <summary>Marks the entries that a document has so far; false when that changes none.</summary>
    public bool SetSkipped(HistoryDocument document, bool isSkipped)
    {
        bool isChanged = false;
        foreach (HistoryEntry entry in _entries)
            if (ReferenceEquals(entry.Document, document) && entry.IsSkipped != isSkipped)
                (entry.IsSkipped, isChanged) = (isSkipped, true);
        return isChanged;
    }

    public bool Contains(HistoryEntry entry) => _entries.Contains(entry);

    /// <summary>Counts the entries of one document, which stand side by side.</summary>
    public int CountOf(HistoryDocument document) => _entries.Count(entry => ReferenceEquals(entry.Document, document));

    /// <summary>Adds an entry after the one shown, in place of those there were.</summary>
    public void Push(HistoryEntry entry)
    {
        _entries.RemoveRange(Index + 1, _entries.Count - Index - 1);
        _entries.Add(entry);
        if (_entries.Count > MaxEntries)
            _entries.RemoveAt(0);
        Index = _entries.Count - 1;
        Trim();
    }

    /// <summary>Puts an entry in place of the one shown.</summary>
    public void Replace(HistoryEntry entry)
    {
        if (Index < 0)
        {
            Push(entry);
            return;
        }
        _entries[Index] = entry;
        Trim();
    }

    /// <summary>Puts an entry where another one stands, wherever that is.</summary>
    public void Replace(HistoryEntry entry, HistoryEntry with)
    {
        if (_entries.IndexOf(entry) is >= 0 and var at)
            _entries[at] = with;
    }

    /// <summary>Shows an entry; false when it is gone.</summary>
    public bool MoveTo(HistoryEntry entry)
    {
        int index = _entries.IndexOf(entry);
        if (index < 0)
            return false;
        Index = index;
        return true;
    }

    /// <summary>Lets go of what the entries hold past the limit, of the farthest first and never of those of the document shown.</summary>
    public void Trim()
    {
        long held =
            _entries.Sum(entry => entry.Bytes)
            + _entries.Select(entry => entry.Document).Distinct().Sum(document => document.Bytes);
        foreach (
            HistoryEntry entry in _entries
                .Where(entry => !ReferenceEquals(entry.Document, Current?.Document))
                .OrderByDescending(entry => Math.Abs(_entries.IndexOf(entry) - Index))
                .ToList()
        )
        {
            if (held <= maxBytes)
                return;
            held -= entry.Bytes + entry.Document.Bytes;
            entry.Spend();
        }
    }
}
