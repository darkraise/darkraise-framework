using System.Globalization;
using System.Text;
using Darkraise.Documents.Kindle.Ion;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

/// <summary>A look: the declarations of CSS that say the same, and what HTML has elements for.</summary>
/// <param name="ClassName">Its class in the style sheet of the book.</param>
/// <param name="Css">The declarations, each with its semicolon.</param>
internal sealed record KfxStyle(string ClassName, string Css)
{
    // The height of a line where the style gives none.
    private const double NormalLine = 1.2;
    private const int MaxLanguage = 35;
    private const int MaxDropCap = 20;
    private const int MaxFamily = 200;

    private static readonly string[] s_sides = ["", "-top", "-left", "-bottom", "-right"];

    internal bool IsBold { get; private init; }

    internal bool IsItalic { get; private init; }

    /// <summary><c>sub</c> or <c>sup</c>; null for neither.</summary>
    internal string? Shift { get; private init; }

    /// <summary>Whether what stands in it is in the middle.</summary>
    internal bool IsCentered { get; private init; }

    /// <summary>Whether its lines are not broken.</summary>
    internal bool IsUnbroken { get; private init; }

    internal string? Language { get; private init; }

    /// <summary>Whether its text runs from right to left; null where it says nothing. An EPUB has no CSS for it.</summary>
    internal bool? IsRightToLeft { get; private init; }

    /// <summary>How many lines the first letters are high; 0 where they are as the others.</summary>
    internal int DropLines { get; private init; }

    /// <summary>The number of these letters.</summary>
    internal int DropLetters { get; private init; }

    /// <summary>Reads a style, or the look that an element has without one.</summary>
    internal static KfxStyle Read(string className, IonValue source)
    {
        var values = new Dictionary<int, IonValue>();
        foreach ((int name, IonValue value) in source.Fields)
            values.TryAdd(name, value);
        IonValue Get(int name) => values.GetValueOrDefault(name);

        var css = new StringBuilder();
        // A length in lines is one in lines of the element itself.
        double line = LineOf(Get(LineHeight)) ?? NormalLine;
        string? LengthOf(int name) => ReadLength(Get(name), line);
        void Write(string property, string? value)
        {
            if (value is not null)
                css.Append(property).Append(": ").Append(value).Append("; ");
        }

        void WriteWord(string property, int name) => Write(property, WordOf(property, Get(name).Symbol));

        void WriteSides(string start, string end, int first, Func<int, string?> read)
        {
            for (int i = 0; i < s_sides.Length; i++)
                Write($"{start}{s_sides[i]}{end}", read(first + i));
        }

        Write("font-family", FamiliesOf(Get(FontFamily).Text));
        WriteWord("font-style", FontStyle);
        WriteWord("font-weight", FontWeight);
        WriteWord("font-variant", FontVariant);
        WriteWord("font-stretch", FontStretch);
        Write("font-size", LengthOf(FontSize));
        Write("line-height", LineOf(Get(LineHeight)) is { } height ? Format(height) : ReadLength(Get(LineHeight)));
        Write("color", ColourOf(Get(TextColor)));
        Write("background-color", ColourOf(Get(TextBackgroundColor)) ?? ColourOf(Get(FillColor)));
        Write("text-decoration", DecorationOf(Get(Underline), Get(Strikethrough), Get(Overline)));
        Write("letter-spacing", LengthOf(LetterSpacing));
        Write("word-spacing", LengthOf(WordSpacing));
        WriteWord("text-align", TextAlignment);
        WriteWord("text-align-last", TextAlignmentLast);
        Write("text-indent", LengthOf(TextIndent));
        WriteWord("text-transform", TextTransform);
        WriteWord("vertical-align", BaselineStyle);
        Write("vertical-align", LengthOf(BaselineShift));
        WriteWord("vertical-align", VerticalAlign);
        bool isUnbroken = Get(NoBreak).Boolean == true || Get(WhiteSpace).Symbol == 715;
        Write("white-space", isUnbroken ? "nowrap" : null);
        WriteSides("margin", "", Margin, LengthOf);
        if (Get(BoxAlign).Symbol is { } box)
        {
            Write("margin-left", box is 320 or Right ? "auto" : null);
            Write("margin-right", box is 320 or Left ? "auto" : null);
        }

        WriteSides("padding", "", Padding, LengthOf);
        Write("width", LengthOf(Width));
        Write("height", LengthOf(Height));
        Write("min-width", LengthOf(MinWidth));
        Write("min-height", LengthOf(MinHeight));
        Write("max-width", LengthOf(MaxWidth));
        Write("max-height", LengthOf(MaxHeight));
        WriteSides("border", "-style", BorderStyle, name => WordOf("border-style", Get(name).Symbol));
        WriteSides("border", "-width", BorderWeight, LengthOf);
        WriteSides("border", "-color", BorderColor, name => ColourOf(Get(name)));
        Write("border-radius", LengthOf(BorderRadius));
        Write("border-collapse", Get(BorderCollapse).Boolean is { } isOne ? (isOne ? "collapse" : "separate") : null);
        if (LengthOf(BorderSpacingHorizontal) is { } across)
            Write("border-spacing", $"{across} {LengthOf(BorderSpacingVertical) ?? across}");
        WriteWord("list-style-type", ListStyle);
        WriteWord("list-style-position", ListPosition);
        WriteWord("hyphens", Hyphens);
        WriteWord("page-break-before", BreakBefore);
        WriteWord("page-break-before", BreakBeforeToo);
        WriteWord("page-break-after", BreakAfter);
        WriteWord("page-break-after", BreakAfterToo);
        WriteWord("page-break-inside", BreakInside);
        Write("float", WordOf("clear", Get(Float).Symbol is Left or Right ? Get(Float).Symbol : null));
        WriteWord("clear", FloatClear);
        WriteWord("writing-mode", WritingMode);
        return new KfxStyle(className, css.ToString().TrimEnd())
        {
            IsBold = Get(FontWeight).Symbol is >= 360 and <= 364,
            IsItalic = Get(FontStyle).Symbol is 381 or 382,
            IsUnbroken = isUnbroken,
            IsCentered = Get(TextAlignment).Symbol == 320,
            Shift = Get(BaselineStyle).Symbol switch
            {
                370 => "sup",
                371 => "sub",
                _ => null,
            },
            DropLines = Get(DropCapLines).Integer is > 1 and <= MaxDropCap and var lines ? (int)lines : 0,
            DropLetters = Get(DropCapLetters).Integer is > 0 and <= MaxDropCap and var letters ? (int)letters : 0,
            IsRightToLeft = Get(Direction).Symbol switch
            {
                RightToLeft => true,
                LeftToRight => false,
                _ => null,
            },
            Language = LanguageOf(Get(KfxSymbols.Language).Text),
        };
    }

