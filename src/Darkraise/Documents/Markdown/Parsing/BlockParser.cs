// Ported from cmark 0.31.2 (blocks.c) and cmark-gfm 0.29.0.gfm.13 (tasklist.c), BSD-2-Clause License,
// Copyright (c) 2014 John MacFarlane, Copyright (c) 2017 GitHub, Inc.

using System.Text;

namespace Darkraise.Documents.Markdown.Parsing;

/// <summary>Reads the blocks of a document line by line, and then what stands in their lines.</summary>
internal sealed class BlockParser
{
    private const int CodeIndent = 4;
    private const int TabStop = 4;

    private readonly string _text;
    private readonly MarkdownOptions _options;
    private readonly Block _root = new(MarkdownNodeKind.Document) { Node = { Line = 1 } };
    private readonly StringBuilder _content = new();
    private readonly References _references;
    private readonly List<(MarkdownNode Node, string Content)> _inlines = [];
    private Block _current;

    // The line that is read: its place in the text, its length with the line break that stands behind it, and its number.
    private int _start;
    private int _length;
    private int _line;
    private int _emptyCells;
    private bool _isOver;

    // How far it is read, in characters and in columns.
    private int _offset;
    private int _column;
    private bool _isInTab;

    // What comes next in it.
    private int _next;
    private int _nextColumn;
    private int _indent;
    private bool _isBlank;
    private int _noRuleBefore;

    private BlockParser(string text, MarkdownOptions options)
    {
        _text = text.Contains('\0', StringComparison.Ordinal) ? text.Replace('\0', '\uFFFD') : text;
        _options = options;
        _references = new References(text.Length);
        _current = _root;
    }

    internal static MarkdownNode Parse(string text, MarkdownOptions options)
    {
        var parser = new BlockParser(text, options);
        parser.ReadLines();
        return parser._root.Node;
    }

    private ReadOnlySpan<char> Rest(int from) =>
        from >= _length ? default : _text.AsSpan(_start + from, Math.Max(0, _length - 1 - from));

    private char At(int place) =>
        place >= _length ? '\0'
        : place == _length - 1 ? '\n'
        : _text[_start + place];

    private void ReadLines()
    {
        int at = _text.StartsWith('\uFEFF') ? 1 : 0;
        while (at < _text.Length)
        {
            int length = _text.AsSpan(at).IndexOfAny('\r', '\n');
            int end = length < 0 ? _text.Length : at + length;
            _start = at;
            _length = end - at + 1;
            ReadLine();
            at = end + (end + 1 < _text.Length && _text[end] == '\r' && _text[end + 1] == '\n' ? 2 : 1);
        }

        _isOver = true;
        while (_current != _root)
            _current = Close(_current);
        Close(_root);
        foreach ((MarkdownNode node, string content) in _inlines)
            InlineParser.Parse(node, content, _references, _options);
        if (_options.UseGitHubExtensions)
            MailFinder.Link(_root.Node);
    }

    private void ReadLine()
    {
        _offset = _column = _next = _nextColumn = _indent = _noRuleBefore = 0;
        _isBlank = _isInTab = false;
        _line++;
        if (FindOpenBlock(out bool isAllMatched) is not { } matched)
            return;
        Block container = matched;
        if (OpenBlocks(ref container, isAllMatched))
            AddText(container, matched);
        else
            CloseUntil(matched, container);
    }

    private void FindNext()
    {
        if (_next <= _offset)
        {
            _next = _offset;
            _nextColumn = _column;
            int toTab = TabStop - (_column % TabStop);
            for (char c; (c = At(_next)) is ' ' or '\t'; _next++)
            {
                int width = c == ' ' ? 1 : toTab;
                _nextColumn += width;
                toTab -= width;
                if (toTab == 0)
                    toTab = TabStop;
            }
        }

        _indent = _nextColumn - _column;
        _isBlank = At(_next) == '\n';
    }

    private void Advance(int count)
    {
        for (char c; count > 0 && (c = At(_offset)) != '\0'; count--)
        {
            _isInTab = false;
            _column += c == '\t' ? TabStop - (_column % TabStop) : 1;
            _offset++;
        }
    }

