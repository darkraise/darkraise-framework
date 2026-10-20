using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// An <see cref="IDrawingContext"/> that records every <see cref="FillRectangle"/>, <see cref="DrawRectangle(float, float, float, float, Color, float)"/>,
/// <see cref="DrawText"/>, <see cref="FillPath"/>, <see cref="StrokePath"/>, <see cref="FillRoundedRect"/>, <see cref="DrawBoxShadow"/>, <see cref="DrawLine"/> and <see cref="SetClipRoundedRect"/> call and otherwise draws nothing, mirroring <see cref="HeadlessDrawingContext"/>'s "no device in a unit
/// test" reasoning. <see cref="HistogramPainter"/> is pure and only ever fills rectangles, and the compare
/// badge only ever fills a rounded rect and draws its caption, so recording those two members is enough to
/// assert what either painted without a real Direct2D/GDI+ backend.
/// </summary>
public sealed class RecordingDrawingContext : IDrawingContext
{
    public sealed record Fill(float X, float Y, float W, float H, Color Color);

    public sealed record Text(string Value, float X, float Y, float W, float H, Color Color);

    public sealed record RoundedFill(float X, float Y, float W, float H, float Radius, Color Color);

    public sealed record Shadow(float X, float Y, float W, float H, float Radius, BoxShadow Value);

    public sealed record Line(float X1, float Y1, float X2, float Y2, Color Color, float Thickness);

    public sealed record Outline(float X, float Y, float W, float H, Color Color, float Thickness);

    /// <summary>A filled or stroked path: the points it was built from (an ellipse contributes its bounding box's two
    /// corners), the colour and, for a stroke, the thickness.</summary>
    public sealed record PathPaint(IReadOnlyList<(float X, float Y)> Points, Color Color, float Thickness, bool Filled);

    public sealed record Ellipse(float X, float Y, float W, float H, Color Color, float Thickness, bool Filled);

    public sealed record Image(byte[] Pixels, int Width, int Height, float X, float Y, float W, float H);

    public sealed record RoundedClip(float X, float Y, float W, float H, CornerRadius Radius);

    public sealed record Checkerboard(
        float X,
        float Y,
        float W,
        float H,
        float OriginX,
        float OriginY,
        float Square,
        Color Base,
        Color Alternate
    );

    /// <summary>Every checkerboard fill. Its squares are also expanded into <see cref="Fills"/>, as a context that
    /// cannot tile would draw them.</summary>
    public List<Checkerboard> Checkerboards { get; } = [];

    /// <summary>Every recorded paint, in the order it was drawn, for tests that assert what paints over what.</summary>
    public List<object> Calls { get; } = [];

    public List<Fill> Fills { get; } = [];

    public List<Outline> RoundedOutlines { get; } = [];

    public List<Image> Images { get; } = [];

    public List<PathPaint> Paths { get; } = [];

    public List<Outline> Outlines { get; } = [];

    public List<Outline> DashedOutlines { get; } = [];

    public List<Ellipse> Ellipses { get; } = [];

    public List<RoundedFill> RoundedFills { get; } = [];

    public List<Shadow> Shadows { get; } = [];

    public List<Line> Lines { get; } = [];

    public List<Text> Texts { get; } = [];

    public List<RoundedClip> RoundedClips { get; } = [];

    /// <summary>Every opacity pushed, in order.</summary>
    public List<float> OpacityPushes { get; } = [];

    /// <summary>Pushed and not yet popped; zero once painting is balanced.</summary>
    public int OpenOpacityLayers { get; private set; }

    /// <summary>The text drawn while at least one opacity layer was open.</summary>
    public List<string> DimmedTexts { get; } = [];

    /// <summary>The text drawn with trimming on, which ends in an ellipsis where it does not fit.</summary>
    public List<string> TrimmedTexts { get; } = [];

    private void Record<T>(List<T> list, T call)
        where T : notnull
    {
        list.Add(call);
        Calls.Add(call);
    }

    public void FillRectangle(float x, float y, float w, float h, Color color) => Record(Fills, new Fill(x, y, w, h, color));

    public void FillCheckerboard(
        float x,
        float y,
        float w,
        float h,
        float originX,
        float originY,
        float square,
        Color baseTone,
        Color alternate
    )
    {
        Checkerboards.Add(new Checkerboard(x, y, w, h, originX, originY, square, baseTone, alternate));
        CheckerboardFill.FillSquares(this, x, y, w, h, originX, originY, square, baseTone, alternate);
    }

