namespace Darkraise.Documents.Office.Word;

/// <summary>The place of a paragraph in a list.</summary>
/// <param name="ListId">Tells lists apart: items with the same number belong together.</param>
/// <param name="Level">How deep it is, from 0 to 8.</param>
/// <param name="IsOrdered">Whether the list counts its items.</param>
public sealed record WordListItem(int ListId, int Level, bool IsOrdered)
{
    /// <summary>The number of the item at its level. A new document counts for itself, from the number of a list's first item.</summary>
    public int Number { get; init; } = 1;

    /// <summary>What stands before the text, for example "2.1." or "•". It is not used for a new document.</summary>
    public string Label { get; init; } = "";
}
