namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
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

        // Map each covering disc to the paint sequence of its ring. The ring is concentric with its disc, so
        // match on centre — this test pins hit-order against paint-order and must not also move if the ring
        // width changes. The disc painted LAST (highest sequence) is visually on top; AvatarAt must return it.
        int RingSequence(int slot)
        {
            var b = g.SlotBounds(slot);
            float centre = b.X + b.Width / 2f;
            return ctx.Rects.Single(r => r.Op == "FillEllipse" && r.X + r.W / 2f == centre).Sequence;
        }

        var covering = Enumerable.Range(0, g.Slots.Count).Where(Covers).ToList();
        Assert.True(covering.Count >= 2, "the point must lie under at least two overlapping discs");
        int topmostBySequence = covering.OrderByDescending(RingSequence).First();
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

    [Fact]
    public void Ring_IsATwoPixelBandOnEverySideOfTheDisc()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD");
        var m = g.MeasureOverride(new Size(0, 0));
        var ctx = new RecordingDrawingContext();

        g.PaintContentForTest(ctx, new Rectangle(0, 0, m.Width, m.Height));

        // Left-to-right, so rings[i] is slot i's. The ring is the disc grown by 2px on every side: it starts
        // 2px above and left of the disc and is 4px larger on both axes.
        var rings = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.X).ToList();
        Assert.Equal(2, rings.Count);
        for (int i = 0; i < rings.Count; i++)
        {
            var b = g.SlotBounds(i);
            Assert.Equal(b.X - 2f, rings[i].X);
            Assert.Equal(b.Y - 2f, rings[i].Y);
            Assert.Equal(g.DiscSize + 4f, rings[i].W);
            Assert.Equal(g.DiscSize + 4f, rings[i].H);
        }
    }

    // ── Measured footprint: (slots - 1) * step + size wide, size tall; the ring bleeds outside it ───

    [Theory]
    [InlineData(Avatar.AvatarSize.Sm)]
    [InlineData(Avatar.AvatarSize.Md)]
    [InlineData(Avatar.AvatarSize.Lg)]
    public void Measure_TwoAvatars_IsOneStepPlusOneDisc(Avatar.AvatarSize size)
    {
        int px = Avatar.PixelSize(size);
        int step = px - px / 3;
        var g = Group(10, size, "AB", "CD");

        var m = g.MeasureOverride(new Size(0, 0));

        Assert.Equal(step + px, m.Width);
        Assert.Equal(px, m.Height);
    }

    [Theory]
    [InlineData(Avatar.AvatarSize.Sm)]
    [InlineData(Avatar.AvatarSize.Md)]
    [InlineData(Avatar.AvatarSize.Lg)]
    public void Measure_ThreeAvatars_IsTwoStepsPlusOneDisc(Avatar.AvatarSize size)
    {
        int px = Avatar.PixelSize(size);
        int step = px - px / 3;
        var g = Group(10, size, "AB", "CD", "EF");

        var m = g.MeasureOverride(new Size(0, 0));

        Assert.Equal(2 * step + px, m.Width);
        Assert.Equal(px, m.Height);
    }

    [Theory]
    [InlineData(Avatar.AvatarSize.Sm)]
    [InlineData(Avatar.AvatarSize.Md)]
    [InlineData(Avatar.AvatarSize.Lg)]
    public void Measure_FiveAvatarsCappedAtThree_CountsFourSlots(Avatar.AvatarSize size)
    {
        int px = Avatar.PixelSize(size);
        int step = px - px / 3;
        var g = Group(3, size, "AB", "CD", "EF", "GH", "IJ"); // 3 shown + one "+2" disc

        var m = g.MeasureOverride(new Size(0, 0));

        Assert.Equal(4, g.Slots.Count); // the measured width follows the SLOT count, not the avatar count
        Assert.Equal(3 * step + px, m.Width);
        Assert.Equal(px, m.Height);
    }

    [Fact]
    public void Measure_EmptyGroup_IsZero()
    {
        var g = new AvatarGroup();

        var m = g.MeasureOverride(new Size(0, 0));

        Assert.Equal(0, m.Width);
        Assert.Equal(0, m.Height);
    }

    // ── Padding: the discs paint inside the content box, so hit-test and arrange read the same box ──

    [Fact]
    public void Padding_APressOnThePaintedRightmostDisc_HitsIt_AndArrangeFollows()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        g.Padding = new Padding(6, 4, 3, 5);
        g.BorderThickness = new Darkraise.Win32UI.Graphics.BorderThickness(2f);
        g.Width = 200;
        g.Height = 60;
        var ctx = new RecordingDrawingContext();

        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(g, ctx, 200, 60);

        // Each ring is its disc grown by 2px per side; the rightmost ring belongs to the rightmost disc.
        var rings = ctx.Rects.Where(r => r.Op == "FillEllipse" && r.W == g.DiscSize + 4f).OrderBy(r => r.X).ToList();
        Assert.Equal(3, rings.Count);
        var rightmost = rings[^1];
        int x = (int)(rightmost.X + rightmost.W) - 4; // 2px inside the painted disc's right edge
        int y = (int)(rightmost.Y + rightmost.H / 2f);
        Assert.Same(g.Slots[2], g.AvatarAt(x, y));

        g.PerformLayout();
        Assert.Equal(8, g.Slots[0].X); // border 2 + Padding.Left 6
        Assert.Equal(6, g.Slots[0].Y); // border 2 + Padding.Top 4
    }

    [Fact]
    public void Padding_MeasureGrowsByTheInsets()
    {
        var plain = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF").MeasureOverride(new Size(0, 0));
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        g.Padding = new Padding(6, 4, 3, 5);
        g.BorderThickness = new Darkraise.Win32UI.Graphics.BorderThickness(2f);

        var padded = g.MeasureOverride(new Size(0, 0));

        Assert.Equal(plain.Width + 13, padded.Width); // 6 + 3 + 2 * 2
        Assert.Equal(plain.Height + 13, padded.Height); // 4 + 5 + 2 * 2
    }

    [Fact]
    public void Padding_APointJustOutsideTheContentBoxMissesTheFirstDisc_AndJustInsideHitsIt()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        g.Padding = new Padding(6, 4, 3, 5);
        g.BorderThickness = new Darkraise.Win32UI.Graphics.BorderThickness(2f);
        g.Width = 200;
        g.Height = 60;
        // The content box starts at (8, 6): border 2 plus Padding.Left 6, border 2 plus Padding.Top 4.
        int midY = 6 + g.DiscSize / 2;

        Assert.Null(g.AvatarAt(7, midY)); // the left padding
        Assert.Same(g.Slots[0], g.AvatarAt(8, midY));
        Assert.Null(g.AvatarAt(10, 5)); // the top padding
        Assert.Same(g.Slots[0], g.AvatarAt(10, 6));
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

    [Fact]
    public void Draml_AvatarChildren_LandInSlots_NotChildren()
    {
        var view = DramlView.Parse(
            """
            <View>
              <AvatarGroup Size="Lg" Max="2">
                <Avatar Initials="AB" />
                <Avatar Initials="CD" />
                <Avatar Initials="EF" />
              </AvatarGroup>
            </View>
            """
        );

        var g = Assert.IsType<AvatarGroup>(view.Root);
        Assert.Empty(g.Children);
        Assert.Equal(["AB", "CD", "+1"], g.Slots.Select(s => s.Initials));
        Assert.All(g.Slots, s => Assert.Equal(Avatar.AvatarSize.Lg, s.Size));
    }

    [Fact]
    public void Draml_PerAvatarSize_IsRejected()
    {
        // The group re-stamps every slot with its own Size, so a per-disc Size could never survive any
        // ordering — the slot rejects it outright instead of accepting markup that provably does nothing.
        var error = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><AvatarGroup><Avatar Initials="AB" Size="Lg" /></AvatarGroup></View>""")
        );
        Assert.Contains("Size", error.Message);
    }
}
