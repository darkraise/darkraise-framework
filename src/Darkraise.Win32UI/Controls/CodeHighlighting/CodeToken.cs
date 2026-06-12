namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A coloured span within a single line. <see cref="Start"/> and <see cref="Length"/> are
/// character offsets into the line's raw text (tabs counted as one character — visual column
/// expansion happens at render time). When <see cref="Color"/> is non-null it overrides the
/// theme colour for <see cref="Kind"/> — used for embedded colour tags such as SR's
/// <c>&lt;color=r,g,b&gt;</c> / <c>&lt;clr&gt;</c>.
/// </summary>
public readonly record struct CodeToken(int Start, int Length, TokenKind Kind, Color? Color = null)
{
    /// <summary>Exclusive end offset (<see cref="Start"/> + <see cref="Length"/>).</summary>
    public int End => Start + Length;
}