    // A tab may be left in the middle.
    private void AdvanceColumns(int count)
    {
        for (char c; count > 0 && (c = At(_offset)) != '\0'; )
        {
            int width = 1;
            _isInTab = false;
            if (c == '\t')
            {
                int toTab = TabStop - (_column % TabStop);
                _isInTab = toTab > count;
                width = Math.Min(count, toTab);
            }

            _column += width;
            if (!_isInTab)
                _offset++;
            count -= width;
        }
    }

    private void AdvanceToNext() => Advance(_next - _offset);

    private void SkipSpaceOrTab()
    {
        if (Characters.IsSpaceOrTab(At(_offset)))
            AdvanceColumns(1);
    }

    private void AddLine()
    {
        if (_isInTab)
        {
            _offset++;
            _content.Append(' ', TabStop - (_column % TabStop));
        }

        if (_offset < _length)
            _content.Append(Rest(_offset)).Append('\n');
    }

    /// <summary>The innermost open block that the line goes on with; null when nothing is left to do with the line.</summary>
    private Block? FindOpenBlock(out bool isAllMatched)
    {
        isAllMatched = false;
        Block container = _root;
        while (container.LastOpen is { } child)
        {
            container = child;
            FindNext();
            switch (container.Node.Kind)
            {
                case MarkdownNodeKind.Quote:
                    if (_indent >= CodeIndent || At(_next) != '>')
                        return container.Parent;
                    AdvanceColumns(_indent + 1);
                    SkipSpaceOrTab();
                    break;
                case MarkdownNodeKind.List:
                    // The second of several blank lines closes nothing, and so each of them does not go through all lists.
                    if (_isBlank && container.IsAfterBlankLine && _indent == 0)
                    {
                        if (_current.Node.Kind is MarkdownNodeKind.CodeBlock or MarkdownNodeKind.HtmlBlock)
                            AddLine();
                        return null;
                    }

                    container.IsAfterBlankLine = _isBlank;
                    break;
                case MarkdownNodeKind.ListItem:
                    if (_indent >= container.ContentIndent)
                        AdvanceColumns(container.ContentIndent);
                    else if (_isBlank && container.Node.FirstChild is not null)
                        AdvanceToNext();
                    else
                        return container.Parent;
                    break;
                case MarkdownNodeKind.CodeBlock when container.FenceLength == 0:
                    if (_indent >= CodeIndent)
                        AdvanceColumns(CodeIndent);
                    else if (_isBlank)
                        AdvanceToNext();
                    else
                        return container.Parent;
                    break;
                case MarkdownNodeKind.CodeBlock:
                    if (
                        _indent < CodeIndent
                        && At(_next) == container.Fence
                        && Scanner.FenceEnd(Rest(_next)) >= container.FenceLength
                    )
                    {
                        _current = Close(container);
                        return null;
                    }

                    for (int i = container.FenceIndent; i > 0 && Characters.IsSpaceOrTab(At(_offset)); i--)
                        AdvanceColumns(1);
                    break;
                case MarkdownNodeKind.HtmlBlock:
                    if (_isBlank && container.HtmlKind >= 6)
                        return container.Parent;
                    break;
                case MarkdownNodeKind.Paragraph:
                    if (_isBlank)
                        return container.Parent;
                    break;
                case MarkdownNodeKind.Table:
                    if (TableRow.Read(Rest(_next)) is null)
                        return container.Parent;
                    break;
                default:
                    return container.Parent;
            }
        }

        isAllMatched = true;
        return container;
    }

