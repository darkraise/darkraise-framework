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

    /// <summary>The advance of the digit zero, which <c>ch</c> reads.</summary>
    public float ZeroAdvance { get; init; }

    /// <summary>The distance from the baseline down to the top of the underline.</summary>
    public float UnderlineOffset { get; init; }

    /// <summary>The underline's thickness.</summary>
    public float UnderlineThickness { get; init; }

    /// <summary>The distance from the baseline up to the top of the strikeout line.</summary>
    public float StrikeoutOffset { get; init; }

    /// <summary>The strikeout line's thickness.</summary>
    public float StrikeoutThickness { get; init; }
}
