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
    }

    private readonly Shape _shape;
    private readonly float _x,
        _y,
        _width,
        _height,
        _radius;

    private ShapePath(Shape shape, float x, float y, float width, float height, float radius = 0)
    {
        _shape = shape;
        _x = x;
        _y = y;
        _width = width;
        _height = height;
        _radius = radius;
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
                path.AddRoundedRect(_x, _y, _width, _height, _radius);
                break;
            case Shape.Ellipse:
                path.AddEllipse(_x, _y, _width, _height);
                break;
        }
    }
}