    /// <returns>Whether text of the line is left; not after a row of a table.</returns>
    private bool OpenBlocks(ref Block container, bool isAllMatched)
    {
        bool mayBeLazy = _current.Node.Kind is MarkdownNodeKind.Paragraph;
        while (container.Node.Kind is not (MarkdownNodeKind.CodeBlock or MarkdownNodeKind.HtmlBlock))
        {
            FindNext();
            MarkdownNodeKind kind = container.Node.Kind;
            bool isIndented = _indent >= CodeIndent;
            ReadOnlySpan<char> rest = isIndented ? default : Rest(_next);
            int length;
            if (isIndented)
            {
                if (mayBeLazy || _isBlank)
                    break;
                AdvanceColumns(CodeIndent);
                container = Add(container, MarkdownNodeKind.CodeBlock);
            }
            else if (At(_next) == '>')
            {
                Advance(_next + 1 - _offset);
                SkipSpaceOrTab();
                container = Add(container, MarkdownNodeKind.Quote);
            }
            else if ((length = Scanner.HeadingStart(rest)) > 0)
            {
                container = Add(container, MarkdownNodeKind.Heading);
                container.Node.Level = rest.IndexOfAnyExcept('#') is var level && level < 0 ? rest.Length : level;
                Advance(_next + length - _offset);
            }
            else if ((length = Scanner.FenceStart(rest)) > 0)
            {
                container = Add(container, MarkdownNodeKind.CodeBlock);
                container.Fence = rest[0];
                container.FenceLength = length;
                container.FenceIndent = _next - _offset;
                Advance(_next + length - _offset);
            }
            else if (
                (length = Scanner.HtmlBlockStart(rest)) > 0
                || (kind is not MarkdownNodeKind.Paragraph && !mayBeLazy && Scanner.IsHtmlTagLine(rest) && (length = 7) > 0)
            )
            {
                container = Add(container, MarkdownNodeKind.HtmlBlock);
                container.HtmlKind = length;
            }
            else if (kind is MarkdownNodeKind.Paragraph && (length = Scanner.HeadingLine(rest)) > 0)
            {
                if (ReadReferences())
                {
                    container.Node.Kind = MarkdownNodeKind.Heading;
                    container.Node.Level = length;
                    container.IsUnderlined = true;
                    Advance(_length - 1 - _offset);
                }
            }
            else if ((kind is not MarkdownNodeKind.Paragraph || isAllMatched) && _noRuleBefore <= _next && IsRule())
            {
                container = Add(container, MarkdownNodeKind.Rule);
                Advance(_length - 1 - _offset);
            }
            else if (ReadMarker(kind is MarkdownNodeKind.Paragraph) is { } marker)
            {
                container = AddItem(container, marker, out bool isTask);
                if (isTask)
                    break;
            }
            else if (_options.UseGitHubExtensions && kind is MarkdownNodeKind.Paragraph)
            {
                return !OpenTable(container, rest);
            }
            else if (kind is MarkdownNodeKind.Table && !_isBlank)
            {
                return !AddRow(container, rest);
            }
            else
            {
                break;
            }

            if (container.TakesLines)
                break;
            mayBeLazy = false;
        }

        return true;
    }

    private bool IsRule()
    {
        int at = _next;
        char mark = At(at);
        if (mark is '*' or '_' or '-')
        {
            int count = 1;
            char c;
            while ((c = At(++at)) == mark || Characters.IsSpaceOrTab(c))
                count += c == mark ? 1 : 0;
            if (count >= 3 && c == '\n')
                return true;
        }

        _noRuleBefore = at;
        return false;
    }

    private Marker? ReadMarker(bool endsParagraph)
    {
        int at = _next;
        char mark = At(at);
        int number = 0;
        if (mark is '*' or '-' or '+')
        {
            at++;
        }
        else if (char.IsAsciiDigit(mark))
        {
            for (; at < _next + 9 && char.IsAsciiDigit(At(at)); at++)
                number = (number * 10) + At(at) - '0';
            if (endsParagraph && number != 1)
                return null;
            mark = At(at++);
            if (mark is not ('.' or ')'))
                return null;
        }
        else
        {
            return null;
        }

        if (!Characters.IsSpace(At(at)) || (endsParagraph && Rest(at).Trim(" \t").IsEmpty))
            return null;
        return new Marker(mark, number, at - _next);
    }

