namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A titled rectangle painted behind the graph, grouping a region of the canvas visually.
/// <para/>
/// Deliberately not a node: it has no handles, takes part in no connection, and nothing routes to
/// it. Modelling it as a node would make every connection, routing, resize and minimap path handle
/// a kind of node that can do none of those things.
/// </summary>
public sealed class GraphAnnotation
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    private float _x;
    private float _y;

    public float X
    {
        get => _x;
        set
        {
            if (_x == value)
                return;
            _x = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    public float Y
    {
        get => _y;
        set
        {
            if (_y == value)
                return;
            _y = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private float _width = 200f;
    private float _height = 120f;

    /// <summary>
    /// Width in graph units. Must be positive: a zero or negative rectangle paints nothing and
    /// hit-tests as a miss, so it would read as the annotation having vanished, with no error.
    /// </summary>
    public float Width
    {
        get => _width;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            if (_width == value)
                return;
            _width = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    /// <summary>Height in graph units. Guarded like <see cref="Width"/>.</summary>
    public float Height
    {
        get => _height;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            if (_height == value)
                return;
            _height = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private string? _text;

    /// <summary>The caption drawn inside the rectangle. Null draws none.</summary>
    public string? Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private Color? _fill;

    /// <summary>Overrides the themed fill when set. Null takes the theme's.</summary>
    public Color? Fill
    {
        get => _fill;
        set
        {
            if (Nullable.Equals(_fill, value))
                return;
            _fill = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private Color? _stroke;

    /// <summary>Overrides the themed border colour when set. Null takes the theme's.</summary>
    public Color? Stroke
    {
        get => _stroke;
        set
        {
            if (Nullable.Equals(_stroke, value))
                return;
            _stroke = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private Color? _textColor;

    /// <summary>Overrides the caption's colour when set. Null takes the theme's muted foreground.</summary>
    public Color? TextColor
    {
        get => _textColor;
        set
        {
            if (Nullable.Equals(_textColor, value))
                return;
            _textColor = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private string? _fontFamily;

    /// <summary>Overrides the caption's family when set. Null takes the theme's.</summary>
    public string? FontFamily
    {
        get => _fontFamily;
        set
        {
            if (_fontFamily == value)
                return;
            _fontFamily = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private float? _fontSize;

    /// <summary>Overrides the caption's size when set. Null takes the theme's caption size.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A non-positive size, which would paint nothing
    /// and read as a disappeared caption rather than as a bad value.</exception>
    public float? FontSize
    {
        get => _fontSize;
        set
        {
            if (value is { } size && size <= 0f)
                throw new ArgumentOutOfRangeException(nameof(value), size, "Font size must be positive.");
            if (Nullable.Equals(_fontSize, value))
                return;
            _fontSize = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private bool _bold;

    /// <summary>Draws the caption bold.</summary>
    public bool Bold
    {
        get => _bold;
        set
        {
            if (_bold == value)
                return;
            _bold = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private bool _italic;

    /// <summary>Draws the caption italic.</summary>
    public bool Italic
    {
        get => _italic;
        set
        {
            if (_italic == value)
                return;
            _italic = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private bool _underline;

    /// <summary>Draws the caption underlined.</summary>
    public bool Underline
    {
        get => _underline;
        set
        {
            if (_underline == value)
                return;
            _underline = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private DashStyle _borderDash = DashStyle.Solid;

    /// <summary>
    /// The border's dash pattern. <see cref="DashStyle.Solid"/> — the default — draws an unbroken
    /// edge, which is what every existing annotation gets.
    /// <para>
    /// A dashed border is stroked as a path rather than through
    /// <c>FillRoundedRectWithBorder</c>, which has no dash to give it; the painter splits the fill
    /// from the stroke for exactly that case.
    /// </para>
    /// </summary>
    public DashStyle BorderDash
    {
        get => _borderDash;
        set
        {
            if (_borderDash == value)
                return;
            _borderDash = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private float _borderWidth = 1f;

    /// <summary>The border's weight in graph units. A selected annotation still draws its own.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A negative width.</exception>
    public float BorderWidth
    {
        get => _borderWidth;
        set
        {
            if (value < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Border width cannot be negative.");
            if (_borderWidth.Equals(value))
                return;
            _borderWidth = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private float? _cornerRadius;

    /// <summary>Overrides the corner radius when set. Null takes the theme's medium radius.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A negative radius.</exception>
    public float? CornerRadius
    {
        get => _cornerRadius;
        set
        {
            if (value is { } radius && radius < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), radius, "Corner radius cannot be negative.");
            if (Nullable.Equals(_cornerRadius, value))
                return;
            _cornerRadius = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private int _textHAlign;

    /// <summary>
    /// The caption's horizontal placement in <see cref="IDrawingContext.DrawText"/>'s convention:
    /// 0 near, 1 centre, 2 far. Clamped rather than validated, because this is a presentation knob
    /// and an out-of-range value should place the text, not throw at a caller far from the cause.
    /// <para>
    /// NOT the same numbering as Delphi's <c>TAlignment</c>, which is (left, right, centre) and so
    /// disagrees with this at 1 and 2. A caller mapping a stored file field onto this must convert
    /// deliberately, and P5's corpus probe found the file's own alignment fields unpinnable.
    /// </para>
    /// </summary>
    public int TextHAlign
    {
        get => _textHAlign;
        set
        {
            int clamped = Math.Clamp(value, 0, 2);
            if (_textHAlign == clamped)
                return;
            _textHAlign = clamped;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private int _textVAlign;

    /// <summary>The caption's vertical placement: 0 near, 1 centre, 2 far. Clamped, as
    /// <see cref="TextHAlign"/> is.</summary>
    public int TextVAlign
    {
        get => _textVAlign;
        set
        {
            int clamped = Math.Clamp(value, 0, 2);
            if (_textVAlign == clamped)
                return;
            _textVAlign = clamped;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private bool _filled = true;

    /// <summary>Whether the body is painted at all. False leaves the graph showing through.</summary>
    public bool Filled
    {
        get => _filled;
        set
        {
            if (_filled == value)
                return;
            _filled = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private bool _bordered = true;

    /// <summary>Whether the border is painted. False still draws one while selected, because the
    /// selection ring is how a borderless note stays grabbable.</summary>
    public bool Bordered
    {
        get => _bordered;
        set
        {
            if (_bordered == value)
                return;
            _bordered = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    private bool _visible = true;

    public bool Visible
    {
        get => _visible;
        set
        {
            if (_visible == value)
                return;
            _visible = value;
            Owner?.OnAnnotationChanged(this);
        }
    }

    public bool Selectable { get; set; } = true;

    public bool Deletable { get; set; } = true;

    /// <summary>Whether a selected annotation may be dragged by its body. Gates the gesture only; the API always writes.</summary>
    public bool Movable { get; set; } = true;

    /// <summary>Whether a selected annotation shows corner handles and may be resized by them.</summary>
    public bool Resizable { get; set; } = true;

    internal GraphBounds Bounds => new(_x, _y, _width, _height);

    /// <summary>Write all four components. Each setter notifies; the graph coalesces the repaints.</summary>
    internal void SetBounds(GraphBounds bounds)
    {
        X = bounds.X;
        Y = bounds.Y;
        Width = bounds.Width;
        Height = bounds.Height;
    }

    /// <summary>
    /// Whether this is the graph's selected annotation. Set only through the graph's
    /// <c>SelectAnnotation</c> — see <see cref="GraphNode.Selected"/> for why a flag set from
    /// outside would strand itself. (Named in prose rather than as a cref: that method does not
    /// exist until a later change, and a cref to it would warn here.)
    /// </summary>
    public bool Selected { get; internal set; }

    /// <summary>Consumer state, like <see cref="GraphNode.Tag"/>. Not serialized.</summary>
    public object? Tag { get; set; }

    internal NodeGraph? Owner { get; set; }
}
