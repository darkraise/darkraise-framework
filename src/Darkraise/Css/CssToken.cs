namespace Darkraise.Css;

/// <summary>A token of CSS Syntax Level 3, as a component value.</summary>
public sealed class CssToken : CssComponentValue
{
    private static readonly CssToken[] AsciiDelims =
    [
        .. Enumerable.Range(0, 128).Select(c => new CssToken(CssTokenKind.Delim, ((char)c).ToString())),
    ];

    internal static readonly CssToken Whitespace = new(CssTokenKind.Whitespace);
    internal static readonly CssToken Colon = new(CssTokenKind.Colon);
    internal static readonly CssToken Semicolon = new(CssTokenKind.Semicolon);
    internal static readonly CssToken Comma = new(CssTokenKind.Comma);
    internal static readonly CssToken Cdo = new(CssTokenKind.Cdo);
    internal static readonly CssToken Cdc = new(CssTokenKind.Cdc);
    internal static readonly CssToken OpenBracket = new(CssTokenKind.OpenBracket);
    internal static readonly CssToken CloseBracket = new(CssTokenKind.CloseBracket);
    internal static readonly CssToken OpenParenthesis = new(CssTokenKind.OpenParenthesis);
    internal static readonly CssToken CloseParenthesis = new(CssTokenKind.CloseParenthesis);
    internal static readonly CssToken OpenBrace = new(CssTokenKind.OpenBrace);
    internal static readonly CssToken CloseBrace = new(CssTokenKind.CloseBrace);
    internal static readonly CssToken BadString = new(CssTokenKind.BadString);
    internal static readonly CssToken BadUrl = new(CssTokenKind.BadUrl);

    private CssToken(
        CssTokenKind kind,
        string value = "",
        double number = 0,
        string unit = "",
        bool flag = false,
        bool signed = false
    )
    {
        Kind = kind;
        Value = value;
        NumericValue = number;
        Unit = unit;
        _flag = flag;
        HasSign = signed;
    }

    private readonly bool _flag;

    // An+B (CSS Syntax §6.2) tells a signed integer from a signless one; the value alone cannot.
    internal bool HasSign { get; }

    /// <summary>Gets the token's type.</summary>
    public CssTokenKind Kind { get; }

    /// <summary>
    /// Gets the token's text with escapes resolved: the name of an identifier, function, at-keyword or hash, the
    /// contents of a string or URL, or the character of a delimiter; empty for the other kinds.
    /// </summary>
    public string Value { get; }

    /// <summary>Gets the value of a number, percentage or dimension (50 for <c>50%</c>); 0 for the other kinds.</summary>
    public double NumericValue { get; }

    /// <summary>Gets whether a number, percentage or dimension was written as an integer (no point, no exponent).</summary>
    public bool IsInteger => Kind is CssTokenKind.Number or CssTokenKind.Percentage or CssTokenKind.Dimension && _flag;

    /// <summary>Gets the unit of a dimension as written; empty for the other kinds.</summary>
    public string Unit { get; }

    /// <summary>Gets whether a hash's name is a valid identifier, so it can name an id (<c>#main</c>, not <c>#1a</c>).</summary>
    public bool IsIdHash => Kind == CssTokenKind.Hash && _flag;

    internal static CssToken Ident(string name) => new(CssTokenKind.Ident, name);

    internal static CssToken Function(string name) => new(CssTokenKind.Function, name);

    internal static CssToken AtKeyword(string name) => new(CssTokenKind.AtKeyword, name);

    internal static CssToken Hash(string name, bool isId) => new(CssTokenKind.Hash, name, flag: isId);

    internal static CssToken UnicodeRange(int start, int end) =>
        new(CssTokenKind.UnicodeRange, start == end ? $"U+{start:X}" : $"U+{start:X}-{end:X}") { Range = (start, end) };

    /// <summary>Gets the first and the last character of a unicode range, as they are written.</summary>
    internal (int Start, int End) Range { get; private init; }

    internal static CssToken String(string value) => new(CssTokenKind.String, value);

    internal static CssToken Url(string value) => new(CssTokenKind.Url, value);

    internal static CssToken Delim(string character) =>
        character.Length == 1 && character[0] < 128 ? AsciiDelims[character[0]] : new(CssTokenKind.Delim, character);

    internal static CssToken Number(double value, bool isInteger, bool signed = false) =>
        new(CssTokenKind.Number, number: value, flag: isInteger, signed: signed);

    internal static CssToken Percentage(double value, bool isInteger) =>
        new(CssTokenKind.Percentage, number: value, flag: isInteger);

    internal static CssToken Dimension(double value, bool isInteger, string unit, bool signed = false) =>
        new(CssTokenKind.Dimension, number: value, unit: unit, flag: isInteger, signed: signed);
}
