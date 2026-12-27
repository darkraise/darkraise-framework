namespace Darkraise.Documents.Markdown;

/// <summary>What a part of a Markdown document is. Blocks come first, then what stands in their lines.</summary>
public enum MarkdownNodeKind
{
    /// <summary>The whole document.</summary>
    Document,

    /// <summary>A quotation.</summary>
    Quote,

    /// <summary>A list, whose children are items.</summary>
    List,

    /// <summary>An item of a list.</summary>
    ListItem,

    /// <summary>Code in lines of its own.</summary>
    CodeBlock,

    /// <summary>HTML in lines of its own.</summary>
    HtmlBlock,

    /// <summary>A paragraph.</summary>
    Paragraph,

    /// <summary>A heading.</summary>
    Heading,

    /// <summary>A line between two parts of the text.</summary>
    Rule,

    /// <summary>A table, whose children are rows; the first row has the headings.</summary>
    Table,

    /// <summary>A row of a table, whose children are cells.</summary>
    TableRow,

    /// <summary>A cell of a table.</summary>
    TableCell,

    /// <summary>Plain text.</summary>
    Text,

    /// <summary>The end of a line of the source, which a reader shows as a space.</summary>
    SoftBreak,

    /// <summary>A break of the line.</summary>
    LineBreak,

    /// <summary>Code within a line.</summary>
    Code,

    /// <summary>An HTML tag or comment within a line.</summary>
    Html,

    /// <summary>Emphasised text.</summary>
    Emphasis,

    /// <summary>Strongly emphasised text.</summary>
    Strong,

    /// <summary>Struck text.</summary>
    Strikethrough,

    /// <summary>A link; its children are its text.</summary>
    Link,

    /// <summary>A picture; its children are the text to show in its place.</summary>
    Image,
}
