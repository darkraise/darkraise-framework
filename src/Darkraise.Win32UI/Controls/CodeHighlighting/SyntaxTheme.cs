namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A colour palette mapping <see cref="TokenKind"/> to a <see cref="Color"/>, plus the editor
/// chrome colours (gutter, selection, current line). Built-in <see cref="Dark"/> and
/// <see cref="Light"/> palettes follow the VS Code "Dark+/Light+" feel; pick one for the active
/// theme with <see cref="ForTheme"/>, or assign a custom instance to
/// <see cref="Darkraise.Win32UI.Controls.CodeDisplay.SyntaxTheme"/>.
/// </summary>
public sealed class SyntaxTheme
{
    // ── Token colours ──
    public Color Default { get; init; }
    public Color Keyword { get; init; }
    public Color ControlKeyword { get; init; }
    public Color Type { get; init; }
    public Color Function { get; init; }
    public Color Variable { get; init; }
    public Color Property { get; init; }
    public Color Number { get; init; }
    public Color String { get; init; }
    public Color StringEscape { get; init; }
    public Color Comment { get; init; }
    public Color DocComment { get; init; }
    public Color Operator { get; init; }
    public Color Punctuation { get; init; }
    public Color Constant { get; init; }
    public Color Tag { get; init; }
    public Color Attribute { get; init; }
    public Color Preprocessor { get; init; }
    public Color Annotation { get; init; }
    public Color Regex { get; init; }
    public Color Invalid { get; init; }

    // ── Chrome colours ──
    public Color Gutter { get; init; }
    public Color GutterActive { get; init; }
    public Color Selection { get; init; }
    public Color CurrentLine { get; init; }

    /// <summary>Resolve the colour for a token category.</summary>
    public Color Resolve(TokenKind kind) =>
        kind switch
        {
            TokenKind.Keyword => Keyword,
            TokenKind.ControlKeyword => ControlKeyword,
            TokenKind.Type => Type,
            TokenKind.Function => Function,
            TokenKind.Variable => Variable,
            TokenKind.Property => Property,
            TokenKind.Number => Number,
            TokenKind.String => String,
            TokenKind.StringEscape => StringEscape,
            TokenKind.Comment => Comment,
            TokenKind.DocComment => DocComment,
            TokenKind.Operator => Operator,
            TokenKind.Punctuation => Punctuation,
            TokenKind.Constant => Constant,
            TokenKind.Tag => Tag,
            TokenKind.Attribute => Attribute,
            TokenKind.Preprocessor => Preprocessor,
            TokenKind.Annotation => Annotation,
            TokenKind.Regex => Regex,
            TokenKind.Invalid => Invalid,
            _ => Default,
        };

    /// <summary>The built-in palette appropriate for the supplied theme.</summary>
    public static SyntaxTheme ForTheme(AppTheme theme) => theme == AppTheme.Light ? Light : Dark;

    /// <summary>Dark palette (VS Code "Dark+" inspired).</summary>
    public static readonly SyntaxTheme Dark = new()
    {
        Default = new(212, 212, 212),
        Keyword = new(86, 156, 214),
        ControlKeyword = new(197, 134, 192),
        Type = new(78, 201, 176),
        Function = new(220, 220, 170),
        Variable = new(156, 220, 254),
        Property = new(156, 220, 254),
        Number = new(181, 206, 168),
        String = new(206, 145, 120),
        StringEscape = new(215, 186, 125),
        Comment = new(106, 153, 85),
        DocComment = new(96, 139, 78),
        Operator = new(212, 212, 212),
        Punctuation = new(212, 212, 212),
        Constant = new(86, 156, 214),
        Tag = new(86, 156, 214),
        Attribute = new(156, 220, 254),
        Preprocessor = new(155, 155, 155),
        Annotation = new(220, 220, 170),
        Regex = new(209, 105, 105),
        Invalid = new(244, 71, 71),
        Gutter = new(133, 133, 133),
        GutterActive = new(198, 198, 198),
        Selection = new(38, 79, 120),
        CurrentLine = new(42, 45, 46),
    };

    /// <summary>Light palette (VS Code "Light+" inspired).</summary>
    public static readonly SyntaxTheme Light = new()
    {
        Default = new(36, 41, 47),
        Keyword = new(0, 0, 255),
        ControlKeyword = new(175, 0, 219),
        Type = new(38, 127, 153),
        Function = new(121, 94, 38),
        Variable = new(0, 16, 128),
        Property = new(0, 16, 128),
        Number = new(9, 134, 88),
        String = new(163, 21, 21),
        StringEscape = new(238, 0, 0),
        Comment = new(0, 128, 0),
        DocComment = new(96, 139, 78),
        Operator = new(36, 41, 47),
        Punctuation = new(36, 41, 47),
        Constant = new(0, 0, 255),
        Tag = new(128, 0, 0),
        Attribute = new(229, 0, 0),
        Preprocessor = new(128, 0, 128),
        Annotation = new(121, 94, 38),
        Regex = new(129, 31, 63),
        Invalid = new(205, 49, 49),
        Gutter = new(110, 118, 129),
        GutterActive = new(36, 41, 47),
        Selection = new(173, 214, 255),
        CurrentLine = new(240, 240, 240),
    };
}
