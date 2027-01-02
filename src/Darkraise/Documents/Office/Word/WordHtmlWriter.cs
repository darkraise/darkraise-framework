namespace Darkraise.Documents.Office.Word;

/// <summary>Writes a document as the HTML of a page's body: what its parts are, not how they look.</summary>
internal sealed class WordHtmlWriter(Func<WordPicture, string?>? addressOf)
{
    // A page may use names for things of its own, which a document must not take.
    private const string BookmarkPrefix = "bookmark-";

    private readonly OfficeHtml _html = new();
    private readonly List<WordNote> _notes = [];
    private readonly Dictionary<WordNote, int> _numbers = [];

    internal string Write(WordDocument document)
    {
        WriteBlocks(document.Blocks, false);
        if (_notes.Count > 0)
        {
            bool isListTurned = StartsRightToLeft(_notes[0].Blocks);
            _html.Tag("<ol");
            WriteDirection(isListTurned, false);
            _html.Tag(">\n");
            // Notes may have notes of their own.
            for (int i = 0; i < _notes.Count; i++)
            {
                bool isTurned = StartsRightToLeft(_notes[i].Blocks);
                _html.Tag("<li").Attribute("id", $"note-{i + 1}");
                WriteDirection(isTurned, isListTurned);
                _html.Tag(">");
                WriteBlocks(_notes[i].Blocks, isTurned);
                _html.Tag("<a").Attribute("href", $"#mark-{i + 1}").Tag(">↑</a></li>\n");
            }

            _html.Tag("</ol>\n");
        }

        return _html.ToString();
    }

    private static bool StartsRightToLeft(IList<WordBlock> blocks) => blocks is [WordParagraph { IsRightToLeft: true }, ..];

    // Each block has a direction of its own in the document, and in HTML that of what it stands in unless it says another.
    private void WriteDirection(bool isRightToLeft, bool around)
    {
        if (isRightToLeft != around)
            _html.Attribute("dir", isRightToLeft ? "rtl" : "ltr");
    }

    private void WriteBlocks(IList<WordBlock> blocks, bool around)
    {
        // The lists that are open, each inside an item of the one before, with the directions of the list and of its item.
        var lists = new Stack<(WordListItem First, bool IsRightToLeft, bool IsItemRightToLeft)>();
        foreach (WordBlock block in blocks)
        {
            if (block is WordTable table)
            {
                CloseLists(0);
                WriteTable(table, around);
                continue;
            }

            var paragraph = (WordParagraph)block;
            if (paragraph.ListItem is { } item && paragraph.HeadingLevel == 0)
                BeginItem(item, paragraph.IsRightToLeft);
            else
                CloseLists(0);
            WriteParagraph(paragraph, lists.Count > 0, around);
        }

        CloseLists(0);

        void CloseLists(int left)
        {
            while (lists.Count > left)
                _html.Tag(lists.Pop().First.IsOrdered ? "</li>\n</ol>\n" : "</li>\n</ul>\n");
        }

        void BeginItem(WordListItem item, bool isRightToLeft)
        {
            while (lists.TryPeek(out var open) && open.First.Level > item.Level)
                CloseLists(lists.Count - 1);
            if (lists.TryPeek(out var same) && same.First.Level == item.Level)
            {
                if (same.First.IsOrdered == item.IsOrdered && same.First.ListId == item.ListId)
                {
                    _html.Tag("</li>\n<li");
                    WriteDirection(isRightToLeft, same.IsRightToLeft);
                    _html.Tag(">");
                    lists.Push(lists.Pop() with { IsItemRightToLeft = isRightToLeft });
                    return;
                }

                CloseLists(lists.Count - 1);
            }

            _html.Tag(item.IsOrdered ? "<ol" : "<ul");
            if (item.IsOrdered && item.Number != 1)
                _html.Attribute("start", item.Number);
            WriteDirection(isRightToLeft, lists.TryPeek(out var outer) ? outer.IsItemRightToLeft : around);
            _html.Tag(">\n<li>");
            lists.Push((item, isRightToLeft, isRightToLeft));
        }
    }

