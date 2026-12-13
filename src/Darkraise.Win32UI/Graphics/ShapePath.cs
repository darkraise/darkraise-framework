namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Graphics.Direct2D;

// Immutable local-space paths. Only the geometry is shared. Brushes, transforms,
// stroke styles and clip lifetimes still belong to each individual draw.
internal readonly record struct ShapePath
{
    private enum Shape
    {
        RoundedRect,
        Ellipse,
        Arc,
    }

    private readonly Shape _shape;
    private readonly float _x,
        _y,
        _width,
        _height,
        _parameter,
        _sweep;

    private ShapePath(Shape shape, float x, float y, float width, float height, float parameter = 0, float sweep = 0)
    {
        _shape = shape;
        _x = x;
        _y = y;
        _width = width;
        _height = height;
        _parameter = parameter;
        _sweep = sweep;
    }

    internal static void ClipRoundedRect(IDrawingContext ctx, float x, float y, float width, float height, float radius)
    {
        var shape = new ShapePath(Shape.RoundedRect, x, y, width, height, radius);
        if (ctx is Direct2DDrawingContext native)
        {
            native.SetClipPath(native.GetShapePath(shape));
            return;
        }
        using var path = ctx.CreatePath();
        shape.Build(path);
        ctx.SetClipPath(path);
    }

    internal static ShapePath Ellipse(float x, float y, float width, float height) => new(Shape.Ellipse, x, y, width, height);

    internal static ShapePath Arc(float x, float y, float width, float height, float start, float sweep) =>
        new(Shape.Arc, x, y, width, height, start, sweep);

    internal void Stroke(IDrawingContext ctx, Color color, float thickness, int lineCap)
    {
        if (ctx is Direct2DDrawingContext native)
        {
            native.StrokePath(native.GetShapePath(this), color, thickness, lineCap);
            return;
        }
        using var path = ctx.CreatePath();
        Build(path);
        ctx.StrokePath(path, color, thickness, lineCap);
    }

    internal void Build(IPathBuilder path)
    {
        switch (_shape)
        {
            case Shape.RoundedRect:
                path.AddRoundedRect(_x, _y, _width, _height, _parameter);
                break;
            case Shape.Ellipse:
                path.AddEllipse(_x, _y, _width, _height);
                break;
            case Shape.Arc:
                float rx = _width / 2f,
                    ry = _height / 2f;
                float radians = _parameter * MathF.PI / 180f;
                path.MoveTo(_x + rx + rx * MathF.Cos(radians), _y + ry + ry * MathF.Sin(radians));
                path.AddArc(_x, _y, _width, _height, _parameter, _sweep);
                break;
        }
    }
}
