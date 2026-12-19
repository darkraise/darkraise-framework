namespace Darkraise.Text.Shaping;

/// <summary>The direction glyphs advance in, with HarfBuzz's <c>hb_direction_t</c> values.</summary>
public enum ShapingDirection
{
    /// <summary>Horizontal, left to right.</summary>
    LeftToRight = 4,

    /// <summary>Horizontal, right to left; the glyph run lists the glyphs left to right all the same.</summary>
    RightToLeft = 5,

    /// <summary>Vertical, top to bottom.</summary>
    TopToBottom = 6,

    /// <summary>Vertical, bottom to top.</summary>
    BottomToTop = 7,
}
