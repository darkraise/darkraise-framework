namespace Darkraise.Scripting.Parsing;

internal enum TokenKind : byte
{
    EndOfInput,
    Identifier,
    Number,
    String,

    // A template's first part: `…` whole (Tail) or `…${.
    Template,
    RegExp,

    // #name, its value with the #.
    PrivateName,

    LeftBrace,
    RightBrace,
    LeftParen,
    RightParen,
    LeftBracket,
    RightBracket,
    Dot,
    Ellipsis,
    Semicolon,
    Comma,
    Less,
    Greater,
    LessEqual,
    GreaterEqual,
    Equal,
    NotEqual,
    StrictEqual,
    StrictNotEqual,
    Plus,
    Minus,
    Star,
    StarStar,
    Slash,
    Percent,
    PlusPlus,
    MinusMinus,
    ShiftLeft,
    ShiftRight,
    UnsignedShiftRight,
    Amp,
    Pipe,
    Caret,
    Bang,
    Tilde,
    AmpAmp,
    PipePipe,
    QuestionQuestion,
    Question,
    QuestionDot,
    Colon,
    Arrow,
    Assign,
    PlusAssign,
    MinusAssign,
    StarAssign,
    StarStarAssign,
    SlashAssign,
    PercentAssign,
    ShiftLeftAssign,
    ShiftRightAssign,
    UnsignedShiftRightAssign,
    AmpAssign,
    PipeAssign,
    CaretAssign,
    AmpAmpAssign,
    PipePipeAssign,
    QuestionQuestionAssign,

    Break,
    Case,
    Catch,
    Class,
    Const,
    Continue,
    Debugger,
    Default,
    Delete,
    Do,
    Else,
    Enum,
    Export,
    Extends,
    False,
    Finally,
    For,
    Function,
    If,
    Import,
    In,
    Instanceof,
    New,
    Null,
    Return,
    Super,
    Switch,
    This,
    Throw,
    True,
    Try,
    Typeof,
    Var,
    Void,
    While,
    With,

    // A keyword written with an escape: a property name and nothing else.
    EscapedKeyword,
}

internal struct Token
{
    public TokenKind Kind;
    public int Start;
    public int End;
    public int Line;
    public int Column;

    // A line terminator (in whitespace or a comment) comes between the previous token and this one.
    public bool NewlineBefore;

    // The identifier or keyword was written with a \u escape, so it is never a keyword.
    public bool Escaped;

    // A legacy octal number (010) or escape ('\1', '\8'): a syntax error in strict code.
    public bool LegacyOctal;

    // A template part ends the template (`), not at a substitution (${).
    public bool TemplateTail;

    // The text of a BigInt literal without its n and separators.
    public string? BigInt;

    // The identifier's name, the string's or template part's value, or the regular expression's pattern.
    public string? Value;

    // Why a template part has no value: an escape in it that only a tagged template may hold.
    public ScriptSyntaxException? TemplateError;

    // The regular expression's flags.
    public string? Flags;

    public double Number;

    public readonly bool IsKeyword => Kind >= TokenKind.Break;

    // Becomes another token but for its place in a line; each text it names is written only where there is one.
    public void Follow(in Token token)
    {
        Kind = token.Kind;
        Start = token.Start;
        End = token.End;
        Escaped = token.Escaped;
        Number = token.Number;
        if (!ReferenceEquals(Value, token.Value))
            Value = token.Value;
        if (!ReferenceEquals(Flags, token.Flags))
            Flags = token.Flags;
        if (!ReferenceEquals(BigInt, token.BigInt))
            BigInt = token.BigInt;
    }
}
