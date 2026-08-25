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
