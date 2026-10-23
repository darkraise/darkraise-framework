namespace Darkraise.Win32UI.Controls.Completion;

/// <summary>The category of a completion item — drives the glyph and colour shown in the list.</summary>
public enum CompletionItemKind
{
    Word,
    Keyword,
    Snippet,
    Function,
    Method,
    Variable,
    Field,
    Property,
    Class,
    Type,
    Constant,
    Module,
}

/// <summary>A single autocomplete candidate produced by an <see cref="ICompletionProvider"/>.</summary>
public sealed class CompletionItem
{
    /// <summary>Text shown in the list (and matched against the typed prefix).</summary>
    public required string Label { get; init; }

    /// <summary>Text inserted on accept; defaults to <see cref="Label"/> when null.</summary>
    public string? InsertText { get; init; }

    public CompletionItemKind Kind { get; init; } = CompletionItemKind.Word;

    /// <summary>Optional right-aligned hint (e.g. a type or source), shown muted.</summary>
    public string? Detail { get; init; }

    /// <summary>Lower sorts earlier; items with equal priority sort alphabetically.</summary>
    public int SortPriority { get; init; }

    /// <summary>
    /// A snippet body (with <c>$1</c>/<c>${2:def}</c>/<c>$0</c> tab stops) inserted instead of plain text when
    /// the item is accepted; accepting starts a snippet session. When null the item inserts <see cref="Insert"/>.
    /// </summary>
    public string? Snippet { get; init; }

    /// <summary>
    /// The column the accepted text replaces from, when the provider matched more than the word before the caret
    /// (a whole module path inside a string, say). Null, or a column after the word the list opened on, replaces
    /// just that word.
    /// </summary>
    public int? ReplaceStartColumn { get; init; }

    /// <summary>Whether accepting this item starts a snippet session rather than a plain insertion.</summary>
    public bool IsSnippet => Snippet is not null;

    /// <summary>The text actually inserted into the document (when not a snippet).</summary>
    public string Insert => InsertText ?? Label;
}
