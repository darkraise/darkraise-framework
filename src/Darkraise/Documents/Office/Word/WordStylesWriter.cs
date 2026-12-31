using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>Collects the styles that a new document names, and writes them.</summary>
internal sealed class WordStylesWriter
{
    internal const string Paragraph = "paragraph";
    internal const string Text = "character";
    internal const string Table = "table";

    private readonly Dictionary<(string Type, string Name), string> _ids = [];
    private readonly List<(string Type, string Name, string Id)> _styles = [];
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);

    internal WordStylesWriter() => IdOf("Normal", Paragraph);

    /// <summary>The identifier of a style, which is made of its name.</summary>
    internal string IdOf(string name, string type)
    {
        if (_ids.TryGetValue((type, name), out string? id))
            return id;
        string plain = string.Concat(name.Where(char.IsAsciiLetterOrDigit));
        plain = plain.Length == 0 ? "Style" : char.ToUpperInvariant(plain[0]) + plain[1..Math.Min(plain.Length, 100)];
        id = plain;
        for (int i = 2; !_used.Add(id); i++)
            id = $"{plain}{i}";
        _styles.Add((type, name, id));
        return _ids[(type, name)] = id;
    }

    internal void Write(PartWriter xml)
    {
        xml.Start("docDefaults").Start("rPrDefault").Start("rPr");
        xml.Start("rFonts")
            .Set("w:ascii", "Calibri")
            .Set("w:hAnsi", "Calibri")
            .Set("w:eastAsia", "Calibri")
            .Set("w:cs", "Calibri")
            .End();
        xml.Value("sz", 22).Value("szCs", 22).End().End();
        xml.Start("pPrDefault").Start("pPr");
        xml.Start("spacing").Set("w:after", 160).Set("w:line", 259).Set("w:lineRule", "auto").End().End().End().End();
        foreach ((string type, string name, string id) in _styles)
        {
            xml.Start("style").Set("w:type", type);
            if (name == "Normal" && type == Paragraph)
                xml.Set("w:default", "1");
            xml.Set("w:styleId", id).Value("name", name);
            if (type == Paragraph && name != "Normal")
                xml.Value("basedOn", "Normal").Value("next", "Normal");
            xml.Value("qFormat");
            WriteLook(xml, type, name);
            xml.End();
        }
    }

    private static void WriteLook(PartWriter xml, string type, string name)
    {
        if (type == Table)
        {
            WriteBorders(xml);
            return;
        }

        int level = type == Paragraph ? WordStyles.LevelOfName(name) : 0;
        if (level > 0)
        {
            xml.Start("pPr").Value("keepNext").Value("keepLines");
            xml.Start("spacing").Set("w:before", level == 1 ? 360 : 200).Set("w:after", 80).End();
            xml.Value("outlineLvl", level - 1).End();
            int size = level switch
            {
                1 => 36,
                2 => 30,
                3 => 26,
                _ => 22,
            };
            xml.Start("rPr").Value("b").Value("bCs").Value("sz", size).Value("szCs", size).End();
            return;
        }

        switch (name.ToUpperInvariant())
        {
            case "TITLE" when type == Paragraph:
                xml.Start("rPr").Value("sz", 56).Value("szCs", 56).End();
                break;
            case "SUBTITLE" when type == Paragraph:
                xml.Start("rPr").Value("color", "595959").Value("sz", 28).Value("szCs", 28).End();
                break;
            case "QUOTE" when type == Paragraph:
                xml.Start("pPr")
                    .Start("ind")
                    .Set("w:left", 720)
                    .Set("w:right", 720)
                    .End()
                    .End()
                    .Start("rPr")
                    .Value("i")
                    .Value("iCs")
                    .End();
                break;
            case "STRONG" when type == Text:
                xml.Start("rPr").Value("b").Value("bCs").End();
                break;
            case "EMPHASIS" when type == Text:
                xml.Start("rPr").Value("i").Value("iCs").End();
                break;
            case "HYPERLINK" when type == Text:
                xml.Start("rPr").Value("color", "0563C1").Value("u", "single").End();
                break;
        }
    }

    private static void WriteBorders(PartWriter xml)
    {
        xml.Start("tblPr").Start("tblBorders");
        foreach (string side in (ReadOnlySpan<string>)["top", "left", "bottom", "right", "insideH", "insideV"])
            xml.Start(side).Set("w:val", "single").Set("w:sz", 4).Set("w:space", 0).Set("w:color", "auto").End();
        xml.End().Start("tblCellMar");
        foreach (string side in (ReadOnlySpan<string>)["left", "right"])
            xml.Start(side).Set("w:w", 108).Set("w:type", "dxa").End();
        xml.End().End();
    }
}
