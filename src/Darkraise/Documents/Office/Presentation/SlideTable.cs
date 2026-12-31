namespace Darkraise.Documents.Office.Presentation;

/// <summary>A table on a slide.</summary>
public sealed class SlideTable : SlideShape
{
    /// <summary>The rows, each with the cells that begin in it.</summary>
    public IList<IList<SlideCell>> Rows { get; } = [];

    /// <summary>Whether the first row holds the names of the columns.</summary>
    public bool HasHeader { get; set; }

    /// <summary>Adds a row of texts.</summary>
    /// <param name="cells">The text of each cell.</param>
    public void AddRow(params ReadOnlySpan<string> cells)
    {
        var row = new List<SlideCell>();
        foreach (string cell in cells)
            row.Add(new SlideCell(cell));
        Rows.Add(row);
    }
}

/// <summary>A cell of a table.</summary>
public sealed class SlideCell
{
    /// <summary>Makes an empty cell.</summary>
    public SlideCell() { }

    /// <summary>Makes a cell with a text.</summary>
    /// <param name="text">The text.</param>
    public SlideCell(string text) => Paragraphs.Add(new SlideParagraph(text));

    /// <summary>What it says.</summary>
    public IList<SlideParagraph> Paragraphs { get; } = [];

    /// <summary>How many columns it takes.</summary>
    public int ColumnSpan { get; set; } = 1;

    /// <summary>How many rows it takes.</summary>
    public int RowSpan { get; set; } = 1;

    /// <summary>The paragraphs with <c>\n</c> between them.</summary>
    public string Text => string.Join('\n', Paragraphs.Select(paragraph => paragraph.Text));
}