    /// <summary>A name of a language; null for a text that is none.</summary>
    internal static string? LanguageOf(string? text) =>
        text is { Length: > 1 and <= MaxLanguage }
        && char.IsAsciiLetter(text[0])
        && text.Split('-').All(part => part.Length is > 0 and <= 8 && part.All(char.IsAsciiLetterOrDigit))
            ? text
            : null;

    /// <summary>The names of fonts as CSS writes them; null for the font of the reader.</summary>
    internal static string? FamiliesOf(string? names)
    {
        var families = new List<string>();
        foreach (string part in (names ?? "").Split(',', 16))
        {
            string name = LooseXml.Clean(part).Trim(' ', '"', '\'');
            if (name.Length is 0 or > MaxFamily || name.Equals("default", StringComparison.OrdinalIgnoreCase))
                continue;
            if (name is "serif" or "sans-serif" or "monospace" or "cursive" or "fantasy")
            {
                families.Add(name);
                continue;
            }

            var text = new StringBuilder("\"");
            foreach (char letter in name)
            {
                // No letter that ends the text, the rule or the element of the style sheet.
                if (letter is '"' or '\\' or '<' or '>' or '&' || char.IsControl(letter))
                    text.Append(CultureInfo.InvariantCulture, $"\\{(int)letter:x} ");
                else
                    text.Append(letter);
            }

            families.Add(text.Append('"').ToString());
        }

        return families.Count == 0 ? null : string.Join(", ", families);
    }

