using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The Shapes tool's options strip (FR-TXT-07): which shape, its fill, its stroke, and — for a
/// rectangle — its corner radius.
///
/// <para><b>Fill and stroke are each a colour PLUS a flag</b>, because "no fill" is a real and common
/// answer that a colour alone cannot express. <see cref="ShapeContent"/> models it as a null
/// <c>PaintSpec</c>; a strip that only carried a colour would have to smuggle it as fully transparent,
/// which composites the same and reads differently in a saved file and in the layers panel.</para>
///
/// <para>Corner radius is offered for every kind rather than hidden for ellipses and lines, and
/// <see cref="ToContent"/> simply ignores it where it has no meaning — the same shape
/// <see cref="BrushOptionsViewModel.SupportsHardness"/> uses, so a strip rebuild is never needed just
/// because the kind changed.</para>
/// </summary>
public sealed class ShapeOptionsViewModel : ToolOptionsViewModel
{
    public const double MinStrokeWidth = 0.1;
    public const double MaxStrokeWidth = 1000.0;
    public const double MaxCornerRadius = 10_000.0;

    private ShapeKind _kind = ShapeKind.Rectangle;
    private ColorRgba _fill = new(0, 0, 0, 255);
    private bool _hasFill = true;
    private ColorRgba _stroke = new(0, 0, 0, 255);
    private bool _hasStroke;
    private double _strokeWidth = 2.0;
    private double _cornerRadius;

    public ShapeKind Kind
    {
        get => _kind;
        set => Set(ref _kind, value);
    }

    public ColorRgba Fill
    {
        get => _fill;
        set => Set(ref _fill, value);
    }

    public bool HasFill
    {
        get => _hasFill;
        set => Set(ref _hasFill, value);
    }

    public ColorRgba Stroke
    {
        get => _stroke;
        set => Set(ref _stroke, value);
    }

    public bool HasStroke
    {
        get => _hasStroke;
        set => Set(ref _hasStroke, value);
    }

    public double StrokeWidth
    {
        get => _strokeWidth;
        set => Set(ref _strokeWidth, Math.Clamp(value, MinStrokeWidth, MaxStrokeWidth));
    }

    /// <summary>Rectangles only; <see cref="ToContent"/> ignores it for the other kinds.</summary>
    public double CornerRadius
    {
        get => _cornerRadius;
        set => Set(ref _cornerRadius, Math.Clamp(value, 0, MaxCornerRadius));
    }

    /// <summary>Whether the corner-radius control has any effect on the current kind.</summary>
    public bool SupportsCornerRadius => _kind == ShapeKind.Rectangle;

    /// <summary>
    /// What a new gesture starts from. A line carries no fill however the strip is set — a bare
    /// <c>LineGeometry</c> has no region to fill, which <see cref="ShapeContent"/>'s own header states —
    /// so it is given a stroke even where the strip has none, or the drag would produce nothing at all.
    /// </summary>
    public ShapeCreateDescriptor ToDescriptor() =>
        new(
            _kind,
            _kind == ShapeKind.Line || !_hasFill ? null : new SolidPaint(_fill),
            _hasStroke || _kind == ShapeKind.Line ? NewStroke() : null,
            StartCap: default,
            EndCap: default,
            // Rectangles only; the descriptor ignores it for the other kinds. Threading it here is what
            // makes the strip's radius apply to a NEW shape — before v0.14 the geometry builder
            // hardcoded 0, so a rounded rectangle could only be made by drawing a square-cornered one
            // and then editing it, and the control silently did nothing on the way in.
            CornerRadius: _cornerRadius
        );

    /// <summary>
    /// Centre alignment and no dashes: the strip offers neither yet, and defaulting them here keeps the
    /// two construction sites above from drifting apart.
    /// </summary>
    private ShapeStroke NewStroke() =>
        new(new SolidPaint(_stroke), _strokeWidth, StrokeAlignment.Center, [], 0);

    /// <summary>The strip's settings applied to an EXISTING geometry, for editing a selected shape.</summary>
    public ShapeContent ToContent(ShapeGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        var shaped = geometry is RectangleGeometry rect
            ? rect with
            {
                CornerRadius = _cornerRadius,
            }
            : geometry;
        bool isLine = shaped is LineGeometry;
        return new ShapeContent(
            shaped,
            isLine || !_hasFill ? null : new SolidPaint(_fill),
            _hasStroke || isLine ? NewStroke() : null,
            Matrix3x2D.Identity
        );
    }

    /// <summary>
    /// Shows what is actually on the picture when a session re-enters a layer the app never authored —
    /// the same job <c>TextOptionsViewModel.LoadFrom</c> does for the styling strip.
    /// </summary>
    public void LoadFrom(ShapeContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Kind = content.Geometry switch
        {
            EllipseGeometry => ShapeKind.Ellipse,
            LineGeometry => ShapeKind.Line,
            _ => ShapeKind.Rectangle,
        };
        if (content.Geometry is RectangleGeometry rect)
            CornerRadius = rect.CornerRadius;
        HasFill = content.Fill is not null;
        if (content.Fill is SolidPaint fill)
            Fill = fill.Color;
        HasStroke = content.Stroke is not null;
        if (content.Stroke is { } stroke)
        {
            StrokeWidth = stroke.Width;
            if (stroke.Paint is SolidPaint strokePaint)
                Stroke = strokePaint.Color;
        }
    }

    public override void Load(ToolOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var saved = settings.Shape;
        // Assigned through the properties so bindings refresh and clamping applies.
        Kind = saved.Kind;
        Fill = new ColorRgba(saved.FillR, saved.FillG, saved.FillB, saved.FillA);
        HasFill = saved.HasFill;
        Stroke = new ColorRgba(saved.StrokeR, saved.StrokeG, saved.StrokeB, saved.StrokeA);
        HasStroke = saved.HasStroke;
        StrokeWidth = saved.StrokeWidth;
        CornerRadius = saved.CornerRadius;
    }

    public override void Persist(IEditorSettingsStore prefs)
    {
        ArgumentNullException.ThrowIfNull(prefs);
        prefs.Update(s =>
            s with
            {
                ToolOptions = s.ToolOptions with
                {
                    Shape = new ShapeOptions(
                        Kind,
                        Fill.R,
                        Fill.G,
                        Fill.B,
                        Fill.A,
                        HasFill,
                        Stroke.R,
                        Stroke.G,
                        Stroke.B,
                        Stroke.A,
                        HasStroke,
                        StrokeWidth,
                        CornerRadius
                    ),
                },
            }
        );
    }
}
