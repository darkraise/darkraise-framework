namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class Plan6Tests
{
    public Plan6Tests() => ThemeManager.Initialize();

    private sealed class SpyBoxControl : Control
    {
        public bool ContentPainted { get; private set; }

        public SpyBoxControl()
        {
            UsesBoxModel = true;
        }

        protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

        protected internal override void OnPaintContent(Darkraise.Win32UI.Graphics.IDrawingContext ctx, Rectangle contentArea) =>
            ContentPainted = true;

        protected override string GetWindowClassName() => "Plan6SpyBoxControl";
    }

    private sealed class FakePathBuilder : Darkraise.Win32UI.Graphics.IPathBuilder
    {
        public static IntPtr NativeHandle => IntPtr.Zero;

        public void MoveTo(float x, float y) { }

        public void LineTo(float x, float y) { }

        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle) { }

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) { }

        public void AddLine(float x1, float y1, float x2, float y2) { }

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) { }

        public void AddEllipse(float x, float y, float w, float h) { }

        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2) { }

        public void CloseFigure() { }

        public void StartFigure() { }

        public void AddRoundedRect(float x, float y, float w, float h, float radius) { }

        public void Dispose() { }
    }

    private sealed class FakeDrawingContext : Darkraise.Win32UI.Graphics.IDrawingContext
    {
        private uint _nextState;

        public void FillRectangle(float x, float y, float w, float h, Darkraise.Win32UI.Graphics.Color color) { }

        public void FillRoundedRect(float x, float y, float w, float h, float radius, Darkraise.Win32UI.Graphics.Color color) { }

        public void FillRoundedRectWithBorder(
            float x,
            float y,
            float w,
            float h,
            float radius,
            Darkraise.Win32UI.Graphics.Color background,
            Darkraise.Win32UI.Graphics.Color border,
            float borderWidth = 1f
        ) { }

        public void FillEllipse(float x, float y, float w, float h, Darkraise.Win32UI.Graphics.Color color) { }

        public void DrawRectangle(
            float x,
            float y,
            float w,
            float h,
            Darkraise.Win32UI.Graphics.Color color,
            float thickness = 1f
        ) { }

        public void DrawRoundedRect(
            float x,
            float y,
            float w,
            float h,
            float radius,
            Darkraise.Win32UI.Graphics.Color color,
            float thickness = 1f
        ) { }

        public void DrawLine(
            float x1,
            float y1,
            float x2,
            float y2,
            Darkraise.Win32UI.Graphics.Color color,
            float thickness = 1f
        ) { }

        public void DrawEllipse(
            float x,
            float y,
            float w,
            float h,
            Darkraise.Win32UI.Graphics.Color color,
            float thickness = 1f
        ) { }

        public void DrawText(
            string text,
            string fontFamily,
            float fontSize,
            int fontStyle,
            Darkraise.Win32UI.Graphics.Color color,
            float x,
            float y,
            float w,
            float h,
            int hAlign = 0,
            int vAlign = 0,
            bool wordWrap = false,
            bool trim = false
        ) { }

        public (float Width, float Height) MeasureText(
            string text,
            string fontFamily,
            float fontSize,
            int fontStyle,
            float maxWidth = 10000f,
            bool wordWrap = false
        ) => (0, 0);

        public Darkraise.Win32UI.Graphics.IPathBuilder CreatePath() => new FakePathBuilder();

        public void FillPath(Darkraise.Win32UI.Graphics.IPathBuilder path, Darkraise.Win32UI.Graphics.Color color) { }

        public void StrokePath(
            Darkraise.Win32UI.Graphics.IPathBuilder path,
            Darkraise.Win32UI.Graphics.Color color,
            float thickness = 1f,
            int lineCap = 0,
            int lineJoin = 0
        ) { }

        public uint SaveState() => _nextState++;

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
            Darkraise.Win32UI.Graphics.Color color,
            bool roundLeft,
            bool roundRight
        ) { }

        public void FillRoundedRectTopBottom(
            float x,
            float y,
            float w,
            float h,
            float radius,
            Darkraise.Win32UI.Graphics.Color color,
            bool roundTop,
            bool roundBottom
        ) { }

        public void SetClipPath(Darkraise.Win32UI.Graphics.IPathBuilder path) { }

        public void PushOpacity(float opacity) { }

        public void PopOpacity() { }

        public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow) { }

        public void Dispose() { }
    }

    [Fact]
    public void Animate_Spin_WithIcon()
    {
        var animate = new Animate { Type = AnimationType.Spin };
        animate.Child = new Icon { Kind = IconKind.LoaderCircle };
        Assert.Equal(AnimationType.Spin, animate.Type);
        Assert.True(animate.IsActive);
        Assert.NotNull(animate.Child);
    }

    [Fact]
    public void Animate_CanToggleActive()
    {
        var animate = new Animate { IsActive = false };
        Assert.False(animate.IsActive);
        animate.IsActive = true;
        Assert.True(animate.IsActive);
    }

    [Fact]
    public void Animate_Builder()
    {
        Control ctrl = View.Animate(AnimationType.Pulse, View.Icon(IconKind.Heart).Size(24));
        Assert.IsType<Animate>(ctrl);
    }

    [Fact]
    public void FlowLayout_CanBeAssigned()
    {
        var panel = new Panel { Layout = new FlowLayout(8, 8) };
        Assert.IsType<FlowLayout>(panel.Layout);
    }

    [Fact]
    public void SemanticVariant_AllValues()
    {
        // Default, Accent, Destructive, Warning, Success, Info — the shared
        // status/feedback variant set (Banner, Alert, Dialog, Toast, Sonner) —
        // plus Custom (Card/Box border colour).
        Assert.Equal(7, Enum.GetValues<SemanticVariant>().Length);
    }

    [Fact]
    public void AnimationType_AllValues()
    {
        Assert.Equal(4, Enum.GetValues<AnimationType>().Length);
    }

    [Fact]
    public void ViewBuilder_Animate_WithDuration()
    {
        Control ctrl = View.Animate(AnimationType.Bounce, View.Label("Bouncing"));
        var animate = Assert.IsType<Animate>(ctrl);
        Assert.Equal(AnimationType.Bounce, animate.Type);
    }

    [Fact]
    public void Animate_Pulse_Opacity_MatchesReferenceRange()
    {
        var animate = new Animate { Type = AnimationType.Pulse };

        Assert.Equal(1f, animate.GetAnimationOpacity(), 3);

        // Half of Pulse's 2000ms preset cycle — the trough of the 1 → 0.3 → 1 reference wave.
        ((IFrameTickable)animate).OnFrameTick(1000f);

        Assert.Equal(0.3f, animate.GetAnimationOpacity(), 3);
    }

    [Fact]
    public void Animate_ChildSetter_PropagatesVisualMode_ToNestedChildren()
    {
        var inner = new SpyBoxControl();
        var panel = new Panel();
        panel.Add(inner);

        var animate = new Animate { Child = panel };

        Assert.True(panel.IsVisualNode);
        Assert.True(inner.IsVisualNode);
    }

    [Fact]
    public void Animate_LegacyPaint_RendersChildSubtree_WhenInactive()
    {
        var child = new SpyBoxControl();
        child.ArrangeOverride(new Rectangle(0, 0, 32, 32));

        var animate = new Animate { IsActive = false, Child = child };
        var ctx = new FakeDrawingContext();

        animate.OnPaint(new PaintEventArgs(ctx, new Rectangle(0, 0, 32, 32)));

        Assert.True(child.ContentPainted);
    }
}
