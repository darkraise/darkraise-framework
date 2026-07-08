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

    /// <summary>Background behind every search match.</summary>
    public Color MatchHighlight { get; init; }

    /// <summary>Background behind the active search match (when it is not also the selection).</summary>
    public Color MatchCurrent { get; init; }

    /// <summary>Outline drawn around a bracket and its match when the caret is adjacent to one.</summary>
    public Color BracketMatch { get; init; }

    /// <summary>Glyphs drawn for spaces and tabs when whitespace rendering is enabled.</summary>
    public Color Whitespace { get; init; }

    /// <summary>Vertical guide lines drawn at each indentation level.</summary>
    public Color IndentGuide { get; init; }

    /// <summary>Vertical guide lines drawn at configured ruler columns.</summary>
    public Color Ruler { get; init; }

    /// <summary>Background behind every other occurrence of the word/selection under the caret.</summary>
    public Color OccurrenceHighlight { get; init; }

    /// <summary>Cycled colours for bracket-pair colorization, indexed by nesting depth.</summary>
    public Color[] BracketColors { get; init; } = [];

    /// <summary>Squiggle / gutter colours for diagnostics by severity.</summary>
    public Color DiagnosticError { get; init; }

    public Color DiagnosticWarning { get; init; }

    public Color DiagnosticInfo { get; init; }

    public Color DiagnosticHint { get; init; }

    /// <summary>Change-gutter bar colours: added / modified lines and the deleted-lines marker.</summary>
    public Color DiffAdded { get; init; }

    public Color DiffModified { get; init; }

    public Color DiffDeleted { get; init; }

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
        CurrentLine = new(52, 52, 56),
        MatchHighlight = new(95, 79, 38),
        MatchCurrent = new(156, 122, 48),
        BracketMatch = new(122, 138, 153),
        Whitespace = new(88, 88, 92),
        IndentGuide = new(64, 64, 64),
        Ruler = new(94, 94, 94),
        OccurrenceHighlight = new(64, 71, 82),
        BracketColors = [new(255, 215, 0), new(218, 112, 214), new(23, 159, 255)], // gold / orchid / blue (VS Code Dark)
        DiagnosticError = new(241, 76, 76),
        DiagnosticWarning = new(204, 167, 0),
        DiagnosticInfo = new(58, 150, 221),
        DiagnosticHint = new(140, 140, 140),
        DiffAdded = new(70, 156, 96),
        DiffModified = new(58, 130, 200),
        DiffDeleted = new(201, 70, 70),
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
        MatchHighlight = new(255, 223, 146),
        MatchCurrent = new(255, 188, 84),
        BracketMatch = new(150, 150, 150),
        Whitespace = new(179, 179, 179),
        IndentGuide = new(211, 211, 211),
        Ruler = new(211, 211, 211),
        OccurrenceHighlight = new(214, 222, 232),
        BracketColors = [new(4, 49, 250), new(49, 147, 49), new(123, 56, 20)], // blue / green / brown (VS Code Light)
        DiagnosticError = new(229, 36, 43),
        DiagnosticWarning = new(191, 138, 0),
        DiagnosticInfo = new(22, 118, 192),
        DiagnosticHint = new(110, 110, 110),
        DiffAdded = new(103, 174, 110),
        DiffModified = new(70, 142, 209),
        DiffDeleted = new(216, 80, 80),
    };
}
