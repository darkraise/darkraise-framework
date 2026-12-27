using System.Globalization;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Presentation;

/// <summary>Writes a new PowerPoint file.</summary>
internal sealed class SlideShowWriter
{
    internal const string Main = "ppt/presentation.xml";
    private const string TableSpace = "http://schemas.openxmlformats.org/drawingml/2006/table";

    // The table that PowerPoint makes when nobody says how it looks, "Medium Style 2 - Accent 1". It knows it by this name.
    private const string TableStyle = "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}";
    private const int MaxPlaces = 100_000;

    private readonly PackageWriter _package;
    private readonly SlideShow _show;
    private readonly SlideDesign _design;

    private SlideShowWriter(PackageWriter package, SlideShow show) =>
        (_package, _show, _design) = (package, show, new SlideDesign(package, show.Width, show.Height));

    internal static void Write(SlideShow show, Stream stream)
    {
        using var package = new PackageWriter(stream);
        new SlideShowWriter(package, show).Write();
        package.Finish(show.Properties);
    }

    private static string SlidePath(int index) => $"ppt/slides/slide{index + 1}.xml";

    private void Write()
    {
        _package.Relate("", "officeDocument", Main);
        bool hasNotes = _show.Slides.Any(slide => slide.Notes.Count > 0);
        _design.Write(hasNotes);
        using (PartWriter xml = SlideDesign.Open(_package, Main, "presentation", "presentation.main"))
        {
            xml.Start("sldMasterIdLst").Start("sldMasterId").Set("id", 2147483648);
            xml.Set("r:id", _package.Relate(Main, "slideMaster", SlideDesign.Master)).End().End();
            if (hasNotes)
                xml.Start("notesMasterIdLst")
                    .Start("notesMasterId")
                    .Set("r:id", _package.Relate(Main, "notesMaster", SlideDesign.NotesMaster))
                    .End()
                    .End();
            if (_show.Slides.Count > 0)
            {
                xml.Start("sldIdLst");
                for (int i = 0; i < _show.Slides.Count; i++)
                    xml.Start("sldId").Set("id", 256 + i).Set("r:id", _package.Relate(Main, "slide", SlidePath(i))).End();
                xml.End();
            }

            xml.Start("sldSz").Set("cx", Side(_show.Width)).Set("cy", Side(_show.Height)).End();
            xml.Start("notesSz").Set("cx", 6858000).Set("cy", 9144000).End();
        }

        for (int i = 0; i < _show.Slides.Count; i++)
            WriteSlide(_show.Slides[i], i);
    }

    private static long Side(double points) => (long)Math.Round(points * SlideFrame.UnitsPerPoint);

    private void WriteSlide(Slide slide, int index)
    {
        string path = SlidePath(index);
        bool HasKind(SlideTextKind kind) => slide.Shapes.Any(shape => shape is SlideText text && text.Kind == kind);
        SlideLayoutKind layout =
            HasKind(SlideTextKind.Subtitle) ? SlideLayoutKind.Title
            : HasKind(SlideTextKind.Title) || HasKind(SlideTextKind.Body) ? SlideLayoutKind.Content
            : SlideLayoutKind.Blank;
        _package.Relate(path, "slideLayout", SlideDesign.LayoutPath(layout));
        using (PartWriter xml = SlideDesign.Open(_package, path, "sld", "slide"))
        {
            if (slide.IsHidden)
                xml.Set("show", 0);
            xml.Start("cSld");
            SlideDesign.StartTree(xml);
            var part = new Part(this, xml, path, layout);
            foreach (SlideShape shape in slide.Shapes)
                part.Write(shape);
            xml.End().End();
            SlideDesign.WriteColors(xml);
        }

        if (slide.Notes.Count > 0)
            WriteNotes(slide, path, $"ppt/notesSlides/notesSlide{index + 1}.xml");
    }

    private void WriteNotes(Slide slide, string slidePath, string path)
    {
        _package.Relate(slidePath, "notesSlide", path);
        _package.Relate(path, "notesMaster", SlideDesign.NotesMaster);
        _package.Relate(path, "slide", slidePath);
        using PartWriter xml = SlideDesign.Open(_package, path, "notes", "notesSlide");
        xml.Start("cSld");
        SlideDesign.StartTree(xml);
        var part = new Part(this, xml, path, SlideLayoutKind.Blank);
        part.StartText("Slide", null, "sldImg", 2, null);
        xml.End();
        part.StartText("Notes", null, "body", 3, null);
        part.WriteBody("txBody", slide.Notes, SlideBullet.None);
        xml.End().End().End();
        SlideDesign.WriteColors(xml);
    }

