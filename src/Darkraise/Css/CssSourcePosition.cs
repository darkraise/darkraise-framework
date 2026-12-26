namespace Darkraise.Css;

/// <summary>Where a rule or declaration starts in its sheet: 1-based line and column, in UTF-16 code units.</summary>
internal readonly record struct CssSourcePosition(int Line, int Column);
