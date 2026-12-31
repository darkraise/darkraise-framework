using System.Text;

namespace Darkraise.Documents.Markdown;

/// <summary>
/// A part of a Markdown document, with the parts it holds. A property that says nothing about the <see cref="Kind"/> of a
/// part has its default value.
/// </summary>
public sealed class MarkdownNode
{
    internal MarkdownNode(MarkdownNodeKind kind, string text = "")
    {
        Kind = kind;
        Text = text;
    }

    /// <summary>What it is.</summary>
    public MarkdownNodeKind Kind { get; internal set; }

    /// <summary>The part that holds it; null for the document.</summary>
    public MarkdownNode? Parent { get; internal set; }

    /// <summary>The part before it in the same parent.</summary>
    public MarkdownNode? Previous { get; internal set; }

    /// <summary>The part after it in the same parent.</summary>
    public MarkdownNode? Next { get; internal set; }

    /// <summary>The first part it holds.</summary>
    public MarkdownNode? FirstChild { get; internal set; }

    /// <summary>The last part it holds.</summary>
    public MarkdownNode? LastChild { get; internal set; }

    /// <summary>The parts it holds, in their order.</summary>
    public IEnumerable<MarkdownNode> Children
    {
        get
        {
            for (MarkdownNode? child = FirstChild; child is not null; child = child.Next)
                yield return child;
        }
    }

    /// <summary>The first line of a block in the source, from 1; 0 for what stands in a line.</summary>
    public int Line { get; internal set; }

    /// <summary>The last line of a block; 0 for what stands in a line.</summary>
    public int EndLine { get; internal set; }

    /// <summary>The characters of text, code and HTML. Those of a code block end with a line break.</summary>
    public string Text { get; internal set; }

    /// <summary>The level of a heading, from 1 to 6.</summary>
    public int Level { get; internal set; }

    /// <summary>What stands behind the fence of a code block, which begins with its language; null without any.</summary>
    public string? Info { get; internal set; }

    /// <summary>Where a link leads, or where a picture is; as it was written, so it may be any address.</summary>
    public string Target { get; internal set; } = "";

    /// <summary>The title of a link or a picture.</summary>
    public string? Title { get; internal set; }

    /// <summary>Whether a list is numbered.</summary>
    public bool IsOrdered { get; internal set; }

    /// <summary>The number of the first item of a numbered list.</summary>
    public int Start { get; internal set; }

    /// <summary>Whether no blank lines are between the items of a list, whose paragraphs then have no space around them.</summary>
    public bool IsTight { get; internal set; }

    /// <summary>Whether the task of a list item is done; null for an item that is no task.</summary>
    public bool? IsChecked { get; internal set; }

    /// <summary>Where the text of a cell stands.</summary>
    public MarkdownAlignment Alignment { get; internal set; }

    /// <summary>Whether a row or a cell of a table has headings.</summary>
    public bool IsHeader { get; internal set; }

    /// <summary>The text of it and all it holds, without marks and HTML; blocks and rows end with a line break.</summary>
    /// <returns>The text.</returns>
    public string GetText()
    {
        var text = new StringBuilder();
        MarkdownNode node = this;
        while (true)
        {
            if (node.Kind is MarkdownNodeKind.Text or MarkdownNodeKind.Code or MarkdownNodeKind.CodeBlock)
                text.Append(node.Text);
            else if (node.Kind is MarkdownNodeKind.SoftBreak)
                text.Append(' ');
            else if (node.Kind is MarkdownNodeKind.LineBreak)
                text.Append('\n');
            if (node.FirstChild is { } first)
            {
                node = first;
                continue;
            }

            while (true)
            {
                End(text, node, node == this);
                if (node == this)
                    return text.ToString();
                if (node.Next is { } next)
                {
                    node = next;
                    break;
                }

                node = node.Parent!;
            }
        }
    }

    private static void End(StringBuilder text, MarkdownNode node, bool isLast)
    {
        if (isLast)
            return;
        if (node.Kind is MarkdownNodeKind.Paragraph or MarkdownNodeKind.Heading or MarkdownNodeKind.TableRow)
            text.Append('\n');
        else if (node.Kind is MarkdownNodeKind.TableCell && node.Next is not null)
            text.Append('\t');
    }

    internal void Append(MarkdownNode child)
    {
        child.Parent = this;
        child.Previous = LastChild;
        child.Next = null;
        if (LastChild is null)
            FirstChild = child;
        else
            LastChild.Next = child;
        LastChild = child;
    }

    internal void InsertBefore(MarkdownNode sibling)
    {
        sibling.Parent = Parent;
        sibling.Previous = Previous;
        sibling.Next = this;
        if (Previous is null)
            Parent!.FirstChild = sibling;
        else
            Previous.Next = sibling;
        Previous = sibling;
    }

    internal void InsertAfter(MarkdownNode sibling)
    {
        sibling.Parent = Parent;
        sibling.Previous = this;
        sibling.Next = Next;
        if (Next is null)
            Parent!.LastChild = sibling;
        else
            Next.Previous = sibling;
        Next = sibling;
    }

    internal void Remove()
    {
        if (Previous is null)
            Parent!.FirstChild = Next;
        else
            Previous.Next = Next;
        if (Next is null)
            Parent!.LastChild = Previous;
        else
            Next.Previous = Previous;
        Parent = Previous = Next = null;
    }

    /// <summary>The part that comes next in the source, among those this root holds; null after the last one.</summary>
    internal MarkdownNode? NextWithin(MarkdownNode root, bool intoChildren = true)
    {
        if (intoChildren && FirstChild is not null)
            return FirstChild;
        MarkdownNode node = this;
        while (node != root)
        {
            if (node.Next is { } next)
                return next;
            node = node.Parent!;
        }

        return null;
    }
}
