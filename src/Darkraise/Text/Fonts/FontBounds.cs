namespace Darkraise.Text.Fonts;

/// <summary>A box in font units, with y pointing up.</summary>
/// <param name="XMin">The left edge.</param>
/// <param name="YMin">The bottom edge.</param>
/// <param name="XMax">The right edge.</param>
/// <param name="YMax">The top edge.</param>
public readonly record struct FontBounds(float XMin, float YMin, float XMax, float YMax);
