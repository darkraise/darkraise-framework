namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ListBoxHostingTests
{
    public ListBoxHostingTests() => ThemeManager.Initialize();

    private sealed class HostProbe : Control
    {
        public static readonly Color Sentinel = Color.FromArgb(255, 5, 6, 7);
        public bool Disposed;
        public int Downs;
        public int Clicks;
        public int? LastX;
        public int? LastY;

        public HostProbe(bool focusable = true)
        {
            UsesBoxModel = true;
            Focusable = focusable;
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area) =>
            ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, Sentinel);

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            Downs++;
            LastX = x;
            LastY = y;
        }

        protected internal override void OnClick()
        {
            base.OnClick();
            Clicks++;
        }

        protected override void OnDisposing()
        {
            base.OnDisposing();
            Disposed = true;
        }
    }

    private static ListBox MakeList(Func<int, Control> itemControl, int items = 3, int height = 200)
    {
        var list = new ListBox
        {
            Width = 200,
            Height = height,
            ItemHeight = 24,
            ItemControl = itemControl,
        };
        for (int i = 0; i < items; i++)
            list.Items.Add($"item {i}");
        return list;
    }

    private static RecordingDrawingContext Paint(ListBox list)
    {
        var ctx = new RecordingDrawingContext();
        list.PaintContentForTest(ctx, new Rectangle(1, 1, list.Width - 2, list.Height - 2));
        return ctx;
    }

    private static bool IsSentinel(RecordingDrawingContext.RecordedRect r) =>
        r.Op == "FillRectangle" && r.Color.R == 5 && r.Color.G == 6 && r.Color.B == 7;

    [Fact]
    public void ItemControl_Unset_ByDefault() => Assert.Null(new ListBox().ItemControl);

    [Fact]
    public void ItemControl_Realizes_VisibleRow_DrawnThroughSlot()
    {
        var probe = new HostProbe();
        var list = MakeList(_ => probe, items: 1);

        var ctx = Paint(list);

        Assert.Contains(ctx.Rects, IsSentinel);
        Assert.True(probe.IsVisualNode);
    }

    [Fact]
    public void ItemControl_RealizesOnePerVisibleRow_CachedAcrossRepaints()
    {
        int built = 0;
        var list = MakeList(_ =>
        {
            built++;
            return new HostProbe();
        });

        Paint(list);
        Assert.Equal(3, built); // one per visible row

        Paint(list);
        Assert.Equal(3, built); // cached — not rebuilt on the second paint
    }

    [Fact]
    public void ItemControl_WinsOver_ItemTemplate()
    {
        var templateColor = Color.FromArgb(255, 9, 9, 9);
        var list = MakeList(_ => new HostProbe(), items: 1);
        list.ItemTemplate = (ctx, c) => ctx.FillRectangle(c.Bounds.X, c.Bounds.Y, c.Bounds.Width, c.Bounds.Height, templateColor);

        var ctx = Paint(list);

        Assert.Contains(ctx.Rects, IsSentinel); // hosted control drew
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color.R == 9 && r.Color.G == 9 && r.Color.B == 9);
    }

    [Fact]
    public void ItemControl_Click_AtDrawnPosition_RoutesToControl_NotListBox()
    {
        var probe = new HostProbe(focusable: true);
        var list = MakeList(_ => probe, items: 1);
        Paint(list); // realize + arrange into row 0

        // Row 0's RowContentRect(0) is (3, 3, 194, 24): border(1) + fillInset(2), border(1) + topPad(2),
        // 200 - border*2 - fillInset*2. The HOSTED content rect insets that by the Comfortable-density
        // tokens (SpacingSm=8 horizontal, SpacingXs=4 vertical — ThemeManager's test default from
        // ThemeManager.Initialize()), giving an origin of (11, 7). Click 10px right / 12px down of it.
        list.OnMouseMove(21, 19);
        list.OnMouseDown(MouseButton.Left, 21, 19);
        list.OnMouseUp(MouseButton.Left, 21, 19);
        list.OnClick();

        Assert.Equal(10, probe.LastX); // hit-rect == render-rect: local coords from the drawn origin
        Assert.Equal(12, probe.LastY);
        Assert.True(probe.Clicks > 0);
        Assert.Equal(-1, list.SelectedIndex); // the interactive control owned the click — no row selection
    }

    [Fact]
    public void ItemControl_Renders_InsetByDensityTrackedPadding()
    {
        var list = MakeList(_ => new HostProbe(), items: 1);

        var ctx = Paint(list);

        // RowContentRect(0) on this bordered, non-overflowing, 1-item, ItemHeight=24, Width=200 list is
        // (3, 3, 194, 24). HostedContentRect(0) insets that by the Comfortable-density tokens
        // (SpacingSm=8 horizontal, SpacingXs=4 vertical): (3+8, 3+4, 194-16, 24-8) = (11, 7, 178, 16).
        var sentinel = Assert.Single(ctx.Rects, IsSentinel);
        Assert.Equal(11f, sentinel.X);
        Assert.Equal(7f, sentinel.Y);
        Assert.Equal(178f, sentinel.W);
        Assert.Equal(16f, sentinel.H);
    }

    [Fact]
    public void RowContentRect_IsUnaffectedByTheHostedContentInset()
    {
        // Guards T-2.5's row editor (FileBrowserView's new-folder row, opened over the FULL row) and
        // ItemIndexAt from this change: hand-derived for a bordered, non-overflowing, 3-item,
        // ItemHeight=24, Width=200 list — x = 1(border) + 2(fillInset), y = 1(border) + 2(topPad) +
        // 1 * 26(stride = ItemHeight + 2), width = 200 - 2(border*2) - 4(fillInset*2).
        var list = MakeList(_ => new HostProbe(), items: 3);

        Assert.Equal(new Rectangle(3, 29, 194, 24), list.RowContentRect(1));
    }

    [Theory]
    [InlineData(Density.Compact, 10, 7, 180, 16)]
    [InlineData(Density.Comfortable, 11, 7, 178, 16)]
    [InlineData(Density.Spacious, 12, 8, 176, 14)]
    public void HostedContentRect_InsetsRowContentRect_ByDensityTrackedSpacing(Density density, int x, int y, int w, int h)
    {
        // RowContentRect(0) on this bordered, non-overflowing, 1-item, ItemHeight=24, Width=200 list is
        // (3, 3, 194, 24) at EVERY density — border/fillInset/topPad are RowContentRect's own fixed
        // constants, not tokens. Only the ADDED hosted inset varies with density (DensityMetrics.Scale:
        // geometry factors 0.875 / 1.0 / 1.15 applied to the Comfortable base then MathF.Round to the
        // nearest int — verified against DensityMetrics.Scale/DensityMetrics.Comfortable directly, not
        // read back from ListBox):
        //   Compact:     SpacingSm = round(8 * 0.875) = 7,  SpacingXs = round(4 * 0.875) = 4
        //                -> (3+7, 3+4, 194-14, 24-8) = (10, 7, 180, 16)
        //   Comfortable: SpacingSm = 8,                     SpacingXs = 4
        //                -> (3+8, 3+4, 194-16, 24-8) = (11, 7, 178, 16)
        //   Spacious:    SpacingSm = round(8 * 1.15) = 9,   SpacingXs = round(4 * 1.15) = 5
        //                -> (3+9, 3+5, 194-18, 24-10) = (12, 8, 176, 14)
        try
        {
            ThemeManager.SetDensity(density);
            var list = MakeList(_ => new HostProbe(), items: 1);

            Assert.Equal(new Rectangle(x, y, w, h), list.HostedContentRect(0));
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }

    [Fact]
    public void ItemControl_Click_OnDisplayOnlyControl_FallsThroughToListBox()
    {
        var probe = new HostProbe(focusable: false);
        var list = MakeList(_ => probe, items: 1);
        Paint(list);

        list.OnMouseMove(13, 15);
        list.OnMouseDown(MouseButton.Left, 13, 15);
        list.OnMouseUp(MouseButton.Left, 13, 15);
        list.OnClick();

        Assert.Equal(0, probe.Downs); // display-only control never received the press
        Assert.Equal(0, list.SelectedIndex); // the click fell through to normal row selection
    }

    [Fact]
    public void ItemControl_Click_OutsideRows_DoesNotReachControl()
    {
        var probe = new HostProbe();
        var list = MakeList(_ => probe, items: 1);
        Paint(list);

        // Below the single realized row — outside every row's content rect.
        list.OnMouseDown(MouseButton.Left, 13, 150);
        list.OnMouseUp(MouseButton.Left, 13, 150);

        Assert.Equal(0, probe.Downs);
    }

    [Fact]
    public void ItemControl_Prune_DisposesControlsPastItemCount()
    {
        var probes = new List<HostProbe>();
        var list = MakeList(_ =>
        {
            var p = new HostProbe();
            probes.Add(p);
            return p;
        });
        Paint(list);
        Assert.Equal(3, list.RealizedItemControlCountForTest);

        list.Items.RemoveAt(2); // index 2 is now stale
        Paint(list);

        Assert.Equal(2, list.RealizedItemControlCountForTest);
        Assert.True(probes[2].Disposed); // pruned + disposed
        Assert.False(probes[0].Disposed);
    }

    [Fact]
    public void ItemControl_Prune_DisposesOffscreenControls_OnScroll()
    {
        var probes = new Dictionary<int, HostProbe>();
        var list = MakeList(
            i =>
            {
                var p = new HostProbe();
                probes[i] = p;
                return p;
            },
            items: 100,
            height: 120
        );
        Paint(list);
        Assert.True(probes.ContainsKey(0));
        Assert.True(list.RealizedItemControlCountForTest < 100); // bounded to the visible window

        list.SnapScrollForTest(26 * 40); // scroll row 0 far out of view
        Paint(list);

        Assert.True(probes[0].Disposed); // row 0 left the window → disposed
        Assert.True(list.RealizedItemControlCountForTest < 100); // still bounded
    }

    [Fact]
    public void ItemControl_Dispose_DisposesAllRealizedControls()
    {
        var probes = new List<HostProbe>();
        var list = MakeList(_ =>
        {
            var p = new HostProbe();
            probes.Add(p);
            return p;
        });
        Paint(list);
        Assert.Equal(3, probes.Count);

        list.Dispose();

        Assert.All(probes, p => Assert.True(p.Disposed));
    }

    [Fact]
    public void ItemControl_ItemsCleared_DisposesRealizedControls_OnNextPaint()
    {
        var probes = new List<HostProbe>();
        var list = MakeList(_ =>
        {
            var p = new HostProbe();
            probes.Add(p);
            return p;
        });
        Paint(list);

        list.Items.Clear();
        Paint(list); // prune sees every index past the (now zero) count

        Assert.All(probes, p => Assert.True(p.Disposed));
        Assert.Equal(0, list.RealizedItemControlCountForTest);
    }
}
