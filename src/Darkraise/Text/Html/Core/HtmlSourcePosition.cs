namespace Darkraise.Text.Html.Core;

/// <summary>
/// Where the parser read a node from: the 1-based line and column of its first character (a tag's or comment's
/// <c>&lt;</c>), or both 0 for a node not read from markup.
/// </summary>
internal readonly record struct HtmlSourcePosition(int Line, int Column)
{
    internal bool IsKnown => Line > 0;
}
