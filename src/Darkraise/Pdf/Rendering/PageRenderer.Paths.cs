// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxge/cfx_renderdevice.cpp, core/fxge/agg/cfx_agg_devicedriver.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

// Lines and areas.
internal sealed partial class PageRenderer
{
    // The steps that making and filling a point of a line's outline takes.
    private const int OutlinePointCost = 16;

    private static readonly Stroke Hairline = new(0);

    private void DrawPath(PathObject path, DrawingState state, in Matrix3x2 toPixels, RectI place)
    {
        Matrix3x2 matrix = path.Matrix * toPixels;
        if (!IsUsable(matrix))
            return;
        _work.Charge(path.Path.Points.Length);
        bool isFilled = path.Fill is not null,
            isStroked = path.LineWidth is not null;
        // The line hides the area under it even where it is not opaque.
        bool isKnockout = isFilled && isStroked && state.StrokeAlpha < 1;
        bool isWhole = isFilled && isStroked && TryBeginWhole(state, toPixels, place, isKnockout);
        if (!isWhole)
            SetEffects(state, toPixels, place);
        if (path.Fill is { } rule)
        {
            _canvas.Opacity = state.FillAlpha;
            if (GetPattern(state.Fill) is { } pattern)
                FillPattern(pattern, state.Fill, state.Transfer, toPixels, () => ClipTo(path, rule, matrix));
            else if (GetColor(state.Fill, state) is { } color)
                Fill(path, rule, matrix, new SolidPaint(color));
        }

        if (path.LineWidth is { } width)
        {
            _canvas.Opacity = state.StrokeAlpha;
            Stroke pen = GetPen(state, width, matrix);
            if (GetPattern(state.Stroke) is { } pattern)
            {
                FillPattern(
                    pattern,
                    state.Stroke,
                    state.Transfer,
                    toPixels,
                    () => Clip(GetOutline(path.Path.ToGraphics(Matrix3x2.Identity), pen, matrix), FillRule.NonZero)
                );
            }
            else if (GetColor(state.Stroke, state) is { } color)
            {
                StrokePath(path.Path.ToGraphics(Matrix3x2.Identity), pen, matrix, new SolidPaint(color));
            }
        }

        if (isWhole)
            _canvas.EndGroup();
    }

    private void ClipTo(PathObject path, FillRule rule, in Matrix3x2 matrix)
    {
        if (path.Path.GetRectangle(matrix) is { } rectangle)
            Clip(Pixels.Around(rectangle));
        else
            Clip(path.Path.ToGraphics(matrix), rule);
    }

    private void Fill(PathObject path, FillRule rule, in Matrix3x2 matrix, SolidPaint paint)
    {
        bool isAlone = path.LineWidth is null;
        ReadOnlySpan<PathPoint> points = path.Path.Points;
        if (isAlone && points.Length == 2)
        {
            _canvas.Stroke(path.Path.ToGraphics(matrix), Hairline, paint);
            return;
        }

        if (isAlone && !_isInGlyph && path.Path.GetRectangle(matrix) is { } rectangle)
        {
            RectI pixels = RectI.Intersect(Pixels.Filled(rectangle), _canvas.ClipBounds);
            _canvas.Fill(GraphicsPath.Rectangle(ToRectangle(pixels)), paint);
            return;
        }

        if (isAlone)
            DrawFlatParts(points, matrix, paint);
        _canvas.Fill(path.Path.ToGraphics(matrix), paint, rule);
    }

    // Parts without an area, which many files draw lines with, are seen as faint lines.
    private void DrawFlatParts(ReadOnlySpan<PathPoint> points, in Matrix3x2 matrix, SolidPaint paint)
    {
        const float Faint = 0.25f;
        PathBuilder faint = new(),
            clear = new();
        for (int start = 0, end; start < points.Length; start = end)
        {
            end = start + 1;
            while (end < points.Length && points[end].Step != PathStep.Move)
                end++;
            ReadOnlySpan<PathPoint> part = points[start..end];
            AddFlatLines(part, matrix, part.Length == 3 && part[0].Position != part[2].Position ? clear : faint);
        }

        double opacity = _canvas.Opacity;
        _canvas.Stroke(clear.ToPath(), Hairline, paint);
        _canvas.Opacity = opacity * Faint;
        _canvas.Stroke(faint.ToPath(), Hairline, paint);
        _canvas.Opacity = opacity;
    }

