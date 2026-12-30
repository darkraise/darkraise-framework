using System.Text;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Command;

// The laid out page as plain text or as Markdown: a walk over its boxes, so that what has none, what is not visible and what
// a closed details hides are left out and generated text is not. Boxes nest at most LayoutLimits.MaxTreeDepth elements deep,
// which bounds the recursion.
internal sealed class PageTextWriter(DocumentLayout layout, bool markdown, BoundedText output)
{
    private readonly List<LinePrefix> _prefixes = [];
    private InlineRun _run = new();

    // How many line ends stand before the next line: none before the first.
    private int _gap;
    private bool _isStarted;

    // Above zero inside a heading or a table cell, whose blocks all go on one line.
    private int _flat;

    // What starts the lines of a list item or a quotation: the first one, and those after it.
    private sealed class LinePrefix(string first, string rest)
    {
        internal bool IsUsed { get; set; }

        internal string Next => IsUsed ? rest : first;

        internal string Rest => rest;
    }

    internal void Write()
    {
        if (layout.Root is { } root)
            Walk(root, default);
        Flush();
        foreach (LayoutBox box in layout.TopLayer)
        {
            Require(2);
            Walk(box, default);
            Flush();
        }
        if (_isStarted)
            output.Write("\n");
    }

    private void Walk(LayoutBox box, InlineMarks marks)
    {
        if (output.IsCut || box.HidesContent || box.IsMarker)
            return;
        if (box.Kind == BoxKind.Text)
        {
            if (box.Style.IsVisible())
                _run.Add(Shown(box), box.Style.CollapsesSpaces(), box.Style.KeepsNewlines(), marks);
            return;
        }
        if (box.Kind == BoxKind.LineBreak)
        {
            _run.Add("\n", collapses: true, keepsNewlines: _flat == 0, marks);
            return;
        }
        if (box.Replaced != ReplacedKind.None)
        {
            AddReplaced(box, marks);
            return;
        }
        if (markdown && box.Element is { } element)
            marks = MarksOf(element, marks);
        if (box.Kind != BoxKind.Block)
            WalkChildren(box, marks);
        else if (_flat > 0)
        {
            _run.Add(" ", collapses: true, keepsNewlines: false, marks);
            WalkChildren(box, marks);
            _run.Add(" ", collapses: true, keepsNewlines: false, marks);
        }
        else
            WalkBlock(box, marks);
    }

    private void WalkChildren(LayoutBox box, InlineMarks marks)
    {
        foreach (LayoutBox child in box.Children)
            Walk(child, marks);
    }

    private string Shown(LayoutBox text) =>
        layout.Context?.Transform(text.Text, text.Style, text.Node?.ParentNode as HtmlElement ?? text.Origin, '\0', out _)
        ?? text.Text;

    private static InlineMarks MarksOf(HtmlElement element, InlineMarks marks) =>
        element.LocalName switch
        {
            "a" when element.HasAttribute("href") => marks with { Link = element },
            "strong" or "b" => marks with { IsStrong = true },
            "em" or "i" => marks with { IsEmphasis = true },
            "del" or "s" => marks with { IsStruck = true },
            "code" or "kbd" or "samp" => marks with { IsCode = true },
            _ => marks,
        };

    private void AddReplaced(LayoutBox box, InlineMarks marks)
    {
        if (!markdown)
            return;
        if (box is { Replaced: ReplacedKind.Image, Element: { } image } && box.Style.IsVisible())
        {
            string alternative = InlineRun.Escaped(OneLine(image.GetAttributeValue("alt") ?? ""));
            _run.AddMarkup($"![{alternative}]({InlineRun.Address(image.GetAttributeValue("src") ?? "")})", marks);
        }
        else if (box.Element is { LocalName: "hr" })
            Rule();
    }

    private void Rule()
    {
        Flush();
        Require(2);
        Line("---");
        Require(2);
    }

