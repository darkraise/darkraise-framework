namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CollapsibleChevronPlacementTests
{
    private const int HeaderHeight = 32;

    public CollapsibleChevronPlacementTests() => ThemeManager.Initialize();

    private sealed class Probe(int w, int h) : Control
    {
        public Rectangle ArrangedBounds { get; private set; }

        public override Size MeasureOverride(Size available) => new(w, h);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        protected override string GetWindowClassName() => "ChevronPlacementProbe";
    }

    private static Collapsible Pane(ChevronPlacement placement, Control? actions = null)
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Width = 300,
            Height = HeaderHeight + 50,
            Title = "Section",
            Content = new Probe(200, 50),
            HeaderActions = actions,
            ChevronPlacement = placement,
        };
        pane.PerformLayout();
        return pane;
    }

    private static RecordingDrawingContext Render(Control control)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(control, ctx, control.Width, control.Height);
        return ctx;
    }

    [Fact]
    public void Default_IsTrailing()
    {
        Assert.Equal(ChevronPlacement.Trailing, new Collapsible().ChevronPlacement);
    }

    [Fact]
    public void Leading_PutsTheChevronBeforeTheTitle()
    {
        var ctx = Render(Pane(ChevronPlacement.Leading));

        var chevron = Assert.Single(ctx.Rects, r => r.Op == "StrokePath");
        var title = Assert.Single(ctx.Texts, t => t.Text == "Section");
        Assert.True(chevron.X < title.X);
        Assert.True(chevron.X < ThemeManager.Current.SpacingSm + 16f);
        Assert.Equal(ThemeManager.Current.SpacingSm + 16 + ThemeManager.Current.SpacingXs, (int)title.X);
    }

    [Fact]
    public void Trailing_KeepsTheChevronAfterTheTitle()
    {
        var ctx = Render(Pane(ChevronPlacement.Trailing));

        var chevron = Assert.Single(ctx.Rects, r => r.Op == "StrokePath");
        var title = Assert.Single(ctx.Texts, t => t.Text == "Section");
        Assert.True(chevron.X > title.X);
        Assert.Equal(ThemeManager.Current.SpacingSm, (int)title.X);
    }

    [Fact]
    public void Leading_SeatsTheActionsAtTheTrailingInset()
    {
        var actions = new Probe(48, 16);
        Pane(ChevronPlacement.Leading, actions);

        Assert.Equal(300 - ThemeManager.Current.SpacingSm, actions.ArrangedBounds.X + actions.ArrangedBounds.Width);
    }

    [Fact]
    public void Leading_TitleRunsToTheTrailingInset_WithoutActions()
    {
        var pane = Pane(ChevronPlacement.Leading);
        int titleX = ThemeManager.Current.SpacingSm + 16 + ThemeManager.Current.SpacingXs;

        float width = pane.TitleWidth(new Rectangle(0, HeaderHeight, 300, 50), titleX);

        Assert.Equal(300 - ThemeManager.Current.SpacingSm - titleX, width);
    }

    [Fact]
    public void Markup_SetsTheChevronPlacement()
    {
        var view = DramlView.Parse("""<View><Collapsible Title="S" ChevronPlacement="Leading" /></View>""");

        Assert.Equal(ChevronPlacement.Leading, Assert.IsType<Collapsible>(view.Root).ChevronPlacement);
    }
}
