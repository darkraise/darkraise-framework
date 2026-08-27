namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// One declared rule. <paramref name="MinWidth"/> is the inclusive lower bound in logical pixels:
/// the rule applies when the query width is greater than or equal to it.
/// </summary>
public readonly record struct ResponsiveRule(ResponsiveProperty Property, int MinWidth, object? Value);
