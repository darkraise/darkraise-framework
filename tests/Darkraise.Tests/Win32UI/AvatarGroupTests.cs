namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// T-3.6: AvatarGroup — a REAL stacked avatar control (overlapping discs, host-surface ring, leftmost on
// top, "+N" overflow). The load-bearing property under test is z-order/hit-test consistency: the group
// paints back-to-front (rightmost disc first, leftmost last, so the leftmost sits on top) and MUST hit-test
// in the same z-order (a click in an overlap region resolves to the visually-top disc, not the one behind).
[Collection("ThemeManager")]
public class AvatarGroupTests
{
    public AvatarGroupTests() => ThemeManager.Initialize();

    private static AvatarGroup Group(int max, Avatar.AvatarSize size, params string[] initials)
    {
        var g = new AvatarGroup { Max = max, Size = size };
        foreach (var s in initials)
            g.AddAvatar(new Avatar { Initials = s });
        return g;
    }

    // ── Overlap arithmetic: step = size - size/3; each disc's X = index * step ──────────────────────

    [Theory]
    [InlineData(Avatar.AvatarSize.Sm)]
    [InlineData(Avatar.AvatarSize.Md)]
    [InlineData(Avatar.AvatarSize.Lg)]
    public void Overlap_EachDiscX_IsIndexTimesStep(Avatar.AvatarSize size)
    {
        var g = Group(10, size, "AB", "CD", "EF");
        int px = Avatar.PixelSize(size);
        int step = px - px / 3;

        Assert.Equal(3, g.Slots.Count);
        Assert.Equal(step, g.Step);
        Assert.Equal(px, g.DiscSize);
        for (int i = 0; i < g.Slots.Count; i++)
        {
            var b = g.SlotBounds(i);
            Assert.Equal(i * step, b.X);
            Assert.Equal(0, b.Y);
            Assert.Equal(px, b.Width);
            Assert.Equal(px, b.Height);
        }
    }

    [Fact]
    public void Overlap_DiscsOverlapByAThird()
    {
        int px = Avatar.PixelSize(Avatar.AvatarSize.Md);
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD");
        int overlap = px - g.Step; // size - step == size/3
        Assert.Equal(px / 3, overlap);
    }

    // ── Paint order: rightmost disc drawn FIRST, leftmost LAST (leftmost paints on top) ─────────────
    // The host-surface ring for each disc is a FillEllipse; the monotonic Sequence proves the order.

    [Fact]
    public void PaintOrder_RightmostRingDrawnFirst_LeftmostLast()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        var m = g.MeasureOverride(new Size(0, 0));
        var ctx = new RecordingDrawingContext();

        g.PaintContentForTest(ctx, new Rectangle(0, 0, m.Width, m.Height));

