namespace Darkraise.Documents.Office.Word;

/// <summary>A table.</summary>
public sealed class WordTable : WordBlock
{
    /// <summary>The rows.</summary>
    public IList<WordRow> Rows { get; } = [];

    /// <summary>The name of its style; null for the usual one.</summary>
    public string? Style { get; set; }

    /// <summary>Whether its first column is the one at the right.</summary>
    public bool IsRightToLeft { get; set; }
}

/// <summary>A row of a table.</summary>
public sealed class WordRow
{
    /// <summary>Makes a row without cells.</summary>
    public WordRow() { }

    /// <summary>Makes a row of texts.</summary>
    /// <param name="cells">The text of each cell.</param>
    public WordRow(params ReadOnlySpan<string> cells)
    {
        foreach (string cell in cells)
            Cells.Add(new WordCell(cell));
    }

    /// <summary>The cells that begin in this row.</summary>
    public IList<WordCell> Cells { get; } = [];

    /// <summary>Whether it is repeated on each page as a heading of the table.</summary>
    public bool IsHeader { get; set; }

    /// <summary>How many columns are left out before the first cell.</summary>
    public int SkippedColumns { get; set; }
}

/// <summary>A cell of a table.</summary>
public sealed class WordCell
{
    /// <summary>Makes an empty cell.</summary>
    public WordCell() { }

    /// <summary>Makes a cell with a text.</summary>
    /// <param name="text">The text.</param>
    public WordCell(string text) => Blocks.Add(new WordParagraph(text));

    /// <summary>What it holds.</summary>
    public IList<WordBlock> Blocks { get; } = [];

    /// <summary>How many columns it takes.</summary>
    public int ColumnSpan { get; set; } = 1;

    /// <summary>How many rows it takes.</summary>
    public int RowSpan { get; set; } = 1;
}
