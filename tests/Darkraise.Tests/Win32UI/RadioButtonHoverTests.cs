namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// RadioButton's unselected ring fill/stroke across rest/hover/pressed — the host-relative twin of
/// <see cref="CheckBoxHoverTests"/> (S-10 mirrors S-9): the circle rests at <c>Surface1</c>, so its
/// steps come from <c>Tokens.HoverStepFor(HostSurface, restFill: SurfaceLevel.Surface1)</c>.
/// The ring is painted as two ellipses: the outer one is the stroke, the inner one the fill.
/// </summary>
[Collection("ThemeManager")]
public class RadioButtonHoverTests
{
    public RadioButtonHoverTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static RadioButton Hosted(SurfaceLevel surface, RadioButton rb)
    {
        var host = new Panel { Surface = surface };
        host.Add(rb);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 60, 40));
        return rb;
    }

    private static RecordingDrawingContext PaintIndicator(RadioButton rb)
    {
        var ctx = new RecordingDrawingContext();
        rb.OnPaintContent(ctx, new Rectangle(0, 0, 18, 18));
        return ctx;
    }

    [Fact]
    public void Unselected_RestFill_IsSurface1()
    {
        var t = ThemeManager.Current;
        var ctx = PaintIndicator(Hosted(SurfaceLevel.Base, new RadioButton()));

        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && ColorEq(r.Color, t.Surface1));
    }

    [Fact]
    public void Unselected_OnBaseHost_HoverFill_IsSurface2()
    {
        var t = ThemeManager.Current;
        var rb = Hosted(SurfaceLevel.Base, new RadioButton());
        rb.IsHovered = true;

        Assert.Contains(PaintIndicator(rb).Rects, r => r.Op == "FillEllipse" && ColorEq(r.Color, t.Surface2));
    }

    [Fact]
    public void Unselected_OnOverlayHost_HoverFill_IsSurface3()
    {
        // The popover/menu case the old hardcode was written for — still Surface3, now resolved.
        var t = ThemeManager.Current;
        var rb = Hosted(SurfaceLevel.Overlay, new RadioButton());
        rb.IsHovered = true;

        Assert.Contains(PaintIndicator(rb).Rects, r => r.Op == "FillEllipse" && ColorEq(r.Color, t.Surface3));
    }

    [Fact]
    public void Unselected_PressedStroke_IsBorderHover_NotBorderFocus()
    {
        // §6: pressed is a neutral state — the accent BorderFocus stroke is reserved for
        // focus-visible (S-10's accent leak). The stroke ellipse paints first.
        var t = ThemeManager.Current;
        var rb = Hosted(SurfaceLevel.Base, new RadioButton());
        rb.IsHovered = true;
        rb.IsPressed = true;

        var stroke = PaintIndicator(rb).Rects.Find(r => r.Op == "FillEllipse");
        Assert.True(ColorEq(stroke.Color, t.BorderHover));
    }
}