    private void WalkBlock(LayoutBox box, InlineMarks marks)
    {
        Flush();
        string name = box.Element?.LocalName ?? "";
        if (box.Table is { } table && !HoldsTable(box))
        {
            Require(markdown ? 2 : 1);
            WriteTable(table, marks);
            Require(markdown ? 2 : 1);
            return;
        }
        if (!markdown)
        {
            int lines = name == "p" ? 2 : 1;
            Require(lines);
            WalkChildren(box, marks);
            Flush();
            Require(lines);
            return;
        }
        switch (name)
        {
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                string heading = Flat(box, marks);
                Require(2);
                if (heading.Length > 0)
                    Line(new string('#', name[1] - '0') + " " + heading);
                Require(2);
                break;
            case "hr":
                Rule();
                break;
            case "pre":
                WriteCode(box);
                break;
            case "blockquote":
                Require(2);
                Nest(box, marks, "> ", "> ");
                Require(2);
                break;
            case "ul" or "ol" or "menu":
                // A list in a list item goes on right below the item's own line.
                Require(_prefixes.Count > 0 ? 1 : 2);
                WalkChildren(box, marks);
                Flush();
                Require(2);
                break;
            case "li":
                string marker = MarkerOf(box);
                Require(1);
                Nest(box, marks, marker, new string(' ', marker.Length));
                _gap = Math.Min(_gap, 1);
                break;
            default:
                // Text beside blocks says nothing of the space around it, so that a list right after it in an item stays close.
                int around = box.IsAnonymous ? 1 : 2;
                Require(around);
                WalkChildren(box, marks);
                Flush();
                Require(around);
                break;
        }
    }

    private void Nest(LayoutBox box, InlineMarks marks, string first, string rest)
    {
        var prefix = new LinePrefix(first, rest);
        _prefixes.Add(prefix);
        WalkChildren(box, marks);
        Flush();
        // An item with nothing in it still is one.
        if (!prefix.IsUsed && first != rest)
            Line("");
        _prefixes.RemoveAt(_prefixes.Count - 1);
    }

    // The number an ordered list shows, and a dash for any other marker.
    private static string MarkerOf(LayoutBox item)
    {
        LayoutBox? marker = item.Marker ?? item.Children.Find(child => child.IsMarker);
        string text = marker?.Children is [{ Text: { } shown }, ..] ? shown.Trim() : "";
        return
            text.EndsWith('.')
            && text.AsSpan(0, text.Length - 1) is { Length: > 0 and < 10 } digits
            && !digits.ContainsAnyExceptInRange('0', '9')
            ? text + " "
            : "- ";
    }

    private void WriteCode(LayoutBox pre)
    {
        var text = new StringBuilder();
        AddRaw(pre, text);
        string code = text.ToString().TrimEnd('\n');
        string fence = new('`', Math.Max(3, InlineRun.LongestTicks(code) + 1));
        Require(2);
        Line(fence + LanguageOf(pre.Element!));
        foreach (ReadOnlySpan<char> line in code.AsSpan().EnumerateLines())
        {
            if (output.IsCut)
                return;
            Line(line);
        }
        Line(fence);
        Require(2);
    }

