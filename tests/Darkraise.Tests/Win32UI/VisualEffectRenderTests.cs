using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class VisualEffectRenderTests
{
    public VisualEffectRenderTests() => ThemeManager.Initialize();

    private static readonly Color MarkerColor = new(1, 2, 3, 255);

    private sealed class Marker : Control
    {
        public Size? FixedMeasure { get; init; }

        public override Size MeasureOverride(Size available) => FixedMeasure ?? base.MeasureOverride(available);

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            ctx.FillRectangle(0, 0, Width, Height, MarkerColor);
    }

    /// <summary>Bare effect host: zooms children 0.5x about the node centre (world pivot).</summary>
    private sealed class ZoomEffectHost : ContainerControl, IVisualEffect
    {
        public float ZoomScale { get; set; } = 0.5f;

        float IVisualEffect.EffectOpacity => 1f;
        bool IVisualEffect.ClipToBounds => false;

        void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h)
        {
            var (wx, wy) = ctx.TransformPoint(w / 2f, h / 2f);
            ctx.Translate(-wx, -wy);
            ctx.Scale(ZoomScale, ZoomScale);
            ctx.Translate(wx, wy);
        }

        public override void PerformLayout() { } // keep manually-assigned child bounds
    }

    private static RecordingDrawingContext.RecordedRect FindRect(RecordingDrawingContext ctx, Color color) =>
        ctx.Rects.First(r => r.Color.R == color.R && r.Color.G == color.G && r.Color.B == color.B && r.Color.A == color.A);

    [Fact]
    public void EffectZoom_ChildOffset_ScalesWithTheZoom()
    {
        var host = new ZoomEffectHost { Visible = true };
        host.IsVisualNode = true;
        var marker = new Marker();
        host.Add(marker);
        marker.IsVisualNode = true;
        marker.ArrangeOverride(new Rectangle(60, 30, 50, 20));
        host.ArrangeOverride(new Rectangle(0, 0, 200, 200));

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, 200, 200);

        var r = FindRect(ctx, MarkerColor);
        // Rigid 0.5x zoom about (100,100): origin (60,30) -> (80,65), size (50,20) -> (25,10)
        Assert.Equal(80f, r.X, 1);
        Assert.Equal(65f, r.Y, 1);
        Assert.Equal(25f, r.W, 1);
        Assert.Equal(10f, r.H, 1);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    public void Dialog_MidAnimation_ContentAndFooterMoveRigidlyWithCard(float progress)
    {
        var dialog = new Dialog
        {
            Title = "",
            ShowCloseButton = false,
            BackdropBlur = 0,
        };
        var content = new Marker { Width = 100, Height = 40 };
        var footer = new Marker { Width = 80, Height = 30 };
        dialog.Content = content;
        dialog.Footer = footer;
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true; // no FrameScheduler -> snaps to shown

        var settled = RenderDialog(dialog);
        dialog.SetAnimProgressForTests(progress);
        var mid = RenderDialog(dialog);

        float zoom = mid.Card.W / settled.Card.W;
        AssertRigid(settled.Card, settled.Content, mid.Card, mid.Content, zoom);
        AssertRigid(settled.Card, settled.Footer, mid.Card, mid.Footer, zoom);
    }

    private static void AssertRigid(
        RecordingDrawingContext.RecordedRect cardA,
        RecordingDrawingContext.RecordedRect childA,
        RecordingDrawingContext.RecordedRect cardB,
        RecordingDrawingContext.RecordedRect childB,
        float zoom
    )
    {
        // Under a rigid zoom, the child's inset from the card scales by the same factor
        // as the card itself, and the child's size scales by that factor too.
        AssertClose((childA.X - cardA.X) * zoom, childB.X - cardB.X);
        AssertClose((childA.Y - cardA.Y) * zoom, childB.Y - cardB.Y);
        AssertClose(childA.W * zoom, childB.W);
        AssertClose(childA.H * zoom, childB.H);
    }

    private static void AssertClose(float expected, float actual) =>
        Assert.True(MathF.Abs(expected - actual) <= 0.25f, $"expected {expected}, got {actual}");

    [Fact]
    public void Dialog_CardChrome_PaintsAtTheArrangedCardRect()
    {
        var dialog = new Dialog { Title = "", ShowCloseButton = false, BackdropBlur = 0 };
        dialog.Content = new Marker
        {
            Width = 100,
            Height = 40,
            FixedMeasure = new Size(100, 40),
        };
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(dialog, ctx, 800, 600);
        var card = ctx.Rects.First(r => r.Op == "FillRoundedRect");

        // Measure-stable content: Dialog re-measures at paint time, and ArrangeOverride
        // overwrites a leaf's Width, so a plain explicit-size marker would re-measure at the
        // arranged width and shift the card. With a stable measure, arrange-time and
        // paint-time CardRect agree: w = clamp(100+40, 280, 560) = 280,
        // h = clamp(56+32+40, 56, 520) = 128, centered in 800x600 -> (260, 236).
        Assert.Equal(260f, card.X, 1);
        Assert.Equal(236f, card.Y, 1);
        Assert.Equal(280f, card.W, 1);
        Assert.Equal(128f, card.H, 1);
    }

    private (
        RecordingDrawingContext.RecordedRect Card,
        RecordingDrawingContext.RecordedRect Content,
        RecordingDrawingContext.RecordedRect Footer
    ) RenderDialog(Dialog dialog)
    {
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(dialog, ctx, 800, 600);
        // BackdropBlur=0 paints the scrim as FillRectangle; the card surface is the
        // first FillRoundedRect. Both markers record FillRectangle with MarkerColor.
        var card = ctx.Rects.First(r => r.Op == "FillRoundedRect");
        var markers = ctx
            .Rects.Where(r => r.Op == "FillRectangle" && r.Color.R == 1 && r.Color.G == 2 && r.Color.B == 3)
            .ToList();
        Assert.Equal(2, markers.Count);
        var ordered = markers.OrderBy(m => m.Y).ToList();
        return (card, ordered[0], ordered[1]);
    }
}
