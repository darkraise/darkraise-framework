namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabControlMutationTests
{
    public TabControlMutationTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    [Fact]
    public void AddTab_FiresTabAddedBeforeActiveTabChanged()
    {
        var tc = new TabControl();
        var order = new List<string>();
        tc.TabAdded += _ => order.Add("added");
        tc.ActiveTabChanged += _ => order.Add("active");

        tc.AddTab(new TabItem("A"));

        Assert.Equal(new[] { "added", "active" }, order);
    }

    [Fact]
    public void AddTab_WhenCanAddTabsFalse_IsNoOp()
    {
        var tc = new TabControl { CanAddTabs = false };
        tc.AddTab(new TabItem("A"));
        Assert.Empty(tc.Tabs);
    }

    [Fact]
    public void RemoveTabAt_WhenCanRemoveTabsFalse_ReturnsFalse()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.CanRemoveTabs = false;
        Assert.False(tc.RemoveTabAt(0));
        Assert.Single(tc.Tabs);
    }

    [Fact]
    public void MoveTab_WhenCanReorderTabsFalse_Throws()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B"));
        tc.CanReorderTabs = false;
        Assert.Throws<InvalidOperationException>(() => tc.MoveTab(0, 1));
    }

    [Fact]
    public void MoveTab_FiresTabReordered()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B"));
        TabItem? moved = null;
        int from = -1, to = -1;
        tc.TabReordered += (t, f, t2) => { moved = t; from = f; to = t2; };

        tc.MoveTab(0, 1);

        Assert.Equal("A", moved?.Header);
        Assert.Equal(0, from);
        Assert.Equal(1, to);
    }
}