        var rings = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        Assert.Equal(3, rings.Count);
        // Strictly decreasing X as the sequence advances: first-drawn is the rightmost disc, last-drawn the
        // leftmost — which is exactly what puts the leftmost disc's ring on top of its right neighbour.
        for (int i = 1; i < rings.Count; i++)
            Assert.True(
                rings[i].X < rings[i - 1].X,
                $"ring {i} (x={rings[i].X}) should sit left of ring {i - 1} (x={rings[i - 1].X})"
            );
    }

    // ── Hit-test consistency: a point in an overlap region resolves to the VISUALLY-TOP (leftmost) disc ─

    [Fact]
    public void HitTest_OverlapRegion_ResolvesToVisuallyTopAvatar()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        int px = g.DiscSize;
        int step = g.Step;

        // AB spans X [0, px); CD spans [step, step+px). Their overlap is [step, px). A point there is inside
        // BOTH discs — the classic inversion trap. It must resolve to AB (leftmost, drawn last, on top).
        int x = step + 1;
        int y = px / 2;
        Assert.True(x < px, "chosen point must lie inside both AB and CD");

        var hit = g.AvatarAt(x, y);
        Assert.Same(g.Avatars[0], hit); // AB — the visually-top disc, NOT CD underneath
        Assert.NotSame(g.Avatars[1], hit);
    }

    [Fact]
    public void HitTest_ReturnsSameAvatarThatPaintsLastAtThePoint()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        int px = g.DiscSize;
        int step = g.Step;
        int x = step + 1;
        int y = px / 2;

        // The paint z-order at the point: among discs covering it, the one with the HIGHEST paint sequence is
        // visually on top. Assert AvatarAt returns exactly that disc — tying hit-order to paint-order directly.
        var m = g.MeasureOverride(new Size(0, 0));
        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(0, 0, m.Width, m.Height));

        bool Covers(int i)
        {
            var b = g.SlotBounds(i);
            return x >= b.X && x < b.X + b.Width && y >= b.Y && y < b.Y + b.Height;
        }

        // Map each covering disc to the paint sequence of its ring (FillEllipse X == slot.X - Ring). The disc
        // painted LAST (highest sequence) is the one visually on top — AvatarAt must return exactly that one.
        var covering = Enumerable.Range(0, g.Slots.Count).Where(Covers).ToList();
        Assert.True(covering.Count >= 2, "the point must lie under at least two overlapping discs");
        int topmostBySequence = covering
            .OrderByDescending(i => ctx.Rects.Single(r => r.Op == "FillEllipse" && r.X == g.SlotBounds(i).X - 2f).Sequence)
            .First();
        Assert.Same(g.Slots[topmostBySequence], g.AvatarAt(x, y));
    }

    // ── "+N" overflow: past Max, the excess collapses into ONE neutral disc reading "+N" ────────────

    [Fact]
    public void Overflow_PastMax_SynthesizesOneNeutralPlusNDisc()
    {
        var g = Group(3, Avatar.AvatarSize.Md, "AB", "CD", "EF", "GH", "IJ"); // 5 added, Max 3

        Assert.Equal(4, g.Slots.Count); // 3 shown + 1 overflow disc
        Assert.Same(g.Avatars[0], g.Slots[0]);
        Assert.Same(g.Avatars[1], g.Slots[1]);
        Assert.Same(g.Avatars[2], g.Slots[2]);

        var overflow = g.Slots[^1]; // rightmost, bottom of the stack
        Assert.Equal("+2", overflow.Initials); // 5 - 3
        Assert.Null(overflow.CustomBackground); // neutral, not identity-hued
        Assert.False(overflow.UseIdentityColor);
        Assert.DoesNotContain(overflow, g.Avatars); // synthesized, not a caller avatar
    }

    [Fact]
    public void Overflow_AbsentWhenCountAtOrBelowMax()
    {
        var g = Group(3, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        Assert.Equal(3, g.Slots.Count);
        Assert.All(g.Slots, s => Assert.Contains(s, g.Avatars));
    }

    [Fact]
    public void Overflow_RecountsWhenMaxChanges()
    {
        var g = Group(5, Avatar.AvatarSize.Md, "AB", "CD", "EF", "GH");
        Assert.Equal(4, g.Slots.Count); // no overflow at Max 5

        g.Max = 2;
        Assert.Equal(3, g.Slots.Count); // 2 shown + "+2"
        Assert.Equal("+2", g.Slots[^1].Initials);
    }

    // ── Ring: 2px host-surface colour ───────────────────────────────────────────────────────────────

    [Fact]
    public void Ring_PaintsInHostSurfaceColour()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD");
        var m = g.MeasureOverride(new Size(0, 0));
        var ctx = new RecordingDrawingContext();

        g.PaintContentForTest(ctx, new Rectangle(0, 0, m.Width, m.Height));

        var rings = ctx.Rects.Where(r => r.Op == "FillEllipse").ToList();
        Assert.Equal(2, rings.Count);
        // Parentless group: GetInheritedBackground falls back to its own painted surface (SurfaceBase).
        Assert.All(rings, r => Assert.Equal(ThemeManager.Current.SurfaceBase, r.Color));
    }

    // ── Sizes: every disc shares the group's size from the Avatar ramp ──────────────────────────────

    [Fact]
    public void Sizes_AllDiscsShareGroupSize()
    {
        var g = Group(3, Avatar.AvatarSize.Lg, "AB", "CD", "EF");
        Assert.All(g.Slots, s => Assert.Equal(Avatar.AvatarSize.Lg, s.Size));
        Assert.Equal(Avatar.PixelSize(Avatar.AvatarSize.Lg), g.DiscSize);
    }

    // ── Builder / Draml parity ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void ViewAvatarGroup_BuildsGroupWithAvatarsInOrder()
    {
        var g = View.AvatarGroup(Avatar.AvatarSize.Md, new Avatar { Initials = "AB" }, new Avatar { Initials = "CD" });
        Assert.Equal(2, g.Avatars.Count);
        Assert.Equal("AB", g.Avatars[0].Initials);
        Assert.Equal("CD", g.Avatars[1].Initials);
        Assert.Equal(Avatar.AvatarSize.Md, g.Size);
    }
}
