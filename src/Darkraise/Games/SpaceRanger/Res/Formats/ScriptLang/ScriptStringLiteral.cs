namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

/// <summary>
/// One string literal located inside a code string. <c>Start</c> indexes the opening quote and
/// <c>Length</c> covers the closing one, so <c>code.Substring(Start, Length)</c> is the literal as
/// written and a rewriter can splice over it without re-lexing. <c>Inner</c> is the raw text between
/// the quotes, escapes left exactly as the source spells them.
///
/// An unterminated literal (legal input here — the scanner never throws on malformed source) runs to
/// end of input, so its slice carries no closing quote and <c>Inner</c> is everything that followed
/// the opening one.
/// </summary>
public sealed record ScriptStringLiteral(int Start, int Length, char Quote, string Inner);
