using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Text;

/// <summary>A glyph and where it is drawn.</summary>
/// <param name="GlyphId">The glyph's number in its font.</param>
/// <param name="Origin">Where the glyph's origin lies: the pen's place on the baseline.</param>
public readonly record struct PlacedGlyph(ushort GlyphId, PointD Origin);