    public void FillRoundedRect(float x, float y, float w, float h, float radius, Color color) =>
        Record(RoundedFills, new RoundedFill(x, y, w, h, radius, color));

    public void FillRoundedRectWithBorder(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color background,
        Color border,
        float borderWidth = 1f
    ) { }

    public void FillEllipse(float x, float y, float w, float h, Color color) =>
        Record(Ellipses, new Ellipse(x, y, w, h, color, 0f, Filled: true));

    public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness = 1f) =>
        Record(Outlines, new Outline(x, y, w, h, color, thickness));

    public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness, in DashStyle dash) =>
        Record(DashedOutlines, new Outline(x, y, w, h, color, thickness));

    public void DrawRoundedRect(float x, float y, float w, float h, float radius, Color color, float thickness = 1f) =>
        Record(RoundedOutlines, new Outline(x, y, w, h, color, thickness));

    public void DrawImageData(
        byte[] bgraPremultiplied,
        int width,
        int height,
        float dx,
        float dy,
        float dw,
        float dh,
        float opacity = 1f
    ) => Record(Images, new Image(bgraPremultiplied, width, height, dx, dy, dw, dh));

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f) =>
        Record(Lines, new Line(x1, y1, x2, y2, color, thickness));

    public void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f) =>
        Record(Ellipses, new Ellipse(x, y, w, h, color, thickness, Filled: false));

    public void DrawText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        Color color,
        float x,
        float y,
        float w,
        float h,
        int hAlign = 0,
        int vAlign = 0,
        bool wordWrap = false,
        bool trim = false
    )
    {
        AddText(text, x, y, w, h, color);
        if (trim)
            TrimmedTexts.Add(text);
    }

    private void AddText(string text, float x, float y, float w, float h, Color color)
    {
        Record(Texts, new Text(text, x, y, w, h, color));
        if (OpenOpacityLayers > 0)
            DimmedTexts.Add(text);
    }

    public (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f,
        bool wordWrap = false
    ) => (0f, 0f);

    public IPathBuilder CreatePath() => new PointPath();

    public void FillPath(IPathBuilder path, Color color) => Record(Paths, new PathPaint(PointsOf(path), color, 0f, Filled: true));

    public void StrokePath(IPathBuilder path, Color color, float thickness = 1f, int lineCap = 0, int lineJoin = 0) =>
        Record(Paths, new PathPaint(PointsOf(path), color, thickness, Filled: false));

    private static IReadOnlyList<(float X, float Y)> PointsOf(IPathBuilder path) => path is PointPath p ? [.. p.Points] : [];

    public uint SaveState() => 0;

    public void RestoreState(uint state) { }

    public void SetClip(int x, int y, int w, int h) { }

    public void SetClipRoundedRect(float x, float y, float w, float h, CornerRadius radius) =>
        Record(RoundedClips, new RoundedClip(x, y, w, h, radius));

    public void ResetClip() { }

    public void Translate(float dx, float dy) { }

    public void Scale(float sx, float sy) { }

    public void Rotate(float angle) { }

    public void ResetTransform() { }

    public (float X, float Y) TransformPoint(float x, float y) => (x, y);

    public void FillRoundedRectSides(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundLeft,
        bool roundRight
    ) { }

    public void FillRoundedRectTopBottom(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundTop,
        bool roundBottom
    ) { }

    public void SetClipPath(IPathBuilder path) { }

    public void PushOpacity(float opacity)
    {
        OpacityPushes.Add(opacity);
        OpenOpacityLayers++;
    }

    public void PopOpacity() => OpenOpacityLayers--;

    public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow) =>
        Record(Shadows, new Shadow(x, y, w, h, radius, shadow));

    public void Dispose() { }

    private sealed class PointPath : IPathBuilder
    {
        public List<(float X, float Y)> Points { get; } = [];

        public void MoveTo(float x, float y) => Points.Add((x, y));

        public void LineTo(float x, float y) => Points.Add((x, y));

        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle) { }

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) => Points.Add((x, y));

        public void AddLine(float x1, float y1, float x2, float y2)
        {
            Points.Add((x1, y1));
            Points.Add((x2, y2));
        }

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) { }

        public void AddEllipse(float x, float y, float w, float h)
        {
            Points.Add((x, y));
            Points.Add((x + w, y + h));
        }

        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2)
        {
            Points.Add((x1, y1));
            Points.Add((x2, y2));
        }

        public void CloseFigure() { }

        public void StartFigure() { }

        public void AddRoundedRect(float x, float y, float w, float h, float radius) { }

        public void Dispose() { }
    }
}
