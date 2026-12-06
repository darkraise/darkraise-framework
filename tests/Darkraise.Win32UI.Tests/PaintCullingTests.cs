namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PaintCullingTests
{
    public PaintCullingTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static T Place<T>(ContainerControl parent, T child, int x, int y, int w, int h)
        where T : Control
    {
        parent.Add(child);
        (child.X, child.Y, child.Width, child.Height) = (x, y, w, h);
        return child;
    }

    private static ScrollViewer CardScroller(Func<int, bool> include)
    {
        var window = WindowTreeFixture.Create();
        var scroller = Place(window, new ScrollViewer(), 0, 0, 300, 300);
        var content = Place(scroller, new Panel(), 0, 0, 280, 5000);
        var cards = new List<(Panel Card, Label Label, int Index)>();
        for (int i = 0; i < 50; i++)
        {
            if (!include(i))
                continue;
            var card = new Panel();
            content.Add(card);
            var label = new Label { Text = $"Card {i}" };
            card.Add(label);
            cards.Add((card, label, i));
        }
        scroller.PerformLayout();
        // The layout pass fills each card to the content box; the fixture places them itself.
        foreach (var (card, label, i) in cards)
        {
            (card.X, card.Y, card.Width, card.Height) = (0, 100 * i, 280, 100);
            (label.X, label.Y, label.Width, label.Height) = (0, 0, 280, 100);
        }
        scroller.ScrollTo(1000);
        return scroller;
    }

    private static RecordingDrawingContext Record(Control root, int width, int height, Rectangle? cullRect = null)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, ctx, width, height, cullRect);
        return ctx;
    }

    [Fact]
    public void A4_a_scrolled_scroller_paints_only_the_cards_its_viewport_meets()
    {
        var all = Record(CardScroller(_ => true), 300, 300);
        int culled = VisualTreeRenderer.CulledNodeCountForTest;
        var subset = Record(CardScroller(i => i is >= 9 and <= 13), 300, 300);

        Assert.Equal(["Card 9", "Card 10", "Card 11", "Card 12", "Card 13"], all.Texts.Select(t => t.Text));
        Assert.Equal(subset.Texts, all.Texts);
        Assert.Equal(subset.Rects, all.Rects);
        Assert.Equal(subset.Shadows, all.Shadows);
        Assert.Equal(subset.Clips, all.Clips);
        Assert.Equal(90, culled);
    }

    [Theory]
    [InlineData("inside")]
    [InlineData("overscan")]
    [InlineData("overflowing child")]
    [InlineData("effect space")]
    [InlineData("opted out below the viewport")]
    public void A5_culling_still_paints_the_cases_it_must(string row)
    {
        var window = WindowTreeFixture.Create();
        Rectangle? cull = new Rectangle(0, 0, 100, 100);
        switch (row)
        {
            case "inside":
                Place(window, new Label { Text = "t" }, 80, 80, 50, 20);
                break;
            case "overscan":
                Place(window, new Label { Text = "t" }, 120, 40, 20, 20);
                break;
            case "overflowing child":
                var panel = Place(window, new Panel { BackgroundColor = new Color(0, 0, 255) }, 200, 200, 50, 50);
                Place(panel, new Label { Text = "t" }, -150, -150, 60, 20);
                break;
            case "effect space":
                var transition = Place(window, new Transition(), 500, 500, 50, 50);
                Place(transition, new Label { Text = "t" }, 0, 0, 50, 20);
                break;
            default:
                var scroller = Place(window, new ScrollViewer(), 0, 0, 300, 100);
                var content = Place(scroller, new Panel(), 0, 0, 300, 400);
                var list = Place(content, new ListBox(), 0, 300, 300, 100);
                list.Items.AddRange(["r1", "r2", "r3"]);
                list.RefreshItems();
                (list.X, list.Y, list.Width, list.Height) = (0, 300, 300, 100);
                cull = null;
                break;
        }

        var ctx = Record(window, 800, 600, cull);

        if (row == "opted out below the viewport")
        {
            Assert.Equal(["r1", "r2", "r3"], ctx.Texts.Select(t => t.Text).Where(t => t.StartsWith('r')));
            return;
        }
        Assert.Contains(ctx.Texts, t => t.Text == "t");
        if (row == "overflowing child")
            Assert.DoesNotContain(ctx.Rects, r => r.X == 200 && r.Y == 200 && r.W == 50 && r.H == 50);
    }

    [Fact]
    public void A3_an_opted_out_control_outside_the_dirty_rectangle_records_nothing()
    {
        var window = WindowTreeFixture.Create();
        Place(window, new Label { Text = "near" }, 10, 10, 50, 20);
        var list = Place(window, new ListBox(), 400, 400, 200, 100);
        list.Items.AddRange(["r1", "r2"]);
        list.RefreshItems();
        (list.X, list.Y, list.Width, list.Height) = (400, 400, 200, 100);
        var badge = Place(window, new Badge { Text = "9" }, 400, 300, 40, 40);
        badge.Child = new Label { Text = "badged" };
        (badge.X, badge.Y, badge.Width, badge.Height) = (400, 300, 40, 40);

        var ctx = Record(window, 800, 600, new Rectangle(0, 0, 100, 100));

        Assert.Contains(ctx.Texts, t => t.Text == "near");
        Assert.DoesNotContain(ctx.Texts, t => t.X >= 300 && t.Y >= 250);
        Assert.DoesNotContain(ctx.Rects, r => r.X >= 300 && r.Y >= 250);
    }

    [Fact]
    public void A4_a_whole_render_culls_to_the_client_rectangle()
    {
        var window = WindowTreeFixture.Create();
        Place(window, new Label { Text = "far" }, 900, 700, 50, 20);
        Place(window, new Label { Text = "near" }, 10, 10, 50, 20);

        var ctx = Record(window, 800, 600);

        Assert.Contains(ctx.Texts, t => t.Text == "near");
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "far");
    }
}

[Collection(PartialRepaintSwitchesCollection.Name)]
public class PaintCullingSwitchTests
{
    [Fact]
    public void A5_culling_switched_off_paints_everything()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var window = WindowTreeFixture.Create();
        var label = new Label { Text = "far" };
        window.Add(label);
        (label.X, label.Y, label.Width, label.Height) = (500, 500, 50, 20);
        bool previous = PartialRepaint.CullingEnabled;
        PartialRepaint.CullingEnabled = false;
        try
        {
            var ctx = new RecordingDrawingContext();
            VisualTreeRenderer.Render(window, ctx, 800, 600, new Rectangle(0, 0, 100, 100));

            Assert.Contains(ctx.Texts, t => t.Text == "far");
        }
        finally
        {
            PartialRepaint.CullingEnabled = previous;
        }
    }
}
