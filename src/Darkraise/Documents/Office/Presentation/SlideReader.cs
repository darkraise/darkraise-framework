using System.Globalization;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Presentation;

/// <summary>Reads a slide.</summary>
internal sealed class SlideReader(OfficePackage package, string path, SlideTemplate template, Dictionary<string, int> numbers)
{
    private readonly Dictionary<string, Relationship> _relationships = package.RelationshipsById(path);
    private readonly Stack<SlideFrame> _groups = new();

    // How many frames there may be: one for each group around the shape that is read.
    private int _depth;

    internal Slide Read()
    {
        var slide = new Slide();
        using (PartReader? xml = package.OpenXml(path))
        {
            if (xml is null)
                return slide;
            slide.IsHidden = !xml.GetSwitch("show", true);
            ReadShapes(xml, slide.Shapes);
        }

        if (_relationships.Values.FirstOrDefault(one => one.Type == "notesSlide" && !one.IsExternal) is { } notes)
            new SlideReader(package, notes.Target, new SlideTemplate(), numbers).ReadNotes(slide.Notes);
        return slide;
    }

    private void ReadNotes(IList<SlideParagraph> notes)
    {
        using PartReader? xml = package.OpenXml(path);
        if (xml is null)
            return;
        var shapes = new List<SlideShape>();
        ReadShapes(xml, shapes);
        // The page of the notes also shows the slide, its number and more.
        foreach (SlideText text in shapes.OfType<SlideText>().Where(text => text.Kind is SlideTextKind.Body))
        {
            foreach (SlideParagraph paragraph in text.Paragraphs)
                notes.Add(paragraph);
        }
    }

