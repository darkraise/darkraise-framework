namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RatingGroupTests
{
    public RatingGroupTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Paint(RatingGroup r, int box = 140)
    {
        var ctx = new RecordingDrawingContext();
        r.PaintContentForTest(ctx, new Rectangle(0, 0, box, 24));
        return ctx;
    }

    [Fact]
    public void Icon_DefaultsToStar()
    {
        Assert.Equal(IconKind.Star, new RatingGroup().Icon);
    }

    [Fact]
    public void Click_SetsValue_AndFiresChanged()
    {
        var r = new RatingGroup { Max = 5 };
        double? fired = null;
        r.ValueChanged += v => fired = v;

        // Default item stride is IconSize(20) + Gap(4) = 24; x=60 lands in the 3rd item.
        // AllowHalf is off by default, so a click always commits a whole value.
        r.OnMouseDown(MouseButton.Left, 60, 12);

        Assert.Equal(3.0, r.Value);
        Assert.Equal(3.0, fired);
    }

    [Fact]
    public void Paint_UsesIconPaths_NotEllipses()
    {
        var r = new RatingGroup { Max = 5, Value = 3 };
        var ctx = Paint(r);
        Assert.Contains(ctx.Rects, x => x.Op == "StrokePath");
        Assert.DoesNotContain(ctx.Rects, x => x.Op == "FillEllipse" || x.Op == "DrawEllipse");
    }

    [Fact]
    public void Paint_ActiveItems_AreFilled()
    {
        var r = new RatingGroup { Max = 5, Value = 3 };
        var ctx = Paint(r);
        // Headless: fill snaps to target, so the 3 active icons are filled (FillPath).
        Assert.True(ctx.Rects.Count(x => x.Op == "FillPath") >= 3);
    }

    // ── DR-17: committed/preview/pressed fill colors (never the semantic Warning amber) ──

    [Fact]
    public void Paint_CommittedValue_UsesPrimaryBase_NotWarningAmber()
    {
        var r = new RatingGroup { Max = 5, Value = 3 };
        var fills = Paint(r).Rects.Where(x => x.Op == "FillPath").ToList();

        Assert.NotEmpty(fills);
        Assert.All(fills, f => Assert.Equal(ThemeManager.Current.Primary.Base, f.Color));
        Assert.DoesNotContain(fills, f => f.Color == ThemeManager.Current.Warning.Base);
    }

    [Fact]
    public void Paint_HoverPreview_UsesPrimaryHover_NotCommittedColor()
    {
        var r = new RatingGroup { Max = 5, Value = 1 };
        r.OnMouseMove(70, 12); // hover the 3rd star → preview 3 (uncommitted)
        var fills = Paint(r).Rects.Where(x => x.Op == "FillPath").ToList();

        Assert.NotEmpty(fills);
        Assert.All(fills, f => Assert.Equal(ThemeManager.Current.Primary.Hover, f.Color));
    }

    [Fact]
    public void TurningReadOnly_UnderThePointer_ShowsTheValueAgain_NotThePreview()
    {
        var r = new RatingGroup { Max = 5, Value = 1 };
        r.OnMouseMove(70, 12); // hover the 3rd star -> preview 3 (uncommitted)

        r.IsReadOnly = true;

        var fill = Assert.Single(Paint(r).Rects, x => x.Op == "FillPath");
        Assert.Equal(ThemeManager.Current.Primary.Base, fill.Color);
    }

    [Fact]
    public void Paint_Pressed_UsesPrimaryPressed()
    {
        var r = new RatingGroup { Max = 5, Value = 3 };
        r.IsPressed = true; // the InputRouter sets this between down and up
        var fills = Paint(r).Rects.Where(x => x.Op == "FillPath").ToList();

        Assert.NotEmpty(fills);
        Assert.All(fills, f => Assert.Equal(ThemeManager.Current.Primary.Pressed, f.Color));
    }

    [Fact]
    public void Paint_PressedDuringHoverPreview_PressedWinsOverHover()
    {
        var r = new RatingGroup { Max = 5, Value = 1 };
        r.OnMouseMove(70, 12); // preview active
        r.IsPressed = true;
        var fills = Paint(r).Rects.Where(x => x.Op == "FillPath").ToList();

        Assert.NotEmpty(fills);
        Assert.All(fills, f => Assert.Equal(ThemeManager.Current.Primary.Pressed, f.Color));
    }

    // ── range-pickers.md RatingGroup Anatomy, "Empty glyph": "stroke-drawn outline ... in
    // ForegroundSubtle (the empty-state minimum — never Border*)"; States row "Rest": "remainder
    // outlined ForegroundSubtle". ──

    [Fact]
    public void Paint_EmptyGlyph_UsesForegroundSubtle_NotMuted()
    {
        var r = new RatingGroup { Max = 5, Value = 3 };
        var strokes = Paint(r).Rects.Where(x => x.Op == "StrokePath").ToList();

        Assert.NotEmpty(strokes);
        Assert.All(strokes, s => Assert.Equal(ThemeManager.Current.ForegroundSubtle, s.Color));
        Assert.DoesNotContain(strokes, s => s.Color == ThemeManager.Current.ForegroundMuted);
    }

    [Fact]
    public void Paint_CustomIcon_IsHonored()
    {
        var r = new RatingGroup
        {
            Max = 3,
            Value = 1,
            Icon = IconKind.Heart,
        };
        Assert.Equal(IconKind.Heart, r.Icon);
        Assert.Contains(Paint(r).Rects, x => x.Op == "StrokePath");
    }

    [Fact]
    public void FillFraction_FractionalValue_IsExactPerItem()
    {
        var r = new RatingGroup { Max = 5, Value = 3.5 };
        Assert.Equal(1f, r.FillForTest(2), 3); // 3rd star full
        Assert.Equal(0.5f, r.FillForTest(3), 3); // 4th star half
        Assert.Equal(0f, r.FillForTest(4), 3); // 5th star empty
    }

    [Fact]
    public void Paint_FractionalValue_ClipsActiveStarToFraction()
    {
        var r = new RatingGroup { Max = 5, Value = 3.5 }; // IconSize 20 → half = 10px clip
        var ctx = Paint(r);

        // The half-filled 4th star is drawn under a clip of ~0.5 * IconSize anchored at the star's
        // LEFT edge (x=72: index 3 × stride 24 + centre 10 − size 10), revealing the left portion.
        Assert.Contains(ctx.Clips, c => c.W >= 9 && c.W <= 11 && c.X >= 71 && c.X <= 73);
        // 3 full fills + 1 clipped fill = 4 FillPath ops; the 5th star is outline-only.
        Assert.Equal(4, ctx.Rects.Count(x => x.Op == "FillPath"));
    }

    [Fact]
    public void Paint_WholeValue_DrawsNoPartialClip()
    {
        var r = new RatingGroup { Max = 5, Value = 4 };
        var ctx = Paint(r);
        // Full stars draw unclipped; no partial-fill clip is emitted.
        Assert.DoesNotContain(ctx.Clips, c => c.W >= 1 && c.W < 20);
    }

    [Fact]
    public void AllowHalf_ClickLeftHalf_SetsHalfStep()
    {
        var r = new RatingGroup { Max = 5, AllowHalf = true };
        // 3rd item cell is [48, 72); its left half (< 48+10) yields 2.5.
        r.OnMouseDown(MouseButton.Left, 50, 12);
        Assert.Equal(2.5, r.Value);
    }

    [Fact]
    public void AllowHalf_ClickRightHalf_SetsWhole()
    {
        var r = new RatingGroup { Max = 5, AllowHalf = true };
        // 3rd item cell right half (>= 48+10) yields 3.0.
        r.OnMouseDown(MouseButton.Left, 66, 12);
        Assert.Equal(3.0, r.Value);
    }

    [Fact]
    public void NoAllowHalf_ClickLeftHalf_StillWhole()
    {
        var r = new RatingGroup { Max = 5, AllowHalf = false };
        r.OnMouseDown(MouseButton.Left, 50, 12);
        Assert.Equal(3.0, r.Value);
    }

    [Fact]
    public void HoveredItem_StaysInSlot_WhenControlIsOffset()
    {
        var r = new RatingGroup { Max = 5, Value = 0 };
        r.OnMouseMove(12, 12); // hover the first item → it scales up (pop)

        var ctx = new RecordingDrawingContext();
        ctx.Translate(300, 400); // simulate the control sitting at (300, 400)
        r.PaintContentForTest(ctx, new Rectangle(0, 0, 140, 24));

        var icons = ctx.Rects.Where(x => x.Op == "StrokePath" || x.Op == "FillPath").ToList();
        Assert.NotEmpty(icons);
        foreach (var ic in icons)
        {
            Assert.InRange(ic.X, 290, 450);
            Assert.InRange(ic.Y, 395, 440);
        }
    }

    [Fact]
    public void IsFrameTickable_AndTickAdvancesFillTowardTarget()
    {
        var r = new RatingGroup { Max = 5, Value = 0 };
        Assert.IsAssignableFrom<IFrameTickable>(r);

        r.AnimateValueForTest(3); // target: first 3 fill in, but not snapped
        ((IFrameTickable)r).OnFrameTick(16f);

        Assert.True(r.FillForTest(0) > 0f && r.FillForTest(0) < 1f);
    }

    [Fact]
    public void Value_ClampedToRange()
    {
        var r = new RatingGroup { Max = 5, Value = 9.0 };
        Assert.Equal(5.0, r.Value);
        r.Value = -2.0;
        Assert.Equal(0.0, r.Value);
    }

    [Fact]
    public void Value_RejectsNonFinite()
    {
        var r = new RatingGroup { Max = 5, Value = 3 };
        r.Value = double.NaN; // a NaN target would crash the tween on MathF.Sign
        Assert.Equal(3.0, r.Value);
        r.Value = double.PositiveInfinity;
        Assert.Equal(3.0, r.Value);
    }

    [Fact]
    public void Value_Setter_RaisesValueChanged()
    {
        var r = new RatingGroup { Max = 5 };
        double? fired = null;
        r.ValueChanged += v => fired = v;
        r.Value = 4;
        Assert.Equal(4.0, fired);
    }

    [Fact]
    public void ReadOnly_BlocksClickAndHover()
    {
        var r = new RatingGroup
        {
            Max = 5,
            Value = 2,
            IsReadOnly = true,
        };
        double? fired = null;
        r.ValueChanged += v => fired = v;

        r.OnMouseDown(MouseButton.Left, 110, 12); // would target the 5th star
        Assert.Equal(2.0, r.Value);
        Assert.Null(fired);

        r.OnMouseMove(110, 12); // hover preview is suppressed
        Assert.Equal(0f, r.FillForTest(4), 3);
    }

    [Fact]
    public void AllowHalf_Hover_PreviewsHalfStep()
    {
        var r = new RatingGroup { Max = 5, AllowHalf = true };
        r.OnMouseMove(50, 12); // left half of the 3rd star → preview 2.5
        Assert.Equal(1f, r.FillForTest(1), 3);
        Assert.Equal(0.5f, r.FillForTest(2), 3);
        Assert.Equal(0f, r.FillForTest(3), 3);
    }

    [Fact]
    public void MouseLeave_RevertsHoverPreview()
    {
        var r = new RatingGroup { Max = 5, Value = 1 };
        r.OnMouseMove(70, 12); // hover the 3rd star → preview 3
        Assert.Equal(1f, r.FillForTest(2), 3);

        r.OnMouseLeave();
        Assert.Equal(0f, r.FillForTest(2), 3);
        Assert.Equal(1f, r.FillForTest(0), 3);
    }

    [Fact]
    public void Max_Decrease_ReclampsValue()
    {
        var r = new RatingGroup { Max = 5, Value = 5 };
        r.Max = 3;
        Assert.Equal(3.0, r.Value);

        var r2 = new RatingGroup { Max = 5, Value = 3.5 };
        r2.Max = 2;
        Assert.Equal(2.0, r2.Value);
    }

    // ── DR-19: disabled must block hover previews too, not just IsReadOnly ──

    [Fact]
    public void Disabled_BlocksHoverPreview()
    {
        var r = new RatingGroup
        {
            Max = 5,
            Value = 2,
            Enabled = false,
        };

        r.OnMouseMove(110, 12); // would preview the 5th star if enabled
        Assert.Equal(0f, r.FillForTest(4), 3);
    }

    [Fact]
    public void Disabled_MouseMove_ClearsAnAlreadyActivePreview()
    {
        var r = new RatingGroup { Max = 5, Value = 1 };
        r.OnMouseMove(70, 12); // hover the 3rd star while enabled → preview 3
        Assert.Equal(1f, r.FillForTest(2), 3);

        r.Enabled = false;
        r.OnMouseMove(70, 12); // same position, now disabled → preview must clear
        Assert.Equal(0f, r.FillForTest(2), 3);
        Assert.Equal(1f, r.FillForTest(0), 3); // reverts to the committed Value
    }

    [Fact]
    public void Disabled_CursorDefaultsToArrow()
    {
        var r = new RatingGroup { Max = 5 };
        Assert.Equal(CursorType.Hand, r.Cursor); // sanity: enabled default is Hand

        r.Enabled = false;
        r.OnMouseMove(12, 12);
        Assert.Equal(CursorType.Arrow, r.Cursor);
    }
}
