using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class BoxModelRendererTests
{
    public BoxModelRendererTests() => ThemeManager.Initialize();

    private sealed class BoxModelControl : Control
    {
        public Color BgColor { get; set; } = new(100, 100, 100);
        public bool ContentPainted { get; private set; }
        public Rectangle? ContentArea { get; private set; }

        public BoxModelControl()
        {
            UsesBoxModel = true;
        }

        protected override BoxStyle ComputeBoxStyle() =>
            new()
            {
                Background = BgColor,
                Radius = new CornerRadius(8f),
                BorderColor = new Color(200, 200, 200),
                BorderWidth = 1f,
            };

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ContentPainted = true;
            ContentArea = contentArea;
        }

        public override Size MeasureOverride(Size available) => new(100, 40);

        public override void ArrangeOverride(Rectangle bounds) { }

        protected override string GetWindowClassName() => "BoxModelTestControl";
    }

    private sealed class LegacyControl : Control
    {
        public bool LegacyPainted { get; private set; }

        protected internal override void OnPaint(PaintEventArgs e)
        {
            LegacyPainted = true;
        }

        public override Size MeasureOverride(Size available) => new(100, 40);

        public override void ArrangeOverride(Rectangle bounds) { }

        protected override string GetWindowClassName() => "LegacyTestControl";
    }

    [Fact]
    public void BoxModelControl_UsesBoxModel_IsTrue()
    {
        var ctrl = new BoxModelControl();
        Assert.True(ctrl.UsesBoxModel);
    }

    [Fact]
    public void LegacyControl_UsesBoxModel_IsFalse()
    {
        var ctrl = new LegacyControl();
        Assert.False(ctrl.UsesBoxModel);
    }

    [Fact]
    public void ComputeBoxStyle_ReturnsConfiguredStyle()
    {
        var ctrl = new BoxModelControl { BgColor = new Color(255, 0, 0) };
        // Force style computation via reflection (InvalidateBoxStyle is protected)
        typeof(Control)
            .GetMethod("InvalidateBoxStyle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(ctrl, [true, StateChangeKind.Toggle]);

        var style = ctrl.CurrentBoxStyle;
        Assert.Equal(new Color(255, 0, 0), style.Background);
        Assert.Equal(8f, style.Radius.Uniform);
        Assert.Equal(1f, style.BorderWidth);
    }

    // ── Step 4 content clipping (T-1.4): ClipChildren bounds CHILD controls only, so a host that
    // paints past its own content box needs ClipContent to stay inside its bounds. ──

    private sealed class OverflowingContentControl : Control
    {
        public bool Clip { get; init; }

        public OverflowingContentControl()
        {
            UsesBoxModel = true;
        }

        protected override BoxStyle ComputeBoxStyle() => new() { ClipContent = Clip };

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            ctx.FillRectangle(-50, -50, 300, 300, new Color(10, 20, 30));

        public override Size MeasureOverride(Size available) => new(100, 40);

        public override void ArrangeOverride(Rectangle bounds) { }

        protected override string GetWindowClassName() => "OverflowingContentTestControl";
    }

    [Fact]
    public void ClipContent_BracketsOnPaintContent_WithTheContentBoxClip()
    {
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(new OverflowingContentControl { Clip = true }, ctx, 100, 40);

        var clip = Assert.Single(ctx.Clips);
        Assert.Equal(0f, clip.X, 1f);
        Assert.Equal(0f, clip.Y, 1f);
        Assert.Equal(100f, clip.W, 1f);
        Assert.Equal(40f, clip.H, 1f);
    }

    [Fact]
    public void ClipContent_DefaultsOff_LeavingContentPaintingUnclipped()
    {
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(new OverflowingContentControl(), ctx, 100, 40);

        Assert.Empty(ctx.Clips);
    }

    [Fact]
    public void ClipContent_ReleasesTheClip_SoLaterPaintingIsNotSuppressed()
    {
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(new OverflowingContentControl { Clip = true }, ctx, 100, 40);
        // Ink painted after step 4 sits outside the content box but is NOT clipped away — the bracket's
        // RestoreState must have popped the clip. A recorder that leaked it would drop this shadow.
        ctx.DrawBoxShadow(500f, 500f, 50f, 50f, 0f, BoxShadow.Sm);

        Assert.Single(ctx.Shadows);
    }

    // A control declared in another assembly opts in from its own constructor, as the ones here do.
    [Fact]
    public void UsesBoxModel_CanBeSetByASubclassInAnotherAssembly()
    {
        var property = typeof(Control).GetProperty(
            nameof(Control.UsesBoxModel),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
        );

        Assert.NotNull(property);
        Assert.True(property.GetMethod!.IsFamilyOrAssembly, "the getter is not protected internal");
        Assert.True(property.SetMethod!.IsFamilyOrAssembly, "the setter is not protected internal");
    }
}
