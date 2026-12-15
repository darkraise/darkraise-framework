namespace Darkraise.Text.Fonts;

/// <summary>A damaged part of a font that loading left out or read only in part; the rest of the font is usable.</summary>
/// <param name="Table">The four-character tag of the table, such as <c>name</c>.</param>
/// <param name="Message">What is wrong with it.</param>
public sealed record FontWarning(string Table, string Message);
