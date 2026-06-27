namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DockPaneTests
{
    public DockPaneTests() => ThemeManager.Initialize();

    private sealed class Fixed(int w, int h) : Control
    {
        public override Size MeasureOverride(Size available) => new(w, h);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "DockPaneFixed";
    }

    [Fact]
    public void Right_ContentSized_MeasuresContentWidth_FillsHeight()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Content = new Fixed(120, 40) };
        var size = pane.MeasureOverride(new Size(400, 300));
        Assert.Equal(120, size.Width); // docked axis = content width
        Assert.Equal(300, size.Height); // cross axis fills
    }

    [Fact]
    public void Bottom_ContentSized_MeasuresContentHeight_FillsWidth()
    {
        var pane = new DockPane { Edge = DockEdge.Bottom, Content = new Fixed(120, 40) };
        var size = pane.MeasureOverride(new Size(400, 300));
        Assert.Equal(400, size.Width);
        Assert.Equal(40, size.Height);
    }
}
