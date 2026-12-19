namespace Darkraise.Text.Shaping;

/// <summary>A table, or a part of one, that <see cref="ShapingFont.Create"/> left out because it is damaged.</summary>
/// <param name="Table">The table's tag, such as <c>GSUB</c>.</param>
/// <param name="Reason">What is wrong with it.</param>
public sealed record ShapingWarning(string Table, string Reason);
