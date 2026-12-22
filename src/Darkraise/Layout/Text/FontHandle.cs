namespace Darkraise.Layout.Text;

/// <summary>A font an <see cref="ITextMeasurer"/> resolved; only that measurer reads it.</summary>
/// <param name="Value">The measurer's own number for the font.</param>
public readonly record struct FontHandle(int Value);
