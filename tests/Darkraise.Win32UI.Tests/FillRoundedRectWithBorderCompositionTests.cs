namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Xunit;

/// <summary>
/// <see cref="IDrawingContext.FillRoundedRectWithBorder"/> must composite as a fill of the body in the
/// background colour followed by a stroke of the border, not as a fill of the outer shape in the border
/// colour with the body painted over it. The old order is invisible for an opaque background and wrong for
/// every other one: a transparent body composites OVER the border colour instead of replacing it, so an
/// unfilled bordered shape rendered as a solid block of border colour.
///
/// The context below deliberately does NOT override the member, so these tests exercise the interface's
/// own default implementation — the one both real backends now inherit. Asserting against
/// <see cref="RecordingDrawingContext"/> would prove nothing, because that double reimplements the
/// composition itself.
/// </summary>
public class FillRoundedRectWithBorderCompositionTests
{
    private static readonly Color Body = new(30, 41, 59);
    private static readonly Color Ink = new(255, 0, 0);

    [Fact]
    public void TransparentBackground_FillsTheBodyThenStrokesTheBorder_NeverFillingInTheBorderColour()
    {
        var ctx = new CompositionRecorder();

        ((IDrawingContext)ctx).FillRoundedRectWithBorder(10f, 20f, 120f, 60f, 8f, Color.Transparent, Ink, 2f);

        Assert.Collection(
            ctx.Ops,
            op =>
            {
                Assert.Equal("FillRoundedRect", op.Name);
                Assert.Equal(Color.Transparent, op.Color);
                Assert.Equal(10f, op.X);
                Assert.Equal(20f, op.Y);
                Assert.Equal(120f, op.W);
                Assert.Equal(60f, op.H);
                Assert.Equal(8f, op.Radius);
            },
            op =>
            {
                Assert.Equal("DrawRoundedRect", op.Name);
                Assert.Equal(Ink, op.Color);
                Assert.Equal(2f, op.Thickness);
                // The raw bounds, not an inset copy: DrawRoundedRect owns the half-thickness inset.
                Assert.Equal(10f, op.X);
                Assert.Equal(20f, op.Y);
                Assert.Equal(120f, op.W);
                Assert.Equal(60f, op.H);
                Assert.Equal(8f, op.Radius);
            }
        );
    }

    [Fact]
    public void OpaqueBackground_StillGetsItsFill()
    {
        var ctx = new CompositionRecorder();

        ((IDrawingContext)ctx).FillRoundedRectWithBorder(10f, 20f, 120f, 60f, 8f, Body, Ink, 2f);

        // Pairs with the transparent case: without this, a member that simply did nothing would pass.
        Assert.Collection(
            ctx.Ops,
            op =>
            {
                Assert.Equal("FillRoundedRect", op.Name);
                Assert.Equal(Body, op.Color);
                Assert.Equal(120f, op.W);
                Assert.Equal(60f, op.H);
            },
            op =>
            {
                Assert.Equal("DrawRoundedRect", op.Name);
                Assert.Equal(Ink, op.Color);
                Assert.Equal(2f, op.Thickness);
            }
        );
    }

    private readonly record struct Op(
        string Name,
        float X,
        float Y,
        float W,
        float H,
        float Radius,
        Color Color,
        float Thickness
    );

    /// <summary>
    /// Records only the two rounded-rect primitives the composition is defined in terms of. Every other
    /// member throws: reaching one would mean the default implementation grew a dependency this test
    /// cannot reason about.
    /// </summary>
    private sealed class CompositionRecorder : IDrawingContext
    {
        public List<Op> Ops { get; } = [];

        public void FillRoundedRect(float x, float y, float w, float h, float radius, Color color) =>
            Ops.Add(new Op("FillRoundedRect", x, y, w, h, radius, color, 0f));

        public void DrawRoundedRect(float x, float y, float w, float h, float radius, Color color, float thickness = 1f) =>
            Ops.Add(new Op("DrawRoundedRect", x, y, w, h, radius, color, thickness));

        public void Dispose() { }

        private static T Unreached<T>() => throw new NotSupportedException("Not part of the composition under test.");

        public void FillRectangle(float x, float y, float w, float h, Color color) => Unreached<int>();

        public void FillEllipse(float x, float y, float w, float h, Color color) => Unreached<int>();

        public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness = 1f) => Unreached<int>();

        public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f) => Unreached<int>();

        public void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f) => Unreached<int>();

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
        ) => Unreached<int>();

        public (float Width, float Height) MeasureText(
            string text,
            string fontFamily,
            float fontSize,
            int fontStyle,
            float maxWidth = 10000f,
            bool wordWrap = false
        ) => Unreached<(float, float)>();

        public IPathBuilder CreatePath() => Unreached<IPathBuilder>();

        public void FillPath(IPathBuilder path, Color color) => Unreached<int>();

        public void StrokePath(IPathBuilder path, Color color, float thickness = 1f, int lineCap = 0, int lineJoin = 0) =>
            Unreached<int>();

        public uint SaveState() => Unreached<uint>();

        public void RestoreState(uint state) => Unreached<int>();

        public void SetClip(int x, int y, int w, int h) => Unreached<int>();

        public void ResetClip() => Unreached<int>();

        public void Translate(float dx, float dy) => Unreached<int>();

        public void Scale(float sx, float sy) => Unreached<int>();

        public void Rotate(float angle) => Unreached<int>();

        public void ResetTransform() => Unreached<int>();

        public (float X, float Y) TransformPoint(float x, float y) => Unreached<(float, float)>();

        public void FillRoundedRectSides(
            float x,
            float y,
            float w,
            float h,
            float radius,
            Color color,
            bool roundLeft,
            bool roundRight
        ) => Unreached<int>();

        public void FillRoundedRectTopBottom(
            float x,
            float y,
            float w,
            float h,
            float radius,
            Color color,
            bool roundTop,
            bool roundBottom
        ) => Unreached<int>();

        public void SetClipPath(IPathBuilder path) => Unreached<int>();

        public void PushOpacity(float opacity) => Unreached<int>();

        public void PopOpacity() => Unreached<int>();

        public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow) => Unreached<int>();
    }
}