    private Block AddItem(Block container, Marker marker, out bool isTask)
    {
        Advance(_next + marker.Length - _offset);
        (bool isInTab, int offset, int column) = (_isInTab, _offset, _column);
        while (_column - column <= 5 && Characters.IsSpaceOrTab(At(_offset)))
            AdvanceColumns(1);
        int spaces = _column - column;
        if (spaces is >= 5 or < 1 || At(_offset) == '\n')
        {
            (_isInTab, _offset, _column) = (isInTab, offset, column);
            if (spaces > 0)
                AdvanceColumns(1);
            spaces = 1;
        }

        if (container.Node.Kind is not MarkdownNodeKind.List || container.Marker != marker.Mark)
        {
            container = Add(container, MarkdownNodeKind.List);
            container.Marker = marker.Mark;
            container.Node.IsOrdered = marker.Mark is '.' or ')';
            container.Node.Start = marker.Number;
        }

        container = Add(container, MarkdownNodeKind.ListItem);
        container.ContentIndent = _indent + marker.Length + spaces;
        ReadOnlySpan<char> rest = Rest(_offset);
        isTask =
            _options.UseGitHubExtensions
            && rest is ['[', ' ' or 'x' or 'X', ']', ..]
            && rest.Length > 3
            && Characters.IsSpace(rest[3]);
        if (isTask)
        {
            container.Node.IsChecked = rest[1] != ' ';
            Advance(3);
        }

        return container;
    }

    private void CloseUntil(Block matched, Block container)
    {
        while (_current != matched)
            _current = Close(_current);
        _current = container;
        for (Block? block = container; block is not null; block = block.Parent)
            block.IsLastLineBlank = false;
    }

    private void AddText(Block container, Block matched)
    {
        FindNext();
        if (_isBlank && container.LastChild is { } last)
            last.IsLastLineBlank = true;

        // Blank lines of a fenced block and the one that begins an item do not make a list loose.
        container.IsLastLineBlank =
            _isBlank
            && container.Node.Kind
                is not (MarkdownNodeKind.Quote or MarkdownNodeKind.Heading or MarkdownNodeKind.Rule or MarkdownNodeKind.Table)
            && container.FenceLength == 0
            && !(container.Node.Kind is MarkdownNodeKind.ListItem && container.LastChild is null && container.Node.Line == _line);
        for (Block? parent = container.Parent; parent is not null; parent = parent.Parent)
            parent.IsLastLineBlank = false;

        // A line that goes on with a paragraph need not repeat the marks of the blocks around it.
        if (_current != matched && container == matched && !_isBlank && _current.Node.Kind is MarkdownNodeKind.Paragraph)
        {
            AddLine();
            return;
        }

        while (_current != matched)
            _current = Close(_current);
        if (container.Node.Kind is MarkdownNodeKind.CodeBlock)
        {
            AddLine();
        }
        else if (container.Node.Kind is MarkdownNodeKind.HtmlBlock)
        {
            AddLine();
            if (Scanner.IsHtmlBlockEnd(Rest(_next), container.HtmlKind))
            {
                MarkdownNode html = container.Node;
                container = Close(container);
                html.EndLine = _line;
            }
        }
        else if (!_isBlank)
        {
            if (!container.TakesLines)
                container = Add(container, MarkdownNodeKind.Paragraph);
            else if (container.Node.Kind is MarkdownNodeKind.Heading && !container.IsUnderlined)
                CutClosingMarks();
            AdvanceToNext();
            AddLine();
        }

        _current = container;
    }

    private void CutClosingMarks()
    {
        ReadOnlySpan<char> line = _text.AsSpan(_start, Math.Max(0, _length - 1)).TrimEnd(" \t\v\f");
        ReadOnlySpan<char> text = line.TrimEnd('#');
        if (text.Length < line.Length && !text.IsEmpty && Characters.IsSpaceOrTab(text[^1]))
            line = text.TrimEnd(" \t\v\f");
        _length = line.Length + 1;
    }

