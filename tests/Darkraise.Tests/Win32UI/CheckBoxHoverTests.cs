namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// CheckBox's indicator fill across rest/hover.
/// </summary>
/// <remarks>
/// <para><b>These cases are host-relative — read before editing.</b> This file used to assert that a
/// checkbox hovers to <c>Surface3</c> and "must not be <c>Surface2</c>", justified by the DataGrid
/// header (which paints <c>Surface2</c>) — but it asserted that against a checkbox hosted on
/// NOTHING, i.e. the page. That is the host-blind bug S-23 names: it pinned the Surface2-host
/// recipe onto a base-hosted control, so the two assertions together demanded one fill for every
/// host.</para>
/// <para>Each case now states its host explicitly. §3.1's rule is "one visible step above ITS host
/// surface", so a checkbox on a <c>Surface2</c> host steps to <c>Surface3</c> (asserted here),
/// while the same checkbox on the page steps only to <c>Surface2</c>.</para>
/// <para>CheckBox itself is NOT yet host-aware — it hardcodes <c>Surface3</c>
/// (<c>CheckBox.cs:145-147</c>, carrying the same now-false workaround comment Button's conversion
/// removed). Task 8.3 Wave 1 converts it to
/// <c>Tokens.HoverStepFor(HostSurface, restFill: SurfaceLevel.Surface1)</c> — the checkbox rests at
/// <c>Surface1</c>, so the step must clear its own rest fill as well as the host. The Surface2-host
/// case below holds identically before and after that conversion, which is the point: it pins the
/// contract, not the current implementation. A base-host hover case is deliberately absent because
/// it would pin today's hardcode; Wave 1 adds it (expecting <c>Surface2</c>) with the conversion.</para>
/// </remarks>
[Collection("ThemeManager")]
public class CheckBoxHoverTests
{
    public CheckBoxHoverTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    /// <summary>Host <paramref name="cb"/> on a real surface so its resolved host is the one under test.</summary>
    private static CheckBox Hosted(SurfaceLevel surface, CheckBox cb)
    {
        var host = new Panel { Surface = surface };
        host.Add(cb);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 60, 40));
        return cb;
    }

    private static RecordingDrawingContext PaintIndicator(CheckBox cb)
    {
        var ctx = new RecordingDrawingContext();
        cb.OnPaintContent(ctx, new Rectangle(0, 0, 18, 18));
        return ctx;
    }

    private static Color IndicatorFill(RecordingDrawingContext ctx) =>
        ctx.Rects.Find(r => r.Op == "FillRoundedRectWithBorder").Color;

    [Fact]
    public void Unchecked_RestFill_IsSurface1()
    {
        // §3.1: Surface1 is the component-internal rest step, host-independent.
        var t = ThemeManager.Current;
        var ctx = PaintIndicator(Hosted(SurfaceLevel.Base, new CheckBox()));
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.Surface1));
    }

    [Fact]
    public void Unchecked_OnSurface2Host_HoverFill_IsSurface3()
    {
        // The DataGrid-header case this file has always meant to pin, now actually hosted on
        // Surface2: the hover must clear the header, so it steps to Surface3.
        var t = ThemeManager.Current;
        var cb = Hosted(SurfaceLevel.Surface2, new CheckBox());
        cb.IsHovered = true;

        Assert.Contains(PaintIndicator(cb).Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.Surface3));
    }

    [Fact]
    public void Unchecked_OnSurface2Host_HoverFill_DoesNotVanishIntoTheHost()
    {
        // The real invariant behind the old "not Surface2" assertion: the hover fill must differ
        // from the surface it is painted on, or there is no visible feedback.
        var t = ThemeManager.Current;
        var cb = Hosted(SurfaceLevel.Surface2, new CheckBox());
        cb.IsHovered = true;

        Assert.DoesNotContain(PaintIndicator(cb).Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.Surface2));
    }

    [Fact]
    public void Unchecked_HoverFill_DiffersFromRestFill()
    {
        var rest = IndicatorFill(PaintIndicator(Hosted(SurfaceLevel.Base, new CheckBox())));

        var hovered = Hosted(SurfaceLevel.Base, new CheckBox());
        hovered.IsHovered = true;
        var hover = IndicatorFill(PaintIndicator(hovered));

        Assert.False(ColorEq(rest, hover));
    }
}