    // The lines of a part that go back over themselves.
    private static void AddFlatLines(ReadOnlySpan<PathPoint> part, Matrix3x2 matrix, PathBuilder lines)
    {
        int count = part.Length;
        if (count < 2)
            return;
        bool isStraight = true;
        foreach (PathPoint point in part[1..])
            isStraight &= point.Step == PathStep.Line;
        if (count == 2 || (count == 3 && part[0].Position == part[2].Position))
        {
            if (isStraight)
                Add(part[0].Position, part[1].Position);
            return;
        }

        bool goesBack = isStraight && count % 2 == 1;
        for (int i = 0; i < count / 2 && goesBack; i++)
            goesBack = part[i].Position == part[^(i + 1)].Position;
        if (goesBack)
        {
            for (int i = 0; i < count / 2; i++)
                Add(part[i].Position, part[i + 1].Position);
            return;
        }

        for (int i = 1; i < count; i++)
        {
            PathPoint next = part[(i + 1) % count];
            if (part[i].Step != PathStep.Line || next.Step != PathStep.Line)
                continue;
            Vector2 before = part[i - 1].Position - part[i].Position,
                after = next.Position - part[i].Position;
            if (Vector2.Dot(before, after) > 0 && before.Y * after.X == after.Y * before.X)
            {
                bool isBeforeShorter = before.LengthSquared() < after.LengthSquared();
                Add(part[i].Position, isBeforeShorter ? part[i - 1].Position : next.Position);
            }
        }

        void Add(Vector2 from, Vector2 to)
        {
            if (from == to)
                return;
            (from, to) = (Vector2.Transform(from, matrix), Vector2.Transform(to, matrix));
            lines.MoveTo(from.X, from.Y).LineTo(to.X, to.Y);
        }
    }

    private void StrokePath(GraphicsPath path, Stroke pen, in Matrix3x2 matrix, Paint paint)
    {
        GraphicsPath outline = GetOutline(path, pen, matrix);
        _canvas.Matrix = ToCanvas(matrix);
        _canvas.FillOutline(outline, paint);
        _canvas.Matrix = Matrix3x2D.Identity;
    }

    // What the pen draws, in pixels. A single line can have millions of dashes.
    private GraphicsPath GetOutline(GraphicsPath path, Stroke pen, in Matrix3x2 matrix)
    {
        _canvas.Matrix = ToCanvas(matrix);
        GraphicsPath outline = _canvas.GetOutline(path, pen, _work.Left / OutlinePointCost);
        _canvas.Matrix = Matrix3x2D.Identity;
        _work.Charge((long)outline.Points.Length * OutlinePointCost);
        return outline;
    }

    private static RectD ToRectangle(RectI pixels) => new(pixels.X, pixels.Y, pixels.Width, pixels.Height);

    // No line is thinner than a pixel.
    private Stroke GetPen(DrawingState state, float width, in Matrix3x2 matrix)
    {
        const float LeastCycle = 0.1f,
            LeastDash = 0.000001f;
        float scale = PdfMatrix.GetScale(matrix);
        width = Math.Max(Math.Abs(width), 1 / scale);
        double[] dashes = [];
        if (state.Dashes.Length > 0)
        {
            // A list of odd length is gone through twice, dashes and gaps changing places.
            _work.Charge(state.Dashes.Length);
            dashes = new double[state.Dashes.Length % 2 == 0 ? state.Dashes.Length : state.Dashes.Length * 2];
            for (int i = 0; i < dashes.Length; i++)
            {
                float length = state.Dashes[i % state.Dashes.Length];
                dashes[i] = i % 2 == 0 && length <= LeastDash ? LeastCycle : Math.Max(0, length);
            }

            double cycle = dashes.Sum();
            if (!double.IsFinite(cycle) || !float.IsFinite(state.DashStart) || cycle * scale < LeastCycle)
                dashes = [];
        }

        return new Stroke(float.IsFinite(width) ? width : 0)
        {
            Cap = state.Cap,
            Join = state.Join,
            MiterLimit = float.IsFinite(state.MiterLimit) ? Math.Max(1, state.MiterLimit) : 10,
            Dashes = dashes,
            DashOffset = dashes.Length > 0 ? state.DashStart : 0,
        };
    }
}
