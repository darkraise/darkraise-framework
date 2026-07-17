namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// DirtyTabHeader (shared doc §2.8) — first consumed by the Stage 3 code editor. The
/// TabControl invokes a HeaderTemplate once per tab, so the header must be a live control
/// that re-renders through <see cref="DirtyTabHeader.Refresh"/>.
/// </summary>
[Collection("ThemeManager")]
public class DirtyTabHeaderTests
{
    public DirtyTabHeaderTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static Control Build(TabItem tab, bool dirty, Action<TabItem>? onClose = null) =>
        DirtyTabHeader.Create(IconKind.FileCode, _ => dirty, onClose)(tab);

    private static ContainerControl AsContainer(Control header) => Assert.IsAssignableFrom<ContainerControl>(header);

    [Fact]
    public void DirtyTab_ShowsIconLabelAndDot()
    {
        var header = Build(new TabItem("CodeEditor.cs"), dirty: true, _ => { });
        var children = AsContainer(header).Children;

        Assert.Equal(3, children.Count);
        Assert.IsType<Icon>(children[0]);
        var label = Assert.IsType<Label>(children[1]);
        Assert.Equal("CodeEditor.cs", label.Text);
        var dot = children[2];
        Assert.Equal(new Size(6, 6), dot.Measure(new Size(100, 100)));
        Assert.False(dot.IsHitTestVisible);
    }

    [Fact]
    public void CleanTab_WithCloseHandler_ShowsTheCloseButton()
    {
        TabItem? closed = null;
        var tab = new TabItem("InputRouter.cs");
        var header = Build(tab, dirty: false, t => closed = t);
        var children = AsContainer(header).Children;

        var close = Assert.IsType<Button>(children[2]);
        close.OnClick();
        Assert.Same(tab, closed);
    }

    [Fact]
    public void CleanTab_WithoutCloseHandler_HasNoTrailingAffordance()
    {
        var header = Build(new TabItem("A.cs"), dirty: false);
        Assert.Equal(2, AsContainer(header).Children.Count);
    }

    [Fact]
    public void Refresh_SwapsTheTrailingAffordance_WhenDirtyFlips()
    {
        bool dirty = false;
        var tab = new TabItem("CodeEditor.cs");
        var header = DirtyTabHeader.Create(IconKind.FileCode, _ => dirty, _ => { })(tab);
        Assert.IsType<Button>(AsContainer(header).Children[2]); // clean → close button

        dirty = true;
        DirtyTabHeader.Refresh(header);
        var dot = AsContainer(header).Children[2];
        Assert.IsNotType<Button>(dot);
        Assert.Equal(new Size(6, 6), dot.Measure(new Size(100, 100)));

        dirty = false;
        DirtyTabHeader.Refresh(header);
        Assert.IsType<Button>(AsContainer(header).Children[2]);
    }

    [Fact]
    public void Refresh_PicksUpARenamedHeader()
    {
        var tab = new TabItem("Old.cs");
        var header = Build(tab, dirty: false);
        tab.Header = "New.cs";

        DirtyTabHeader.Refresh(header);

        Assert.Equal("New.cs", Assert.IsType<Label>(AsContainer(header).Children[1]).Text);
    }

    [Fact]
    public void Refresh_OnAForeignControl_IsANoOp()
    {
        var stranger = new Panel();
        DirtyTabHeader.Refresh(stranger); // must not throw
    }

    [Fact]
    public void Header_MeasuresToItsContent_NotTheAvailableWidth()
    {
        var header = Build(new TabItem("CodeEditor.cs"), dirty: true);
        var size = header.Measure(new Size(10_000, 100));
        Assert.InRange(size.Width, 1, 400);
    }

    [Fact]
    public void Header_PassesTabClicksThrough_ButKeepsTheCloseButtonHittable()
    {
        // Observed live: an opaque header swallows tab activation/middle-close/reorder —
        // the deepest hit-visible control wins and the TabControl never sees the click.
        var header = Build(new TabItem("A.cs"), dirty: false, _ => { });

        Assert.False(header.IsHitTestVisible);
        var close = Assert.IsType<Button>(AsContainer(header).Children[2]);
        Assert.True(close.IsHitTestVisible);
    }
}