    /// <summary>Writes the shapes of one slide.</summary>
    private sealed class Part(SlideShowWriter writer, PartWriter xml, string path, SlideLayoutKind layout)
    {
        private int _lastId = 1;
        private int _bodies;
        private int _footers;
        private bool _hasTitle;

        internal void Write(SlideShape shape)
        {
            switch (shape)
            {
                case SlideText text:
                    WriteText(text);
                    break;
                case SlidePicture picture:
                    WritePicture(picture);
                    break;
                case SlideTable { Rows.Count: > 0 } table:
                    WriteTable(table);
                    break;
            }
        }

        private void StartShape(string part, string name, string? description, string? link = null)
        {
            int id = ++_lastId;
            xml.Start(part).Start("cNvPr").Set("id", id).Set("name", name.Length > 0 ? name : $"Shape {id}");
            xml.Set("descr", description);
            WriteLink(link);
            xml.End();
        }

        /// <summary>Begins a shape with a text, up to its text.</summary>
        internal void StartText(string name, string? description, string? type, int index, SlideBox? box)
        {
            xml.Start("sp");
            StartShape("nvSpPr", name, description);
            xml.Start("cNvSpPr");
            if (type is null && index == 0)
                xml.Set("txBox", 1);
            else
                xml.Start("a:spLocks").Set("noGrp", 1).End();
            xml.End().Start("nvPr");
            if (type is not null || index > 0)
            {
                xml.Start("ph").Set("type", type);
                if (index > 0)
                    xml.Set("idx", index);
                xml.End();
            }

            xml.End().End().Start("spPr");
            if (box is { } place)
            {
                SlideDesign.WriteBox(xml, place);
                xml.Start("a:prstGeom").Set("prst", "rect").Start("a:avLst").End().End();
            }

            xml.End();
        }

        private void WriteText(SlideText text)
        {
            (string? type, int index) = text.Kind switch
            {
                // A slide has one title.
                SlideTextKind.Title when !_hasTitle => (layout is SlideLayoutKind.Title ? "ctrTitle" : "title", 0),
                SlideTextKind.Subtitle when _bodies++ == 0 => ("subTitle", 1),
                SlideTextKind.Body => _bodies++ == 0 && layout is SlideLayoutKind.Content ? (null, 1) : ("body", 20 + _bodies),
                SlideTextKind.Footer => ("ftr", 10000 + _footers++),
                _ => ((string?)null, 0),
            };
            _hasTitle |= text.Kind is SlideTextKind.Title;
            bool isHolder = type is not null || index > 0;
            SlideBox? box =
                text.Box != default ? text.Box
                : isHolder && index <= 1 ? null
                : writer._design.Body;
            StartText(text.Name, text.Description, type, index, box);
            WriteBody("txBody", text.Paragraphs, isHolder && text.Kind is SlideTextKind.Body ? SlideBullet.Mark : null);
            xml.End();
        }

        /// <summary>Writes paragraphs.</summary>
        /// <param name="name">The element.</param>
        /// <param name="paragraphs">The paragraphs.</param>
        /// <param name="usual">What stands before a paragraph that says nothing; null when that is not known.</param>
        internal void WriteBody(string name, IList<SlideParagraph> paragraphs, SlideBullet? usual)
        {
            xml.Start(name).Start("a:bodyPr").End().Start("a:lstStyle").End();
            foreach (SlideParagraph paragraph in paragraphs)
            {
                xml.Start("a:p").Start("a:pPr");
                if (paragraph.Level > 0)
                    xml.Set("lvl", paragraph.Level);
                if (paragraph.Bullet != usual)
                    SlideDesign.WriteBullet(xml, paragraph.Bullet, paragraph.Level);
                xml.End();
                foreach (SlideRun run in paragraph.Runs)
                    WriteRun(run);
                xml.End();
            }

            if (paragraphs.Count == 0)
                xml.Start("a:p").End();
            xml.End();
        }

        private void WriteRun(SlideRun run)
        {
            string[] lines = run.Text.ReplaceLineEndings("\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    xml.Start("a:br").End();
                if (lines[i].Length == 0)
                    continue;
                xml.Start("a:r").Start("a:rPr").Set("lang", "en-US");
                if (run.Size is > 0 and var size)
                    xml.Set("sz", (long)Math.Clamp(Math.Round(size * 100), 100, 400000));
                if (run.IsBold is { } isBold)
                    xml.Set("b", isBold ? 1 : 0);
                if (run.IsItalic is { } isItalic)
                    xml.Set("i", isItalic ? 1 : 0);
                if (run.IsUnderlined)
                    xml.Set("u", "sng");
                if (run.IsStruck)
                    xml.Set("strike", "sngStrike");
                WriteLink(run.Link);
                xml.End().Start("a:t").Text(lines[i]).End().End();
            }
        }

