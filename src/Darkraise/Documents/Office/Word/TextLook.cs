using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>What the properties of a text say; null for what they leave open.</summary>
internal sealed record TextLook
{
    internal string? Style { get; private set; }

    private bool? Bold { get; set; }

    private bool? Italic { get; set; }

    private bool? Underlined { get; set; }

    private bool? Struck { get; set; }

    private bool? StruckTwice { get; set; }

    private bool? Capitals { get; set; }

    private bool? SmallCapitals { get; set; }

    private bool? Hidden { get; set; }

    private WordPosition? Position { get; set; }

    private string? Font { get; set; }

    private double? Size { get; set; }

    private string? Color { get; set; }

    private string? Highlight { get; set; }

    internal static TextLook Read(PartReader xml)
    {
        var look = new TextLook();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Space is not OfficeNamespace.Word)
                continue;
            switch (xml.Name)
            {
                case "rStyle":
                    look.Style = xml.Get("val");
                    break;
                case "b":
                    look.Bold = xml.GetSwitch("val", true);
                    break;
                case "i":
                    look.Italic = xml.GetSwitch("val", true);
                    break;
                case "u":
                    look.Underlined = xml.GetSwitch("val", true);
                    break;
                case "strike":
                    look.Struck = xml.GetSwitch("val", true);
                    break;
                case "dstrike":
                    look.StruckTwice = xml.GetSwitch("val", true);
                    break;
                case "caps":
                    look.Capitals = xml.GetSwitch("val", true);
                    break;
                case "smallCaps":
                    look.SmallCapitals = xml.GetSwitch("val", true);
                    break;
                case "vanish":
                    look.Hidden = xml.GetSwitch("val", true);
                    break;
                case "vertAlign":
                    look.Position = xml.Get("val") switch
                    {
                        "superscript" => WordPosition.Superscript,
                        "subscript" => WordPosition.Subscript,
                        _ => WordPosition.Normal,
                    };
                    break;
                case "rFonts":
                    look.Font = xml.Get("ascii") ?? xml.Get("hAnsi") ?? xml.Get("cs") ?? xml.Get("eastAsia");
                    break;
                case "sz":
                    look.Size = xml.GetNumber("val") / 2.0;
                    break;
                case "color":
                    look.Color = ReadColor(xml.Get("val"));
                    break;
                case "highlight":
                    look.Highlight = ColorOf(xml.Get("val"));
                    break;
                case "shd":
                    look.Highlight ??= ReadColor(xml.Get("fill"));
                    break;
            }
        }

        return look;
    }

    /// <summary>This look, with what it leaves open taken from another.</summary>
    internal TextLook Over(TextLook other) =>
        new()
        {
            Style = Style ?? other.Style,
            Bold = Bold ?? other.Bold,
            Italic = Italic ?? other.Italic,
            Underlined = Underlined ?? other.Underlined,
            Struck = Struck ?? other.Struck,
            StruckTwice = StruckTwice ?? other.StruckTwice,
            Capitals = Capitals ?? other.Capitals,
            SmallCapitals = SmallCapitals ?? other.SmallCapitals,
            Hidden = Hidden ?? other.Hidden,
            Position = Position ?? other.Position,
            Font = Font ?? other.Font,
            Size = Size ?? other.Size,
            Color = Color ?? other.Color,
            Highlight = Highlight ?? other.Highlight,
        };

    internal WordText Apply(string text, string? style) =>
        new(text)
        {
            Style = style,
            IsBold = Bold is true,
            IsItalic = Italic is true,
            IsUnderlined = Underlined is true,
            IsStruck = Struck is true || StruckTwice is true,
            IsCapitals = Capitals is true,
            IsSmallCapitals = SmallCapitals is true,
            IsHidden = Hidden is true,
            Position = Position ?? WordPosition.Normal,
            Font = Font,
            Size = Size,
            Color = Color,
            Highlight = Highlight,
        };

    private static string? ReadColor(string? value) =>
        value is { Length: 6 } && value.All(char.IsAsciiHexDigit) ? value.ToUpperInvariant() : null;

    // The names of ST_HighlightColor.
    private static string? ColorOf(string? name) =>
        name switch
        {
            "black" => "000000",
            "blue" => "0000FF",
            "cyan" => "00FFFF",
            "green" => "00FF00",
            "magenta" => "FF00FF",
            "red" => "FF0000",
            "yellow" => "FFFF00",
            "white" => "FFFFFF",
            "darkBlue" => "000080",
            "darkCyan" => "008080",
            "darkGreen" => "008000",
            "darkMagenta" => "800080",
            "darkRed" => "800000",
            "darkYellow" => "808000",
            "darkGray" => "808080",
            "lightGray" => "C0C0C0",
            _ => null,
        };
}
