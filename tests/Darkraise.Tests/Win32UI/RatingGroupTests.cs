namespace Darkraise.Tests.Win32UI;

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
        int? fired = null;
        r.ValueChanged += v => fired = v;

        // Default item stride is IconSize(20) + Gap(4) = 24; x=60 lands in the 3rd item.
        r.OnMouseDown(MouseButton.Left, 60, 12);

        Assert.Equal(3, r.Value);
        Assert.Equal(3, fired);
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
        // Still renders via icon paths (not ellipses) for a non-star icon.
        Assert.Contains(Paint(r).Rects, x => x.Op == "StrokePath");
    }

    [Fact]
    public void HoveredItem_StaysInSlot_WhenControlIsOffset()
    {
        var r = new RatingGroup { Max = 5, Value = 0 };
        r.OnMouseMove(12, 12); // hover the first item → it scales up (pop)

        var ctx = new RecordingDrawingContext();
        ctx.Translate(300, 400); // simulate the control sitting at (300, 400)
        r.PaintContentForTest(ctx, new Rectangle(0, 0, 140, 24));

        // The popped first icon must render in its slot (~world (300..330, 402..434)),
        // not flung far away by a broken scale pivot.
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
}