        private void WriteLink(string? link)
        {
            const string Slide = "#slide-";
            if (string.IsNullOrEmpty(link))
                return;
            if (link.StartsWith(Slide, StringComparison.Ordinal))
            {
                if (
                    int.TryParse(link.AsSpan(Slide.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                    && number >= 1
                    && number <= writer._show.Slides.Count
                )
                    xml.Start("a:hlinkClick")
                        .Set("r:id", writer._package.Relate(path, "slide", SlidePath(number - 1)))
                        .Set("action", "ppaction://hlinksldjump")
                        .End();
            }
            else if (OfficeAddress.Clean(link) is { } address)
                xml.Start("a:hlinkClick").Set("r:id", writer._package.Relate(path, "hyperlink", address, isExternal: true)).End();
        }

        private void WritePicture(SlidePicture picture)
        {
            string id = writer._package.AddImage("ppt/media", path, picture.Image);
            xml.Start("pic");
            StartShape("nvPicPr", picture.Name, picture.Description, picture.Link);
            xml.Start("cNvPicPr").Start("a:picLocks").Set("noChangeAspect", 1).End().End().Start("nvPr").End().End();
            xml.Start("blipFill").Start("a:blip").Set(picture.Address is null ? "r:embed" : "r:link", id).End();
            xml.Start("a:stretch").Start("a:fillRect").End().End().End().Start("spPr");
            SlideDesign.WriteBox(xml, picture.Box);
            xml.Start("a:prstGeom").Set("prst", "rect").Start("a:avLst").End().End().End().End();
        }

        private void WriteTable(SlideTable table)
        {
            OfficeGrid<SlideCell> grid = OfficeGrid<SlideCell>.Of(
                table.Rows.Select(row => (row, 0)),
                cell => (cell.ColumnSpan, cell.RowSpan)
            );
            int columns = Math.Max(grid.Columns, 1),
                rows = grid.Rows.Count;
            // Each place is written, also those that a cell covers.
            if ((long)columns * rows > MaxPlaces)
                throw new InvalidOperationException($"A table on a slide has more than {MaxPlaces} places.");
            SlideBox box = table.Box.Width > 0 ? table.Box : writer._design.Body with { Height = 0 };
            xml.Start("graphicFrame");
            StartShape("nvGraphicFramePr", table.Name, table.Description);
            xml.Start("cNvGraphicFramePr").Start("a:graphicFrameLocks").Set("noGrp", 1).End().End().Start("nvPr").End().End();
            double height = Math.Max(box.Height / rows, 20);
            SlideDesign.WriteBox(xml, box with { Height = height * rows }, "xfrm");
            xml.Start("a:graphic").Start("a:graphicData").Set("uri", TableSpace).Start("a:tbl").Start("a:tblPr");
            xml.Set("firstRow", table.HasHeader ? 1 : 0).Set("bandRow", 1).Element("a:tableStyleId", TableStyle).End();
            xml.Start("a:tblGrid");
            for (int i = 0; i < columns; i++)
                xml.Start("a:gridCol").Set("w", Side(box.Width / columns)).End();
            xml.End();
            for (int row = 0; row < rows; row++)
            {
                xml.Start("a:tr").Set("h", Side(height));
                int column = 0;
                foreach (OfficeGrid<SlideCell>.Place place in grid.Rows[row])
                {
                    for (; column < place.Column; column++)
                        WriteCell(null, 1, 1, false, false);
                    int left = Math.Clamp(place.Cell.RowSpan, 1, rows - row);
                    for (; column < place.End; column++)
                        WriteCell(place.Cell, place.Width, left, column > place.Column, place.IsContinued);
                }

                for (; column < columns; column++)
                    WriteCell(null, 1, 1, false, false);
                xml.End();
            }

            xml.End().End().End().End();
        }

        private void WriteCell(SlideCell? cell, int width, int height, bool isBeside, bool isBelow)
        {
            xml.Start("a:tc");
            if (height > 1 && !isBelow)
                xml.Set("rowSpan", height);
            if (width > 1 && !isBeside)
                xml.Set("gridSpan", width);
            if (isBeside)
                xml.Set("hMerge", 1);
            if (isBelow)
                xml.Set("vMerge", 1);
            WriteBody("a:txBody", isBeside || isBelow || cell is null ? [] : cell.Paragraphs, null);
            xml.Start("a:tcPr").End().End();
        }
    }
}
