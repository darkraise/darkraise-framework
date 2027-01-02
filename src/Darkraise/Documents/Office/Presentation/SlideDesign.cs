using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Presentation;

/// <summary>Writes the plain design of a new presentation: colours, fonts, and where the titles and the contents stand.</summary>
internal sealed class SlideDesign(PackageWriter package, double width, double height)
{
    internal const string Master = "ppt/slideMasters/slideMaster1.xml";
    internal const string NotesMaster = "ppt/notesMasters/notesMaster1.xml";
    private const string MediaType = "application/vnd.openxmlformats-officedocument.presentationml.";

    private const string ColorMap =
        "bg1=lt1 tx1=dk1 bg2=lt2 tx2=dk2 accent1=accent1 accent2=accent2 accent3=accent3 accent4=accent4 accent5=accent5 "
        + "accent6=accent6 hlink=hlink folHlink=folHlink";

    private const string Fill = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
    private const string Line = "<a:ln w=\"9525\">" + Fill + "</a:ln>";
    private const string Effect = "<a:effectStyle><a:effectLst/></a:effectStyle>";

    // Each list has three grades, which are the same here.
    private const string Theme =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
        + "<a:theme xmlns:a=\""
        + OfficeNamespaces.Drawing
        + "\" name=\"Plain\"><a:themeElements><a:clrScheme name=\"Plain\">"
        + "<a:dk1><a:srgbClr val=\"000000\"/></a:dk1><a:lt1><a:srgbClr val=\"FFFFFF\"/></a:lt1>"
        + "<a:dk2><a:srgbClr val=\"44546A\"/></a:dk2><a:lt2><a:srgbClr val=\"E7E6E6\"/></a:lt2>"
        + "<a:accent1><a:srgbClr val=\"2F5D8A\"/></a:accent1><a:accent2><a:srgbClr val=\"C55A11\"/></a:accent2>"
        + "<a:accent3><a:srgbClr val=\"7F7F7F\"/></a:accent3><a:accent4><a:srgbClr val=\"BF9000\"/></a:accent4>"
        + "<a:accent5><a:srgbClr val=\"3A7CA5\"/></a:accent5><a:accent6><a:srgbClr val=\"548235\"/></a:accent6>"
        + "<a:hlink><a:srgbClr val=\"0563C1\"/></a:hlink><a:folHlink><a:srgbClr val=\"954F72\"/></a:folHlink></a:clrScheme>"
        + "<a:fontScheme name=\"Plain\"><a:majorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/>"
        + "</a:majorFont><a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont>"
        + "</a:fontScheme><a:fmtScheme name=\"Plain\"><a:fillStyleLst>"
        + Fill
        + Fill
        + Fill
        + "</a:fillStyleLst><a:lnStyleLst>"
        + Line
        + Line
        + Line
        + "</a:lnStyleLst><a:effectStyleLst>"
        + Effect
        + Effect
        + Effect
        + "</a:effectStyleLst><a:bgFillStyleLst>"
        + Fill
        + Fill
        + Fill
        + "</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>";

    private SlideBox Place(double left, double top, double right, double bottom) =>
        new(width * left, height * top, width * (right - left), height * (bottom - top));

    internal SlideBox Title => Place(0.05, 0.05, 0.95, 0.22);

    internal SlideBox Body => Place(0.05, 0.26, 0.95, 0.92);

    internal static string LayoutPath(SlideLayoutKind kind) => $"ppt/slideLayouts/slideLayout{(int)kind + 1}.xml";

    internal void Write(bool hasNotes)
    {
        package.Relate(SlideShowWriter.Main, "slideMaster", Master);
        SlideLayoutKind[] kinds = [SlideLayoutKind.Title, SlideLayoutKind.Content, SlideLayoutKind.Blank];
        foreach (SlideLayoutKind kind in kinds)
        {
            package.Relate(Master, "slideLayout", LayoutPath(kind));
            package.Relate(LayoutPath(kind), "slideMaster", Master);
            WriteLayout(kind);
        }

        WriteMaster(kinds);
        WriteTheme(Master, 1);
        if (!hasNotes)
            return;
        package.Relate(SlideShowWriter.Main, "notesMaster", NotesMaster);
        WriteNotesMaster();
        WriteTheme(NotesMaster, 2);
    }