    private void AddRaw(LayoutBox box, StringBuilder text)
    {
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsMarker || child.HidesContent)
                continue;
            if (child.Kind == BoxKind.Text && child.Style.IsVisible())
                text.Append(Shown(child));
            else if (child.Kind == BoxKind.LineBreak)
                text.Append('\n');
            bool isBlock = child.Kind == BoxKind.Block;
            if (isBlock && text.Length > 0 && text[^1] != '\n')
                text.Append('\n');
            AddRaw(child, text);
            if (isBlock && text.Length > 0 && text[^1] != '\n')
                text.Append('\n');
        }
    }

    // As HTML names it: class="language-js" on the pre or the code in it.
    private static string LanguageOf(HtmlElement pre)
    {
        const string Prefix = "language-";
        foreach (HtmlElement? element in (ReadOnlySpan<HtmlElement?>)[pre, pre.FirstElementChild])
        foreach (
            string name in (element?.GetAttributeValue("class") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        )
            if (name.StartsWith(Prefix, StringComparison.Ordinal) && !name.Contains('`', StringComparison.Ordinal))
                return name[Prefix.Length..];
        return "";
    }

    // A table that holds another one lays the page out: its cells are blocks.
    private static bool HoldsTable(LayoutBox box) =>
        box.Children.Exists(child => child.Part == TablePart.Table || HoldsTable(child));

    private void WriteTable(TableGrid table, InlineMarks marks)
    {
        foreach (LayoutBox caption in table.Captions)
        {
            Walk(caption, marks);
            Flush();
        }
        int columns = table.ColumnCount;
        bool isHead = true;
        int at = 0;
        for (int row = 0; row < table.Rows.Count && !output.IsCut; row++)
        {
            var line = new StringBuilder(markdown ? "|" : "");
            int column = 0;
            for (; at < table.Cells.Count && table.Cells[at].Row == row && line.Length <= output.Left; at++)
            {
                TableCell cell = table.Cells[at];
                string text = Flat(cell.Box, marks);
                if (markdown)
                    Skip(line, cell.Column - column)
                        .Append(' ')
                        .Append(text.Replace("|", "\\|", StringComparison.Ordinal))
                        .Append(text.Length > 0 ? " |" : "|");
                else
                    line.Append(column > 0 ? "\t" : "").Append(text);
                column = cell.Column + 1;
            }
            if (markdown)
                Skip(line, columns - column);
            if (markdown || column > 0)
                Line(line.ToString());
            if (markdown && isHead)
                Line("|" + Repeated(" --- |", columns));
            isHead = false;
        }
    }

    private StringBuilder Skip(StringBuilder line, int columns) => line.Append(Repeated(" |", columns));

    private string Repeated(string text, int count) =>
        count <= 0 ? "" : new StringBuilder().Insert(0, text, Math.Min(count, output.Left / text.Length + 1)).ToString();

    private string Flat(LayoutBox box, InlineMarks marks)
    {
        InlineRun outer = _run;
        _run = new InlineRun();
        _flat++;
        WalkChildren(box, marks);
        _flat--;
        string text = _run.Take(markdown, startsLine: false, output.Left).ReplaceLineEndings(" ");
        _run = outer;
        return text;
    }

    private void Require(int lines)
    {
        if (_prefixes.Count == 0 || _prefixes[^1].IsUsed)
            _gap = Math.Max(_gap, lines);
    }

    private void Flush()
    {
        string text = _run.Take(markdown, startsLine: true, output.Left);
        if (text.Length == 0)
            return;
        int start = 0;
        while (start <= text.Length && !output.IsCut)
        {
            int end = text.IndexOf('\n', start);
            bool isLast = end < 0;
            string line = text[start..(isLast ? text.Length : end)].TrimEnd(' ');
            Line(isLast || !markdown || line.Length == 0 ? line : line + "\\");
            start = isLast ? text.Length + 1 : end + 1;
        }
    }

    private void Line(ReadOnlySpan<char> text)
    {
        if (_isStarted)
        {
            output.Write("\n");
            if (_gap > 1)
            {
                output.Write(string.Concat(_prefixes.TakeWhile(prefix => prefix.IsUsed).Select(prefix => prefix.Rest)).TrimEnd());
                output.Write("\n");
            }
        }
        (_isStarted, _gap) = (true, 1);
        var start = new StringBuilder();
        foreach (LinePrefix prefix in _prefixes)
        {
            start.Append(prefix.Next);
            prefix.IsUsed = true;
        }
        output.Write(text.Length == 0 ? start.ToString().TrimEnd() : start.ToString());
        output.Write(text);
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Trim();
}