    private void WriteParagraph(WordParagraph paragraph, bool isItem, bool around)
    {
        if (paragraph.Inlines.Count == 0 && paragraph.Bookmarks.Count == 0)
            return;
        string tag = paragraph.HeadingLevel > 0 ? $"h{Math.Min(paragraph.HeadingLevel, 6)}" : "p";
        if (!isItem)
        {
            _html.Tag("<").Tag(tag);
            WriteDirection(paragraph.IsRightToLeft, around);
            _html.Tag(">");
        }

        foreach (string name in paragraph.Bookmarks)
            _html.Tag("<a").Attribute("id", BookmarkPrefix + name).Tag("></a>");
        string? link = null;
        bool isLinked = false;
        foreach (WordInline inline in paragraph.Inlines)
        {
            if (inline.Link != link)
            {
                if (isLinked)
                    _html.Tag("</a>");
                link = inline.Link;
                isLinked = _html.BeginLink(link?.StartsWith('#') == true ? $"#{BookmarkPrefix}{link.AsSpan(1)}" : link);
            }

            WriteInline(inline, isLinked);
        }

        if (isLinked)
            _html.Tag("</a>");
        if (!isItem)
            _html.Tag("</").Tag(tag).Tag(">\n");
    }

    private void WriteInline(WordInline inline, bool isLinked)
    {
        switch (inline)
        {
            case WordText { IsHidden: false } text:
                WriteText(text, isLinked);
                break;
            case WordBreak { Kind: WordBreakKind.Line }:
                _html.Tag("<br>");
                break;
            case WordPicture picture:
                _html.Picture(
                    addressOf is null ? _html.Embed(picture.Image) : addressOf(picture),
                    picture.Description,
                    picture.Width,
                    picture.Height
                );
                break;
            case WordNoteMark { Note: { Kind: not WordNoteKind.Comment } note }:
                bool isNew = _numbers.TryAdd(note, _notes.Count + 1);
                int number = _numbers[note];
                if (isNew)
                    _notes.Add(note);
                _html.Tag("<sup");
                if (isNew)
                    _html.Attribute("id", $"mark-{number}");
                _html.Tag(">");
                // A link cannot hold another.
                if (!isLinked)
                    _html.Tag("<a").Attribute("href", $"#note-{number}").Tag(">");
                _html.Text($"[{number}]").Tag(isLinked ? "</sup>" : "</a></sup>");
                break;
        }
    }

    private void WriteText(WordText text, bool isLinked)
    {
        ReadOnlySpan<(bool IsSet, string Tag)> looks =
        [
            (text.IsBold, "strong"),
            (text.IsItalic, "em"),
            (text.IsUnderlined && !isLinked, "u"),
            (text.IsStruck, "s"),
            (text.Position is WordPosition.Superscript, "sup"),
            (text.Position is WordPosition.Subscript, "sub"),
        ];
        foreach ((bool isSet, string tag) in looks)
        {
            if (isSet)
                _html.Tag("<").Tag(tag).Tag(">");
        }

        _html.Text(text.IsCapitals ? text.Text.ToUpperInvariant() : text.Text);
        for (int i = looks.Length - 1; i >= 0; i--)
        {
            if (looks[i].IsSet)
                _html.Tag("</").Tag(looks[i].Tag).Tag(">");
        }
    }

    private void WriteTable(WordTable table, bool around)
    {
        _html.Tag("<table");
        WriteDirection(table.IsRightToLeft, around);
        _html.Tag(">\n");
        foreach (WordRow row in table.Rows)
        {
            _html.Tag("<tr>");
            if (row.SkippedColumns > 0)
                _html.Tag("<td").Attribute("colspan", row.SkippedColumns).Tag("></td>");
            foreach (WordCell cell in row.Cells)
            {
                _html.Tag(row.IsHeader ? "<th" : "<td");
                if (cell.ColumnSpan > 1)
                    _html.Attribute("colspan", cell.ColumnSpan);
                if (cell.RowSpan > 1)
                    _html.Attribute("rowspan", cell.RowSpan);
                _html.Tag(">");
                WriteBlocks(cell.Blocks, table.IsRightToLeft);
                _html.Tag(row.IsHeader ? "</th>" : "</td>");
            }

            _html.Tag("</tr>\n");
        }

        _html.Tag("</table>\n");
    }
}