    internal static PartWriter Open(PackageWriter package, string path, string root, string type) =>
        package.OpenXml(
            path,
            $"{MediaType}{type}+xml",
            root,
            OfficeNamespaces.Slides,
            ("a", OfficeNamespaces.Drawing),
            ("r", OfficeNamespaces.Relations)
        );

    private void WriteTheme(string master, int number)
    {
        string path = $"ppt/theme/theme{number}.xml";
        package.Relate(master, "theme", path);
        using Stream theme = package.Open(path, "application/vnd.openxmlformats-officedocument.theme+xml");
        theme.Write(System.Text.Encoding.UTF8.GetBytes(Theme));
    }

    /// <summary>Begins the list of shapes, which is itself a shape.</summary>
    internal static void StartTree(PartWriter xml)
    {
        xml.Start("spTree").Start("nvGrpSpPr").Start("cNvPr").Set("id", 1).Set("name", "").End();
        xml.Start("cNvGrpSpPr").End().Start("nvPr").End().End().Start("grpSpPr").End();
    }

    internal static void WriteBox(PartWriter xml, SlideBox box, string name = "a:xfrm")
    {
        xml.Start(name).Start("a:off").Set("x", Units(box.Left)).Set("y", Units(box.Top)).End();
        xml.Start("a:ext").Set("cx", Math.Max(Units(box.Width), 0)).Set("cy", Math.Max(Units(box.Height), 0)).End().End();
    }

    private static long Units(double points) => (long)Math.Round(Math.Clamp(points, -1e6, 1e6) * SlideFrame.UnitsPerPoint);

    private static void WriteHolder(PartWriter xml, int id, string name, string? type, int index, SlideBox box, string prompt)
    {
        xml.Start("sp").Start("nvSpPr").Start("cNvPr").Set("id", id).Set("name", name).End();
        xml.Start("cNvSpPr").Start("a:spLocks").Set("noGrp", 1).End().End();
        xml.Start("nvPr").Start("ph").Set("type", type);
        if (index > 0)
            xml.Set("idx", index);
        xml.End().End().End().Start("spPr");
        WriteBox(xml, box);
        xml.Start("a:prstGeom").Set("prst", "rect").Start("a:avLst").End().End().End();
        if (prompt.Length > 0)
        {
            xml.Start("txBody").Start("a:bodyPr").Set("anchor", type is "title" or "ctrTitle" ? "ctr" : "t");
            xml.Start("a:normAutofit").End().End().Start("a:lstStyle").End();
            xml.Start("a:p").Start("a:r").Start("a:t").Text(prompt).End().End().End().End();
        }

        xml.End();
    }

    private void WriteMaster(SlideLayoutKind[] kinds)
    {
        using PartWriter xml = Open(package, Master, "sldMaster", "slideMaster");
        xml.Start("cSld").Start("bg").Start("bgPr").Start("a:solidFill").Start("a:schemeClr").Set("val", "bg1").End().End();
        xml.Start("a:effectLst").End().End().End();
        StartTree(xml);
        WriteHolder(xml, 2, "Title", "title", 0, Title, "Title");
        WriteHolder(xml, 3, "Content", "body", 1, Body, "Content");
        xml.End().End();
        WriteColorMap(xml);
        xml.Start("sldLayoutIdLst");
        for (int i = 0; i < kinds.Length; i++)
            xml.Start("sldLayoutId")
                .Set("id", 2147483649 + i)
                .Set("r:id", package.Relate(Master, "slideLayout", LayoutPath(kinds[i])))
                .End();
        xml.End().Start("txStyles");
        WriteStyles(xml, "titleStyle", 1, _ => 40, false);
        WriteStyles(xml, "bodyStyle", 9, level => Math.Max(28 - 4 * level, 18), true);
        WriteStyles(xml, "otherStyle", 9, _ => 18, false);
        xml.End();
    }