    private void ReadShapes(PartReader xml, IList<SlideShape> shapes)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            package.Count();
            switch (xml.Name)
            {
                case "cSld" or "spTree":
                case "AlternateContent" when xml.MoveToAlternative():
                    ReadShapes(xml, shapes);
                    break;
                case "grpSp":
                    int groups = _groups.Count;
                    _depth = groups + 1;
                    ReadShapes(xml, shapes);
                    while (_groups.Count > groups)
                        _groups.Pop();
                    _depth = groups;
                    break;
                case "grpSpPr" when depth > 2:
                    int inner = xml.Depth;
                    SlideFrame? own = null;
                    while (xml.NextChild(inner))
                    {
                        if (xml.Name == "xfrm")
                            own ??= SlideFrame.Read(xml);
                    }

                    // A group has one place; a second list of properties has nothing to say.
                    if (own is { } frame && _groups.Count < _depth)
                        _groups.Push(frame);

                    break;
                case "sp" or "cxnSp" or "pic" or "graphicFrame":
                    ReadShape(xml, shapes);
                    break;
            }
        }
    }

    private void ReadShape(PartReader xml, IList<SlideShape> shapes)
    {
        string name = "";
        string? description = null,
            link = null;
        (string Type, int Index)? place = null;
        SlideBox? box = null;
        SlideText? text = null;
        SlideShape? shape = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "nvSpPr" or "nvPicPr" or "nvGraphicFramePr" or "nvCxnSpPr":
                    int inner = xml.Depth;
                    while (xml.NextChild(inner))
                    {
                        if (xml.Name == "nvPr")
                            place = SlideTemplate.ReadPlace(xml);
                        else if (xml.Name == "cNvPr")
                        {
                            name = xml.Get("name") ?? "";
                            description = xml.Get("descr") is { Length: > 0 } words ? words : null;
                            link = ReadLink(xml);
                        }
                    }

                    break;
                case "spPr":
                    int look = xml.Depth;
                    while (xml.NextChild(look))
                    {
                        if (xml.Name == "xfrm")
                            box = SlideFrame.Read(xml)?.Box;
                    }

                    break;
                case "xfrm":
                    box = SlideFrame.Read(xml)?.Box;
                    break;
                case "txBody":
                    text = new SlideText { Kind = KindOf(place?.Type) };
                    ReadText(xml, text.Paragraphs, place);
                    break;
                case "blipFill":
                    shape = ReadPicture(xml, link);
                    break;
                case "graphic":
                    shape = ReadGraphic(xml);
                    break;
            }
        }

        shape ??= text;
        if (shape is null)
            return;
        shape.Name = name;
        shape.Description = description;
        SlideBox found = box ?? (place is { } at ? template.BoxOf(at.Type, at.Index) : null) ?? default;
        // The innermost group is the first of the stack.
        shape.Box = _groups.Aggregate(found, (inside, group) => group.Place(inside));
        shapes.Add(shape);
    }

    private static SlideTextKind KindOf(string? type) =>
        type switch
        {
            null => SlideTextKind.Box,
            "title" or "ctrTitle" => SlideTextKind.Title,
            "subTitle" => SlideTextKind.Subtitle,
            "dt" or "ftr" or "sldNum" or "hdr" => SlideTextKind.Footer,
            _ => SlideTextKind.Body,
        };

    /// <summary>Reads where a click leads, from the settings of a shape or of a text.</summary>
    private string? ReadLink(PartReader xml)
    {
        string? link = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "hlinkClick" || _relationships.GetValueOrDefault(xml.GetRelation("id") ?? "") is not { } target)
                continue;
            if (target.IsExternal)
                link = target.Target;
            else if (numbers.TryGetValue(target.Target, out int number))
                link = string.Create(CultureInfo.InvariantCulture, $"#slide-{number}");
        }

        return link;
    }

    private SlidePicture? ReadPicture(PartReader xml, string? link)
    {
        SlidePicture? picture = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "blip")
                continue;
            string? id = xml.GetRelation("embed") is { Length: > 0 } inside ? inside : xml.GetRelation("link");
            if (OfficeImage.From(package, _relationships.GetValueOrDefault(id ?? "")) is { } image)
                picture = new SlidePicture(image) { Link = link };
        }

        return picture;
    }

    private SlideShape? ReadGraphic(PartReader xml)
    {
        SlideShape? shape = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            // graphicData
            int inner = xml.Depth;
            while (xml.NextChild(inner))
            {
                if (xml.Name == "tbl")
                    shape = ReadTable(xml);
                // A diagram such as a cycle or a tree: its texts are in a part of their own.
                else if (xml.Name == "relIds" && xml.GetRelation("dm") is { } id)
                    shape = ReadDiagram(_relationships.GetValueOrDefault(id) is { IsExternal: false } data ? data.Target : null);
                // The picture that stands for an embedded file.
                else if (xml.Name == "AlternateContent" && xml.MoveToAlternative())
                {
                    int choice = xml.Depth;
                    while (xml.NextChild(choice))
                        shape = ReadObject(xml) ?? shape;
                }
                else if (xml.Name == "oleObj")
                    shape = ReadObject(xml) ?? shape;
            }
        }

        return shape;
    }

    private SlidePicture? ReadObject(PartReader xml)
    {
        SlidePicture? picture = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "blipFill")
                picture = ReadPicture(xml, null);
            else if (xml.Name is "oleObj" or "pic")
                picture = ReadObject(xml) ?? picture;
        }

        return picture;
    }

    private SlideText? ReadDiagram(string? data)
    {
        using PartReader? xml = package.OpenXml(data);
        if (xml is null)
            return null;
        var text = new SlideText();
        var paragraphs = new List<SlideParagraph>();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "ptLst")
                continue;
            int list = xml.Depth;
            while (xml.NextChild(list))
            {
                // The points between the others have a type.
                if (xml.Name != "pt" || xml.Get("type") is not (null or "node" or "asst"))
                    continue;
                int point = xml.Depth;
                while (xml.NextChild(point))
                {
                    if (xml.Name == "t")
                        ReadText(xml, paragraphs, null);
                }
            }
        }

        foreach (SlideParagraph paragraph in paragraphs.Where(paragraph => paragraph.Runs.Count > 0))
            text.Paragraphs.Add(paragraph);
        return text;
    }

    private SlideTable ReadTable(PartReader xml)
    {
        var table = new SlideTable();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "tblPr")
                table.HasHeader = xml.GetSwitch("firstRow", false);
            if (xml.Name != "tr")
                continue;
            package.Count();
            var row = new List<SlideCell>();
            int inner = xml.Depth;
            while (xml.NextChild(inner))
            {
                if (xml.Name != "tc")
                    continue;
                package.Count();
                bool isCovered = xml.GetSwitch("hMerge", false) || xml.GetSwitch("vMerge", false);
                var cell = new SlideCell
                {
                    ColumnSpan = Math.Clamp(xml.GetNumber("gridSpan") ?? 1, 1, 1000),
                    RowSpan = Math.Clamp(xml.GetNumber("rowSpan") ?? 1, 1, 65534),
                };
                int content = xml.Depth;
                while (xml.NextChild(content))
                {
                    if (xml.Name == "txBody")
                        ReadText(xml, cell.Paragraphs, null);
                }

                if (!isCovered)
                    row.Add(cell);
            }

            table.Rows.Add(row);
        }

        return table;
    }

    private void ReadText(PartReader xml, IList<SlideParagraph> paragraphs, (string Type, int Index)? place)
    {
        SlideBullet?[] own = new SlideBullet?[9];
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "lstStyle")
                own = SlideTemplate.ReadBullets(xml);
            if (xml.Name != "p")
                continue;
            package.Count();
            var paragraph = new SlideParagraph();
            SlideBullet? bullet = null;
            ReadParagraph(xml, paragraph, ref bullet);
            paragraph.Bullet =
                bullet ?? own[paragraph.Level] ?? template.BulletOf(place?.Type, place?.Index ?? 0, paragraph.Level);
            paragraphs.Add(paragraph);
        }
    }

    private void ReadParagraph(PartReader xml, SlideParagraph paragraph, ref SlideBullet? bullet)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "pPr":
                    paragraph.Level = Math.Clamp(xml.GetNumber("lvl") ?? 0, 0, 8);
                    bullet = SlideTemplate.ReadBullet(xml);
                    break;
                case "r" or "fld":
                    ReadRun(xml, paragraph);
                    break;
                case "br":
                    package.Count();
                    paragraph.Runs.Add(new SlideRun("\n"));
                    break;
                case "AlternateContent" when xml.MoveToAlternative():
                    ReadParagraph(xml, paragraph, ref bullet);
                    break;
                // A formula, as the letters and signs it has.
                case "m":
                    package.Count();
                    if (xml.ReadText() is { Length: > 0 } formula)
                        paragraph.Runs.Add(new SlideRun(formula));
                    break;
            }
        }
    }

    private void ReadRun(PartReader xml, SlideParagraph paragraph)
    {
        package.Count();
        var look = new SlideRun("");
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "rPr")
                look = new SlideRun("")
                {
                    IsBold = xml.Get("b") is null ? null : xml.GetSwitch("b", false),
                    IsItalic = xml.Get("i") is null ? null : xml.GetSwitch("i", false),
                    IsUnderlined = xml.GetSwitch("u", false),
                    IsStruck = xml.Get("strike") is "sngStrike" or "dblStrike",
                    Size = xml.GetNumber("sz") is > 0 and var size ? size / 100.0 : null,
                    Link = ReadLink(xml),
                };
            // PowerPoint writes a new line as this character where XML has no element for it.
            else if (xml.Name == "t" && xml.ReadText().Replace("_x000B_", "\n", StringComparison.Ordinal) is { Length: > 0 } text)
                paragraph.Runs.Add(look with { Text = text });
        }
    }
}
