namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// A coloured span within a single line. <see cref="Start"/> and <see cref="Length"/> are
/// character offsets into the line's raw text (tabs counted as one character — visual column
/// expansion happens at render time).
/// </summary>
public readonly record struct CodeToken(int Start, int Length, TokenKind Kind)
{
    /// <summary>Exclusive end offset (<see cref="Start"/> + <see cref="Length"/>).</summary>
    public int End => Start + Length;
}