    private static void WriteColorMap(PartWriter xml)
    {
        xml.Start("clrMap");
        foreach (string pair in ColorMap.Split(' '))
            xml.Set(
                pair[..pair.IndexOf('=', StringComparison.Ordinal)],
                pair[(pair.IndexOf('=', StringComparison.Ordinal) + 1)..]
            );
        xml.End();
    }

    private static void WriteStyles(PartWriter xml, string name, int levels, Func<int, int> sizeOf, bool hasBullets)
    {
        xml.Start(name);
        for (int level = 0; level < levels; level++)
        {
            xml.Start($"a:lvl{level + 1}pPr");
            WriteBullet(xml, hasBullets ? SlideBullet.Mark : SlideBullet.None, level);
            xml.Start("a:defRPr").Set("sz", sizeOf(level) * 100);
            xml.Start("a:solidFill").Start("a:schemeClr").Set("val", "tx1").End().End();
            xml.Start("a:latin").Set("typeface", name == "titleStyle" ? "+mj-lt" : "+mn-lt").End().End().End();
        }

        xml.End();
    }

    /// <summary>Writes the mark and the room for it into the settings of a paragraph.</summary>
    internal static void WriteBullet(PartWriter xml, SlideBullet bullet, int level)
    {
        // Half an inch for each level, half of that for the mark.
        const int Step = 457200;
        bool hasMark = bullet is not SlideBullet.None;
        xml.Set("marL", level * Step + (hasMark ? Step / 2 : 0)).Set("indent", hasMark ? -Step / 2 : 0);
        switch (bullet)
        {
            case SlideBullet.None:
                xml.Start("a:buNone").End();
                break;
            case SlideBullet.Mark:
                xml.Start("a:buFont").Set("typeface", "Arial").End().Start("a:buChar").Set("char", "•").End();
                break;
            default:
                xml.Start("a:buFont").Set("typeface", "+mj-lt").End().Start("a:buAutoNum").Set("type", "arabicPeriod").End();
                break;
        }
    }

    private void WriteLayout(SlideLayoutKind kind)
    {
        using PartWriter xml = Open(package, LayoutPath(kind), "sldLayout", "slideLayout");
        (string type, string name) = kind switch
        {
            SlideLayoutKind.Title => ("title", "Title Slide"),
            SlideLayoutKind.Content => ("obj", "Title and Content"),
            _ => ("blank", "Blank"),
        };
        xml.Set("type", type).Start("cSld").Set("name", name);
        StartTree(xml);
        if (kind is SlideLayoutKind.Title)
        {
            WriteHolder(xml, 2, "Title", "ctrTitle", 0, Place(0.1, 0.25, 0.9, 0.5), "Title");
            WriteHolder(xml, 3, "Subtitle", "subTitle", 1, Place(0.1, 0.55, 0.9, 0.75), "Subtitle");
        }
        else if (kind is SlideLayoutKind.Content)
        {
            WriteHolder(xml, 2, "Title", "title", 0, Title, "Title");
            WriteHolder(xml, 3, "Content", null, 1, Body, "Content");
        }

        xml.End().End();
        WriteColors(xml);
    }

    internal static void WriteColors(PartWriter xml) => xml.Start("clrMapOvr").Start("a:masterClrMapping").End().End();

    private void WriteNotesMaster()
    {
        using PartWriter xml = Open(package, NotesMaster, "notesMaster", "notesMaster");
        xml.Start("cSld").Start("bg").Start("bgPr").Start("a:solidFill").Start("a:schemeClr").Set("val", "bg1").End().End();
        xml.Start("a:effectLst").End().End().End();
        StartTree(xml);
        WriteHolder(xml, 2, "Slide", "sldImg", 2, NotesSlide, "");
        WriteHolder(xml, 3, "Notes", "body", 3, NotesText, "Notes");
        xml.End().End();
        WriteColorMap(xml);
        WriteStyles(xml, "notesStyle", 9, _ => 12, false);
    }

    // On a page of 7.5 by 10 inches.
    internal static SlideBox NotesSlide => new(54, 54, 432, 243);

    internal static SlideBox NotesText => new(54, 324, 432, 342);
}

/// <summary>What a slide of a new presentation is made after.</summary>
internal enum SlideLayoutKind
{
    Title,
    Content,
    Blank,
}
