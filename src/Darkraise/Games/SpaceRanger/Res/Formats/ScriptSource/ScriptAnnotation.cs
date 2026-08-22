namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

/// <summary>
/// A typed view over one <see cref="ScriptRect"/>. The underlying store stays a raw field dictionary
/// so the ten keys nothing interprets — alignment, border style, fill style and their coefficients —
/// round-trip untouched; this exposes only what a canvas needs to draw the rectangle.
/// <para/>
/// Reads and writes go straight through to <see cref="ScriptRect.Fields"/>, so a view is a cheap
/// wrapper and never a copy that could drift from the document.
/// </summary>
public sealed class ScriptAnnotation(ScriptRect source)
{
    public ScriptRect Source { get; } = source;

    public int Left
    {
        get => ScriptPayload.Int(Source.Fields, "Rect.Left");
        set => ScriptPayload.SetInt(Source.Fields, "Rect.Left", value);
    }

    public int Top
    {
        get => ScriptPayload.Int(Source.Fields, "Rect.Top");
        set => ScriptPayload.SetInt(Source.Fields, "Rect.Top", value);
    }

    public int Right
    {
        get => ScriptPayload.Int(Source.Fields, "Rect.Right");
        set => ScriptPayload.SetInt(Source.Fields, "Rect.Right", value);
    }

    public int Bottom
    {
        get => ScriptPayload.Int(Source.Fields, "Rect.Bottom");
        set => ScriptPayload.SetInt(Source.Fields, "Rect.Bottom", value);
    }

    /// <summary>Derived, not stored: the format keeps two corners, not an origin and a size.</summary>
    public int Width => Right - Left;

    public int Height => Bottom - Top;

    public string Text
    {
        get => ScriptPayload.Text(Source.Fields, "Text");
        set => ScriptPayload.SetText(Source.Fields, "Text", value);
    }

    /// <summary>The caption colour. Stored under <c>Color</c> — not <c>FColor</c>, which is the fill.</summary>
    public int TextColor
    {
        get => ScriptPayload.Int(Source.Fields, "Color");
        set => ScriptPayload.SetInt(Source.Fields, "Color", value);
    }

    public int FillColor
    {
        get => ScriptPayload.Int(Source.Fields, "FColor");
        set => ScriptPayload.SetInt(Source.Fields, "FColor", value);
    }

    public int BorderColor
    {
        get => ScriptPayload.Int(Source.Fields, "BColor");
        set => ScriptPayload.SetInt(Source.Fields, "BColor", value);
    }

    public string FontName
    {
        get => ScriptPayload.Text(Source.Fields, "Font");
        set => ScriptPayload.SetText(Source.Fields, "Font", value);
    }

    public int FontSize
    {
        get => ScriptPayload.Int(Source.Fields, "FontSize");
        set => ScriptPayload.SetInt(Source.Fields, "FontSize", value);
    }

    public bool Bold
    {
        get => ScriptPayload.Bool(Source.Fields, "fsBold");
        set => ScriptPayload.SetBool(Source.Fields, "fsBold", value);
    }

    public bool Italic
    {
        get => ScriptPayload.Bool(Source.Fields, "fsItalic");
        set => ScriptPayload.SetBool(Source.Fields, "fsItalic", value);
    }

    public bool Underline
    {
        get => ScriptPayload.Bool(Source.Fields, "fsUnderline");
        set => ScriptPayload.SetBool(Source.Fields, "fsUnderline", value);
    }
}
