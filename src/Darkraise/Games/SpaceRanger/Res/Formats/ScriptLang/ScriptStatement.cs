namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

public enum ScriptStatementKind
{
    Simple,
    If,
    Else,
    While,
    Block,
    For,
}

/// <summary>
/// One statement, carrying its ORIGINAL text including leading whitespace and trailing comments.
/// Reprinting concatenated statements must reproduce the input byte for byte, which is what lets
/// comments and formatting survive an edit elsewhere in the same code string.
/// </summary>
public sealed record ScriptStatement(int Start, int Length, string Text, ScriptStatementKind Kind);