    private bool OpenTable(Block container, ReadOnlySpan<char> rest)
    {
        if (container.IsNoTable || !TableRow.IsDelimiter(rest))
            return false;
        string content = _content.ToString();
        int start = content.AsSpan(0, content.Length - 1).LastIndexOf('\n') + 1;
        TableRow? marks = TableRow.Read(rest);
        TableRow? header = TableRow.Read(content.AsSpan(start, content.Length - 1 - start).TrimStart(" \t"));
        if (marks is null || header is null || marks.Cells.Count != header.Cells.Count)
        {
            container.IsNoTable = true;
            return false;
        }

        _content.Length = start;
        if (start > 0 && ReadReferences())
        {
            var paragraph = new MarkdownNode(MarkdownNodeKind.Paragraph) { Line = container.Node.Line, EndLine = _line - 2 };
            container.Node.InsertBefore(paragraph);
            _inlines.Add((paragraph, _content.ToString()));
        }

        _content.Clear();
        container.Node.Kind = MarkdownNodeKind.Table;
        container.Node.Line = _line - 1;
        container.Alignments = [.. marks.Cells.Select(TableRow.AlignmentOf)];
        AddCells(container, header, _line - 1, true);
        return true;
    }

    private bool AddRow(Block table, ReadOnlySpan<char> rest)
    {
        // A short file may otherwise have rows with very many empty cells.
        if (_emptyCells > Math.Max(TableRow.EmptyCells, _text.Length) || TableRow.Read(rest) is not { } row)
            return false;
        AddCells(table, row, _line, false);
        return true;
    }

    private void AddCells(Block table, TableRow row, int line, bool isHeader)
    {
        MarkdownAlignment[] alignments = table.Alignments!;
        var node = new MarkdownNode(MarkdownNodeKind.TableRow)
        {
            Line = line,
            EndLine = line,
            IsHeader = isHeader,
        };
        table.Node.Append(node);
        _emptyCells += Math.Max(0, alignments.Length - row.Cells.Count);
        for (int i = 0; i < alignments.Length; i++)
        {
            var cell = new MarkdownNode(MarkdownNodeKind.TableCell)
            {
                Line = line,
                EndLine = line,
                IsHeader = isHeader,
                Alignment = alignments[i],
            };
            node.Append(cell);
            if (i < row.Cells.Count)
                _inlines.Add((cell, row.Cells[i]));
        }
    }

    private Block Add(Block parent, MarkdownNodeKind kind)
    {
        while (!parent.CanHold(kind))
            parent = Close(parent);
        var child = new Block(kind) { Parent = parent };
        child.Node.Line = child.Node.EndLine = _line;
        parent.Append(child);
        return child;
    }

    /// <returns>The block around it.</returns>
    private Block Close(Block block)
    {
        MarkdownNode node = block.Node;
        block.IsOpen = false;
        node.EndLine =
            _isOver || block.FenceLength > 0 || block.IsUnderlined || node.Kind is MarkdownNodeKind.Document
                ? Math.Max(_line, node.Line)
                : _line - 1;
        switch (node.Kind)
        {
            case MarkdownNodeKind.Paragraph:
                if (ReadReferences())
                    _inlines.Add((node, _content.ToString()));
                else
                    block.Remove();
                break;
            case MarkdownNodeKind.Heading:
                _inlines.Add((node, _content.ToString()));
                break;
            case MarkdownNodeKind.HtmlBlock:
                node.Text = _content.ToString();
                break;
            case MarkdownNodeKind.CodeBlock:
                CloseCode(block);
                break;
            case MarkdownNodeKind.List:
                node.IsTight = !block.IsLoose();
                node.EndLine = node.LastChild!.EndLine;
                return block.Parent!;
            case MarkdownNodeKind.ListItem:
                // The empty lines after an item are not of it.
                node.EndLine = node.LastChild?.EndLine ?? node.Line;
                return block.Parent!;
            default:
                return block.Parent!;
        }

        _content.Clear();
        return block.Parent!;
    }

    private void CloseCode(Block block)
    {
        string content = _content.ToString();
        if (block.FenceLength == 0)
        {
            ReadOnlySpan<char> code = content.AsSpan().TrimEnd(" \t\n");
            int end = content.AsSpan(code.Length).IndexOf('\n');
            block.Node.Text = code.IsEmpty ? "\n" : content[..(code.Length + end + 1)];
            return;
        }

        int first = content.IndexOf('\n', StringComparison.Ordinal);
        string info = Characters.UnescapeAll(content.AsSpan(0, Math.Max(0, first)).Trim(" \t\v\f"));
        block.Node.Info = info.Length == 0 ? null : info;
        block.Node.Text = content[(first + 1)..];
    }

