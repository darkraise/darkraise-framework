namespace Darkraise.Documents.Office.Word;

/// <summary>A text at the head or the foot of pages.</summary>
/// <param name="pages">The pages it stands on.</param>
public sealed class WordPageText(WordPages pages = WordPages.All)
{
    /// <summary>The pages it stands on.</summary>
    public WordPages Pages { get; } = pages;

    /// <summary>What it says.</summary>
    public IList<WordBlock> Blocks { get; } = [];
}

/// <summary>The pages of a section that a text at their head or foot stands on.</summary>
public enum WordPages
{
    /// <summary>All that have no text of their own.</summary>
    All,

    /// <summary>The first.</summary>
    First,

    /// <summary>Those with even numbers.</summary>
    Even,
}
