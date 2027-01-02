namespace Darkraise.Documents.Epub;

/// <summary>A change of the text of an <see cref="EpubTextMap"/>.</summary>
/// <param name="Passage">The index of the passage in <see cref="EpubTextMap.Passages"/>.</param>
/// <param name="Start">The first character to replace, in <see cref="EpubPassage.Text"/>.</param>
/// <param name="Length">The number of characters to replace; 0 inserts before <paramref name="Start"/>.</param>
/// <param name="Replacement">
/// The new text, not escaped. A character that XML does not allow is left out of it.
/// </param>
public readonly record struct EpubTextEdit(int Passage, int Start, int Length, string Replacement);
