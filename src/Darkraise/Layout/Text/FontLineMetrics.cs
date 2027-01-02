namespace Darkraise.Layout.Text;

/// <summary>A font's line metrics in CSS pixels, at the size it was resolved for.</summary>
public readonly record struct FontLineMetrics
{
    /// <summary>The distance from the baseline up to the top of the line, positive.</summary>
    public float Ascent { get; init; }

    /// <summary>The distance from the baseline down to the bottom of the line, positive.</summary>
    public float Descent { get; init; }

    /// <summary>The extra space the font puts between lines.</summary>
    public float LineGap { get; init; }

    /// <summary>The height of the lowercase x, which <c>ex</c> and <c>vertical-align: middle</c> read.</summary>
    public float XHeight { get; init; }

    /// <summary>The height of a capital letter, which <c>text-box</c> reads.</summary>
    public float CapHeight { get; init; }

    /// <summary>The advance of the digit zero, which <c>ch</c> reads.</summary>
    public float ZeroAdvance { get; init; }

    /// <summary>
    /// The advance of an average character, which text fields and text areas are sized by; 0 when unknown, and
    /// <see cref="ZeroAdvance"/> then takes its place.
    /// </summary>
    public float AverageAdvance { get; init; }

    /// <summary>The width of the box around all the font's glyphs, which a text field makes room for; 0 when unknown.</summary>
    public float MaxAdvance { get; init; }

    /// <summary>The distance from the baseline down to the top of the underline.</summary>
    public float UnderlineOffset { get; init; }

    /// <summary>The underline's thickness.</summary>
    public float UnderlineThickness { get; init; }

    /// <summary>The distance from the baseline up to the top of the strikeout line.</summary>
    public float StrikeoutOffset { get; init; }

    /// <summary>The strikeout line's thickness.</summary>
    public float StrikeoutThickness { get; init; }

    // The ascent and the descent in whole pixels, as lines have them.
    internal (float Ascent, float Descent) Whole => (FontInfo.Rounded(Ascent, 1), FontInfo.Rounded(Descent, 1));

    // How far below the baseline the middle of the letters is, on which upright ones stand: mostly above it.
    internal float Middle
    {
        get
        {
            (float ascent, float descent) = Whole;
            return MathF.Ceiling((ascent + descent) / 2) - ascent;
        }
    }
}
