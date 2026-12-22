namespace Darkraise.Text.Fonts;

/// <summary>A position on one variation axis.</summary>
/// <param name="Tag">The axis's four-character tag, such as <c>wght</c>.</param>
/// <param name="Value">The value, on the scale of the axis.</param>
public readonly record struct FontVariation(string Tag, float Value);
