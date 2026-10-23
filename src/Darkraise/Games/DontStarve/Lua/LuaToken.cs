namespace Darkraise.Games.DontStarve.Lua;

internal enum LuaTokenKind
{
    Eof,
    Error,
    Name,
    NumberLiteral,
    StringLiteral,
    And,
    Break,
    Do,
    Else,
    Elseif,
    End,
    False,
    For,
    Function,
    If,
    In,
    Local,
    Nil,
    Not,
    Or,
    Repeat,
    Return,
    Then,
    True,
    Until,
    While,
    Plus,
    Minus,
    Star,
    Slash,
    Percent,
    Caret,
    Hash,
    Equal,
    NotEqual,
    LessEqual,
    GreaterEqual,
    Less,
    Greater,
    Assign,
    LeftParen,
    RightParen,
    LeftBrace,
    RightBrace,
    LeftBracket,
    RightBracket,
    Semicolon,
    Colon,
    Comma,
    Dot,
    Concat,
    Ellipsis,
}

/// <summary>A token. Line and Column are 0-based and point at its first character; EndLine and EndColumn point just
/// past its last. Text is the decoded value for a string, the spelling otherwise. FirstOnLine is true when no other
/// token ends earlier on the token's line (comments do not count).</summary>
internal readonly record struct LuaToken(
    LuaTokenKind Kind,
    string Text,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    bool FirstOnLine
);

/// <summary>A comment, kept out of the token stream. Standalone is true when no token precedes it on its first line,
/// which is what lets it document the definition below it.</summary>
internal sealed record LuaComment(int Line, int EndLine, string Text, bool Standalone);

internal sealed class LuaLexResult(List<LuaToken> tokens, List<LuaComment> comments, int openLongBracketLevel = -1)
{
    public List<LuaToken> Tokens { get; } = tokens;

    public List<LuaComment> Comments { get; } = comments;

    /// <summary>The level of the long comment or long string the text ends inside, or -1 when it ends outside one.</summary>
    public int OpenLongBracketLevel { get; } = openLongBracketLevel;

    /// <summary>Where the long comment or long string the text ends inside opened (its "--" or its "["), or null.</summary>
    internal (int Line, int Column, bool IsComment)? UnfinishedLongBracket { get; init; }
}
