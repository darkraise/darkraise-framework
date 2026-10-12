namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Wave 1b secondary sweep (the Wave-1a review's handoff): the last host-blind hover/press
/// hardcodes convert to the §3.1/§6 host-relative ladder — hover is one VISIBLE step above the
/// control's ACTUAL host surface (never a hardcoded Surface*), press one step further, and a rest
/// fill on the ladder raises the base rung. Pins derive expectations from the live rung table
/// (Tokens.HoverStepFor/PressStepFor), then name the resolved color for the tested host so a rung
/// regression reads in the diff.
/// </summary>
[Collection("ThemeManager")]
public class Wave1bHostStepSweepTests
{
    public Wave1bHostStepSweepTests() => ThemeManager.Initialize();

    private static T Hosted<T>(SurfaceLevel surface, T control)
        where T : Control
    {
        var host = new Panel { Surface = surface };
        host.Add(control);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 300, 60));
        return control;
    }

    // ── Toggle (ghost/unchecked wash) ──

    [Fact]
    public void Toggle_UncheckedWash_IsHostRelative()
    {
        var t = ThemeManager.Current;

        var onBase = new Toggle { Text = "Bold" };
        onBase.IsHovered = true;
        Assert.Equal(t.HoverStepFor(onBase.HostSurface), onBase.CurrentBoxStyle.Background);
        Assert.Equal(t.Surface1, onBase.CurrentBoxStyle.Background); // base host: rung 0 → S1

        var onOverlay = Hosted(SurfaceLevel.Surface2, new Toggle { Text = "Bold" });
        onOverlay.IsHovered = true;
        Assert.Equal(t.HoverStepFor(onOverlay.HostSurface), onOverlay.CurrentBoxStyle.Background);
        Assert.Equal(t.Surface3, onOverlay.CurrentBoxStyle.Background); // rung 2 → S3

        onOverlay.IsPressed = true;
        Assert.Equal(t.PressStepFor(onOverlay.HostSurface), onOverlay.CurrentBoxStyle.Background);
    }

    // ── SegmentedControl (segment fills clear the TRACK, selection.md "one step above the track") ──

    private static RecordingDrawingContext RenderSeg(SegmentedControl seg, SurfaceLevel surface)
    {
        var host = new Panel { Surface = surface };
        host.Add(seg);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 300, 36));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 300, 36);
        return ctx;
    }

    [Fact]
    public void Segmented_FilledVariant_HoverClearsItsSurface1Track()
    {
        // The Filled track rests at Surface1, so the hover step must clear the TRACK, not just
        // the host: on base that resolves to Surface2 (the old hardcode jumped to Surface3 — two
        // steps, the exact class §3.1 bans).
        var t = ThemeManager.Current;
        var seg = new SegmentedControl { Variant = SegmentedVariant.Filled };
        seg.AddItem("One");
        seg.AddItem("Two");
        seg.SelectedIndex = 0;
        seg.SetHoveredIndexForTest(1);

        var ctx = RenderSeg(seg, SurfaceLevel.Base);
        var expected = t.HoverStepFor(SurfaceLevel.Base, SurfaceLevel.Surface1);
        Assert.Equal(t.Surface2, expected);
        Assert.Contains(ctx.Rects, r => r.Op.StartsWith("FillRounded", StringComparison.Ordinal) && r.Color.Equals(expected));
    }

    [Fact]
    public void Segmented_OutlinedVariant_HoverIsOneStepAboveTheHost()
    {
        // The Outlined track is transparent — the host surface itself — so hover steps from it.
        var t = ThemeManager.Current;
        var seg = new SegmentedControl { Variant = SegmentedVariant.Outlined };
        seg.AddItem("One");
        seg.AddItem("Two");
        seg.SelectedIndex = 0;
        seg.SetHoveredIndexForTest(1);

        var ctx = RenderSeg(seg, SurfaceLevel.Surface2);
        var expected = t.HoverStepFor(SurfaceLevel.Surface2);
        Assert.Equal(t.Surface3, expected);
        Assert.Contains(
            ctx.Rects,
            r => (r.Op.StartsWith("FillRounded", StringComparison.Ordinal) || r.Op == "FillRectangle") && r.Color.Equals(expected)
        );
    }

    // ── Pagination (cells rest transparent on the host) ──

    [Fact]
    public void Pagination_CellHover_IsHostRelative()
    {
        var t = ThemeManager.Current;
        var pagination = new Pagination { TotalPages = 5, CurrentPage = 1 };
        var host = new Panel { Surface = SurfaceLevel.Base };
        host.Add(pagination);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 400, 48));
        pagination.SetHoveredIndexForTest(2); // a non-current page cell

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 400, 48);

        var expected = t.HoverStepFor(SurfaceLevel.Base);
        Assert.Equal(t.Surface1, expected); // base host: the old hardcode painted Surface2
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color.Equals(expected));
    }

    // ── TagChip (rests at Surface2 — the rest fill raises the rung) ──

    [Fact]
    public void TagChip_HoverAndPress_StepAboveItsOwnRestFill()
    {
        var t = ThemeManager.Current;
        var chip = Hosted(SurfaceLevel.Base, new TagChip("design"));

        chip.IsHovered = true;
        Assert.Equal(t.HoverStepFor(chip.HostSurface, SurfaceLevel.Surface2), chip.CurrentBoxStyle.Background);
        Assert.Equal(t.Surface3, chip.CurrentBoxStyle.Background);

        chip.IsPressed = true;
        Assert.Equal(t.PressStepFor(chip.HostSurface, SurfaceLevel.Surface2), chip.CurrentBoxStyle.Background);
        Assert.Equal(t.BorderHover, chip.CurrentBoxStyle.Background); // top of the ladder caps at BorderHover
    }
}
