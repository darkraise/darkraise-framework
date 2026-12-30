namespace Darkraise.Web;

// What a page's scripts ran into, for its report: deduplicated by kind and message as it happens, because a script
// can fail without end, each time with another message of any length.
internal sealed class RuntimeIssues
{
    internal const int MaxDistinct = 256;
    internal const int MaxTextLength = 500;

    internal const string Overflow = "The scripts ran into more different errors than the report keeps.";

    private readonly Dictionary<(PageIssueKind Kind, string Message), int> _index = [];
    private readonly List<(PageIssueKind Kind, string Message, string? Location, int Count)> _items = [];

    // The distinct issues in the order first seen, each with its first location, the rest counted in the last.
    internal IReadOnlyList<(PageIssueKind Kind, string Message, string? Location, int Count)> Items => _items;

    internal int Total { get; private set; }

    // The message is built from texts cut with Cut.
    internal void Add(PageIssueKind kind, string message, string? location)
    {
        Total++;
        if (!_index.TryGetValue((kind, message), out int at))
        {
            if (_items.Count > MaxDistinct)
                at = MaxDistinct;
            else
            {
                if (_items.Count == MaxDistinct)
                    (kind, message, location) = (PageIssueKind.Limit, Overflow, null);
                _index[(kind, message)] = _items.Count;
                _items.Add((kind, message, location, 1));
                return;
            }
        }
        _items[at] = _items[at] with { Count = _items[at].Count + 1 };
    }

    // A script's text as a message shows it.
    internal static string Cut(string text)
    {
        if (text.Length <= MaxTextLength)
            return text;
        int length = char.IsHighSurrogate(text[MaxTextLength - 1]) ? MaxTextLength - 1 : MaxTextLength;
        return string.Concat(text.AsSpan(0, length), "…");
    }
}
