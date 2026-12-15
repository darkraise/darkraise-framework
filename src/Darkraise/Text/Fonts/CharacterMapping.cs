namespace Darkraise.Text.Fonts;

/// <summary>One entry of a <see cref="CharacterMap"/>.</summary>
/// <param name="Code">The character code, a Unicode code point in a Unicode map.</param>
/// <param name="GlyphId">The glyph it maps to, never 0.</param>
public readonly record struct CharacterMapping(int Code, ushort GlyphId);