    /// <summary>Takes the definitions of references from the start of a paragraph.</summary>
    /// <returns>Whether text is left.</returns>
    private bool ReadReferences()
    {
        if (_content.Length > 0 && _content[0] == '[')
        {
            string content = _content.ToString();
            int at = 0;
            while (at < content.Length && content[at] == '[' && _references.ReadDefinition(content, at) is > 0 and var end)
                at = end;
            _content.Remove(0, at);
        }

        for (int i = 0; i < _content.Length; i++)
        {
            if (!(_content[i] is ' ' or '\t'))
                return _content[i] != '\n';
        }

        return false;
    }

    private readonly record struct Marker(char Mark, int Number, int Length);

    /// <summary>A block while it is read.</summary>
    private sealed class Block(MarkdownNodeKind kind)
    {
        internal MarkdownNode Node { get; } = new(kind);

        internal Block? Parent { get; init; }

        internal Block? LastChild { get; private set; }

        internal Block? FirstChild { get; private set; }

        internal Block? Previous { get; private set; }

        internal Block? Next { get; private set; }

        internal Block? LastOpen => LastChild is { IsOpen: true } ? LastChild : null;

        internal bool IsOpen { get; set; } = true;

        internal bool IsLastLineBlank { get; set; }

        /// <summary>Of a list: whether the line before was blank.</summary>
        internal bool IsAfterBlankLine { get; set; }

        /// <summary>Whether it was asked already how the block ends.</summary>
        internal bool IsEndKnown { get; private set; }

        internal char Marker { get; set; }

        internal int ContentIndent { get; set; }

        internal char Fence { get; set; }

        internal int FenceLength { get; set; }

        internal int FenceIndent { get; set; }

        internal int HtmlKind { get; set; }

        internal bool IsUnderlined { get; set; }

        internal bool IsNoTable { get; set; }

        internal MarkdownAlignment[]? Alignments { get; set; }

        internal bool TakesLines =>
            Node.Kind is MarkdownNodeKind.Paragraph or MarkdownNodeKind.Heading or MarkdownNodeKind.CodeBlock;

        internal void Append(Block child)
        {
            Node.Append(child.Node);
            child.Previous = LastChild;
            if (LastChild is null)
                FirstChild = child;
            else
                LastChild.Next = child;
            LastChild = child;
        }

        internal void Remove()
        {
            Node.Remove();
            if (Previous is null)
                Parent!.FirstChild = Next;
            else
                Previous.Next = Next;
            if (Next is null)
                Parent!.LastChild = Previous;
            else
                Next.Previous = Previous;
        }

        /// <summary>Of a list: whether a blank line is between two items or two blocks of one.</summary>
        internal bool IsLoose()
        {
            for (Block? item = FirstChild; item is not null; item = item.Next)
            {
                if (item.IsLastLineBlank && item.Next is not null)
                    return true;
                for (Block? child = item.FirstChild; child is not null; child = child.Next)
                {
                    if ((item.Next is not null || child.Next is not null) && child.EndsWithBlankLine())
                        return true;
                }
            }

            return false;
        }

        private bool EndsWithBlankLine()
        {
            Block block = this;
            // Each list asks once more about the lists in it, whose answer does not change.
            while (!block.IsEndKnown)
            {
                block.IsEndKnown = true;
                if (block.Node.Kind is not (MarkdownNodeKind.List or MarkdownNodeKind.ListItem) || block.LastChild is null)
                    break;
                block = block.LastChild;
            }

            return block.IsLastLineBlank;
        }

        internal bool CanHold(MarkdownNodeKind child) =>
            Node.Kind is MarkdownNodeKind.Document or MarkdownNodeKind.Quote or MarkdownNodeKind.ListItem
            || (Node.Kind is MarkdownNodeKind.List && child is MarkdownNodeKind.ListItem);
    }
}
