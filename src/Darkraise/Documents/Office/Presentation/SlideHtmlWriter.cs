namespace Darkraise.Documents.Office.Presentation;

/// <summary>Writes slides as the HTML of a page's body: what they say, not where it stands.</summary>
internal sealed class SlideHtmlWriter(Func<SlidePicture, string?>? addressOf)
{
    private readonly OfficeHtml _html = new();

    internal string Write(SlideShow show)
    {
        for (int i = 0; i < show.Slides.Count; i++)
        {
            Slide slide = show.Slides[i];
            _html.Tag("<section").Attribute("id", $"slide-{i + 1}").Tag(">\n");
            foreach (SlideShape shape in SlideShow.InOrder(slide))
                WriteShape(shape);
            if (slide.Notes.Any(paragraph => paragraph.Runs.Count > 0))
            {
                _html.Tag("<aside>\n");
                WriteParagraphs(slide.Notes);
                _html.Tag("</aside>\n");
            }

            _html.Tag("</section>\n");
        }

        return _html.ToString();
    }

    private void WriteShape(SlideShape shape)
    {
        switch (shape)
        {
            case SlideText { Kind: SlideTextKind.Title } title:
                if (title.Paragraphs.All(paragraph => paragraph.Runs.Count == 0))
                    break;
                _html.Tag("<h2>");
                for (int i = 0; i < title.Paragraphs.Count; i++)
                {
                    if (i > 0)
                        _html.Tag("<br>");
                    WriteRuns(title.Paragraphs[i]);
                }

                _html.Tag("</h2>\n");
                break;
            case SlideText text:
                WriteParagraphs(text.Paragraphs);
                break;
            case SlideTable table:
                WriteTable(table);
                break;
            case SlidePicture picture:
                _html.Tag("<p>");
                bool isLinked = _html.BeginLink(picture.Link);
                _html.Picture(
                    addressOf is null ? _html.Embed(picture.Image) : addressOf(picture),
                    picture.Description,
                    picture.Box.Width,
                    picture.Box.Height
                );
                _html.Tag(isLinked ? "</a></p>\n" : "</p>\n");
                break;
        }
    }

    private void WriteParagraphs(IList<SlideParagraph> paragraphs)
    {
        // The lists that are open, each inside an item of the one before.
        var lists = new Stack<(int Level, bool IsNumbered)>();
        foreach (SlideParagraph paragraph in paragraphs)
        {
            if (paragraph.Runs.Count == 0)
                continue;
            if (paragraph.Bullet is SlideBullet.None)
            {
                Close(0);
                _html.Tag("<p>");
                WriteRuns(paragraph);
                _html.Tag("</p>\n");
                continue;
            }

            (int Level, bool IsNumbered) item = (paragraph.Level, paragraph.Bullet is SlideBullet.Number);
            while (lists.TryPeek(out var open) && (open.Level > item.Level || (open.Level == item.Level && open != item)))
                Close(lists.Count - 1);
            if (lists.TryPeek(out var same) && same == item)
                _html.Tag("</li>\n<li>");
            else
            {
                _html.Tag(item.IsNumbered ? "<ol>\n<li>" : "<ul>\n<li>");
                lists.Push(item);
            }

            WriteRuns(paragraph);
        }

        Close(0);

        void Close(int left)
        {
            while (lists.Count > left)
                _html.Tag(lists.Pop().IsNumbered ? "</li>\n</ol>\n" : "</li>\n</ul>\n");
        }
    }

    private void WriteRuns(SlideParagraph paragraph)
    {
        string? link = null;
        bool isLinked = false;
        foreach (SlideRun run in paragraph.Runs)
        {
            if (run.Link != link)
            {
                if (isLinked)
                    _html.Tag("</a>");
                link = run.Link;
                isLinked = _html.BeginLink(link);
            }

            WriteRun(run, isLinked);
        }

        if (isLinked)
            _html.Tag("</a>");
    }

    private void WriteRun(SlideRun run, bool isLinked)
    {
        ReadOnlySpan<(bool IsSet, string Tag)> looks =
        [
            (run.IsBold ?? false, "strong"),
            (run.IsItalic ?? false, "em"),
            (run.IsUnderlined && !isLinked, "u"),
            (run.IsStruck, "s"),
        ];
        foreach ((bool isSet, string tag) in looks)
        {
            if (isSet)
                _html.Tag("<").Tag(tag).Tag(">");
        }

        string[] lines = run.Text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                _html.Tag("<br>");
            _html.Text(lines[i]);
        }

        for (int i = looks.Length - 1; i >= 0; i--)
        {
            if (looks[i].IsSet)
                _html.Tag("</").Tag(looks[i].Tag).Tag(">");
        }
    }

    private void WriteTable(SlideTable table)
    {
        _html.Tag("<table>\n");
        for (int i = 0; i < table.Rows.Count; i++)
        {
            string tag = i == 0 && table.HasHeader ? "th" : "td";
            _html.Tag("<tr>");
            foreach (SlideCell cell in table.Rows[i])
            {
                _html.Tag("<").Tag(tag);
                if (cell.ColumnSpan > 1)
                    _html.Attribute("colspan", cell.ColumnSpan);
                if (cell.RowSpan > 1)
                    _html.Attribute("rowspan", cell.RowSpan);
                _html.Tag(">");
                WriteParagraphs(cell.Paragraphs);
                _html.Tag("</").Tag(tag).Tag(">");
            }

            _html.Tag("</tr>\n");
        }

        _html.Tag("</table>\n");
    }
}
