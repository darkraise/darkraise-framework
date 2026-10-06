using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// An <see cref="IDrawingContext"/> that records every <see cref="FillRectangle"/> and <see cref="DrawText"/>
/// call and otherwise draws nothing, mirroring <see cref="HeadlessDrawingContext"/>'s "no device in a unit
/// test" reasoning. <see cref="HistogramPainter"/> is pure and only ever fills rectangles, and the compare
/// badge only ever fills a rounded rect and draws its caption, so recording those two members is enough to
/// assert what either painted without a real Direct2D/GDI+ backend.
/// </summary>
public sealed class RecordingDrawingContext : IDrawingContext
{
    public sealed record Fill(float X, float Y, float W, float H, Color Color);

    public sealed record Text(string Value, float X, float Y, float W, float H, Color Color);

    public List<Fill> Fills { get; } = [];

    public List<Text> Texts { get; } = [];

    public void FillRectangle(float x, float y, float w, float h, Color color) =>
        Fills.Add(new Fill(x, y, w, h, color));

    public void FillRoundedRect(float x, float y, float w, float h, float radius, Color color) { }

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

    public void FillEllipse(float x, float y, float w, float h, Color color) { }

    public void DrawRectangle(
        float x,
        float y,
        float w,
        float h,
        Color color,
        float thickness = 1f
    ) { }

    public void DrawRoundedRect(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        float thickness = 1f
    ) { }

    public void DrawLine(
        float x1,
        float y1,
        float x2,
        float y2,
        Color color,
        float thickness = 1f
    ) { }

    public void DrawEllipse(
        float x,
        float y,
        float w,
        float h,
        Color color,
        float thickness = 1f
    ) { }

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
    ) => Texts.Add(new Text(text, x, y, w, h, color));

    public (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f,
        bool wordWrap = false
    ) => (0f, 0f);

    public IPathBuilder CreatePath() => new NoPath();

    public void FillPath(IPathBuilder path, Color color) { }

    public void StrokePath(
        IPathBuilder path,
        Color color,
        float thickness = 1f,
        int lineCap = 0,
        int lineJoin = 0
    ) { }

    public uint SaveState() => 0;

    public void RestoreState(uint state) { }

    public void SetClip(int x, int y, int w, int h) { }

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

    public void PushOpacity(float opacity) { }

    public void PopOpacity() { }

    public void DrawBoxShadow(
        float x,
        float y,
        float w,
        float h,
        float radius,
        BoxShadow shadow
    ) { }

    public void Dispose() { }

    private sealed class NoPath : IPathBuilder
    {
        public void MoveTo(float x, float y) { }

        public void LineTo(float x, float y) { }

        public void ArcTo(
            float x,
            float y,
            float w,
            float h,
            float startAngle,
            float sweepAngle
        ) { }

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) { }

        public void AddLine(float x1, float y1, float x2, float y2) { }

        public void AddArc(
            float x,
            float y,
            float w,
            float h,
            float startAngle,
            float sweepAngle
        ) { }

        public void AddEllipse(float x, float y, float w, float h) { }

        public void AddBezier(
            float x1,
            float y1,
            float cx1,
            float cy1,
            float cx2,
            float cy2,
            float x2,
            float y2
        ) { }

        public void CloseFigure() { }

        public void StartFigure() { }

        public void AddRoundedRect(float x, float y, float w, float h, float radius) { }

        public void Dispose() { }
    }
}