    /// <summary>A word of the format as the value of a property of CSS; null for one that says nothing there.</summary>
    internal static string? WordOf(string property, int? word) =>
        (property, word) switch
        {
            ("font-style", 382) => "italic",
            ("font-style", 381) => "oblique",
            ("font-weight", 355) => "100",
            ("font-weight", 356) => "200",
            ("font-weight", 357) => "300",
            ("font-weight", 359) => "500",
            ("font-weight", 360) => "600",
            ("font-weight", 361) => "bold",
            ("font-weight", 362) => "800",
            ("font-weight", 363 or 364) => "900",
            ("font-weight", 350 or 358) => "normal",
            ("font-variant", 369) => "small-caps",
            ("font-stretch", 365) => "condensed",
            ("font-stretch", 366) => "semi-condensed",
            ("font-stretch", 367) => "semi-expanded",
            ("font-stretch", 368) => "expanded",
            ("font-style" or "font-variant" or "font-stretch", 350) => "normal",
            ("text-align" or "text-align-last" or "clear", Left) => "left",
            ("text-align" or "text-align-last" or "clear", Right) => "right",
            ("text-align" or "text-align-last", 320) => "center",
            ("text-align" or "text-align-last", 321) => "justify",
            ("text-align" or "text-align-last", 680) => "start",
            ("text-align" or "text-align-last", 681) => "end",
            ("clear", 421) => "both",
            ("text-transform", 372) => "uppercase",
            ("text-transform", 373) => "lowercase",
            ("text-transform", 374) => "capitalize",
            ("vertical-align", 370) => "super",
            ("vertical-align", 371) => "sub",
            ("vertical-align", 58) => "top",
            ("vertical-align", 60) => "bottom",
            ("vertical-align", 320) => "middle",
            ("border-style", 328) => "solid",
            ("border-style", 329) => "double",
            ("border-style", 330) => "dashed",
            ("border-style", 331) => "dotted",
            ("border-style", 334) => "groove",
            ("border-style", 335) => "ridge",
            ("border-style", 336) => "inset",
            ("border-style", 337) => "outset",
            ("list-style-type", 340) => "disc",
            ("list-style-type", 341) => "square",
            ("list-style-type", 342) => "circle",
            ("list-style-type", 343) => "decimal",
            ("list-style-type", 344) => "lower-roman",
            ("list-style-type", 345) => "upper-roman",
            ("list-style-type", 346) => "lower-alpha",
            ("list-style-type", 347) => "upper-alpha",
            ("list-style-type", 736) => "cjk-ideographic",
            ("list-style-type", 739) => "hiragana",
            ("list-style-type", 741) => "katakana",
            ("list-style-type", 791) => "lower-greek",
            ("list-style-type", 796) => "decimal-leading-zero",
            ("list-style-position", 552) => "inside",
            ("list-style-position", 553) => "outside",
            ("hyphens", 384) => "manual",
            ("page-break-before" or "page-break-after", 352) => "always",
            ("page-break-before" or "page-break-after" or "page-break-inside", 353) => "avoid",
            ("page-break-before" or "page-break-after" or "page-break-inside" or "hyphens", 383) => "auto",
            ("writing-mode", 557) => "horizontal-tb",
            ("writing-mode", 558) => "vertical-lr",
            ("writing-mode", 559) => "vertical-rl",
            ("border-style" or "text-transform" or "list-style-type" or "hyphens", 349) => "none",
            _ => null,
        };

    /// <summary>A length in the units of CSS; null for a value that is none.</summary>
    internal static string? ReadLength(IonValue value, double line = NormalLine)
    {
        // A number without a unit is one of points on the screen.
        if ((value.Number ?? value[Value].Number) is not { } number)
            return null;
        string? unit = value[Unit].Symbol switch
        {
            null or 319 => "px",
            308 or 310 => "em",
            309 => "ex",
            311 => "vw",
            312 => "vh",
            313 => "vmin",
            314 => "%",
            315 => "cm",
            316 => "mm",
            317 => "in",
            318 => "pt",
            505 => "rem",
            506 => "ch",
            507 => "vmax",
            _ => null,
        };
        if (value[Unit].Symbol == 310)
            number *= line;
        return unit is null ? null : Format(number) + (number == 0 ? "" : unit);
    }

    private static string Format(double number)
    {
        string text = Math.Clamp(number, -1e6, 1e6).ToString("0.#####", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    private static double? LineOf(IonValue value) =>
        value[Value].Number is { } number
            ? value[Unit].Symbol switch
            {
                308 => number,
                310 => number * NormalLine,
                314 => number / 100,
                _ => null,
            }
            : null;

    private static string? DecorationOf(IonValue under, IonValue through, IonValue over)
    {
        string text = string.Join(
            ' ',
            new[] { (under, "underline"), (through, "line-through"), (over, "overline") }
                .Where(one => one.Item1.Boolean == true || one.Item1.Symbol is not (null or 349))
                .Select(one => one.Item2)
        );
        return text.Length > 0 ? text
            : under.Kind == IonKind.None ? null
            : "none";
    }

    private static string? ColourOf(IonValue value)
    {
        if (value.Integer is not { } number || number is < 0 or > uint.MaxValue)
            return null;
        uint colour = (uint)number;
        if (colour == 0)
            return null;
        // Some programs leave out how much of it is seen.
        if (colour >> 24 == 0)
            colour |= 0xFF000000;
        return colour >> 24 == 255
            ? string.Create(CultureInfo.InvariantCulture, $"#{colour & 0xFFFFFF:x6}")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"rgba({colour >> 16 & 255}, {colour >> 8 & 255}, {colour & 255}, {(colour >> 24) / 255.0:0.###})"
            );
    }
}
