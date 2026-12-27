using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>What the properties of a paragraph say; null for what they leave open.</summary>
internal sealed record ParagraphLook
{
    internal string? Style { get; private set; }

    internal int? List { get; private set; }

    internal int? Level { get; private set; }

    internal int? OutlineLevel { get; private set; }

    internal WordAlignment? Alignment { get; private set; }

    internal bool? IsRightToLeft { get; private set; }

    internal bool? StartsPage { get; private set; }

    /// <summary>Whether its end was deleted, so that the next one goes on with it.</summary>
    internal bool IsJoined { get; private set; }

    // The section is one that the paragraph ends.
    internal static ParagraphLook Read(PartReader xml, Action<PartReader>? section)
    {
        var look = new ParagraphLook();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "pStyle":
                    look.Style = xml.Get("val");
                    break;
                case "numPr":
                    look.ReadList(xml);
                    break;
                case "outlineLvl":
                    look.OutlineLevel = xml.GetNumber("val");
                    break;
                case "jc":
                    look.Alignment = xml.Get("val") switch
                    {
                        "center" => WordAlignment.Center,
                        "right" or "end" => WordAlignment.End,
                        "both" or "distribute" => WordAlignment.Justify,
                        _ => WordAlignment.Start,
                    };
                    break;
                case "bidi":
                    look.IsRightToLeft = xml.GetSwitch("val", true);
                    break;
                case "pageBreakBefore":
                    look.StartsPage = xml.GetSwitch("val", true);
                    break;
                case "rPr":
                    look.ReadMark(xml);
                    break;
                case "sectPr":
                    section?.Invoke(xml);
                    break;
            }
        }

        return look;
    }

    private void ReadList(PartReader xml)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "ilvl")
                Level = xml.GetNumber("val");
            else if (xml.Name == "numId")
                List = xml.GetNumber("val");
        }
    }

    private void ReadMark(PartReader xml)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
            IsJoined |= xml.Name is "del" or "moveFrom";
    }
}
