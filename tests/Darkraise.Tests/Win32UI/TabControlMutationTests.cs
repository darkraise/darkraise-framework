namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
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
        int from = -1,
            to = -1;
        tc.TabReordered += (t, f, t2) =>
        {
            moved = t;
            from = f;
            to = t2;
        };

        tc.MoveTab(0, 1);

        Assert.Equal("A", moved?.Header);
        Assert.Equal(0, from);
        Assert.Equal(1, to);
    }

    [Fact]
    public void HeaderTemplate_IsInvokedOnce_WhenTabAdded()
    {
        var tc = new TabControl();
        int calls = 0;
        var tab = new TabItem
        {
            Header = "Custom",
            HeaderTemplate = _ =>
            {
                calls++;
                return new Label();
            },
        };
        tc.AddTab(tab);

        Assert.Equal(1, calls);
    }

    [Fact]
    public void HeaderTemplate_CrashingFactory_DoesNotThrow()
    {
        var tc = new TabControl();
        var tab = new TabItem { Header = "Boom", HeaderTemplate = _ => throw new InvalidOperationException("boom") };

        var ex = Record.Exception(() => tc.AddTab(tab));
        Assert.Null(ex);
    }

    [Fact]
    public void RemoveTabAt_ActiveMiddleTab_SelectsLeftNeighbour()
    {
        var tc = new TabControl();
        var a = new TabItem("A");
        tc.AddTab(a);
        tc.AddTab(new TabItem("B"));
        tc.AddTab(new TabItem("C"));
        tc.ActiveTabIndex = 1;
        int changes = 0;
        tc.ActiveTabChanged += _ => changes++;

        tc.RemoveTabAt(1); // remove active B -> [A, C], active -> A

        Assert.Same(a, tc.ActiveTab);
        Assert.Equal(0, tc.ActiveTabIndex);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void RemoveTabAt_ActiveLastTab_ClampsToNewLast()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B"));
        tc.AddTab(new TabItem("C"));
        tc.ActiveTabIndex = 2;

        tc.RemoveTabAt(2); // remove active last -> [A, B], active -> B (new last)

        Assert.Equal(1, tc.ActiveTabIndex);
    }

    [Fact]
    public void RemoveTabAt_BeforeActive_KeepsSameActiveTab()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        tc.AddTab(new TabItem("B"));
        var c = new TabItem("C");
        tc.AddTab(c);
        tc.ActiveTabIndex = 2;

        tc.RemoveTabAt(0); // remove a non-active tab before the active one -> C stays active at index 1

        Assert.Same(c, tc.ActiveTab);
        Assert.Equal(1, tc.ActiveTabIndex);
    }

    [Fact]
    public void RemoveTabAt_LastRemainingTab_EmptiesAndDeselects()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));

        tc.RemoveTabAt(0);

        Assert.Empty(tc.Tabs);
        Assert.Null(tc.ActiveTab);
        Assert.Equal(-1, tc.ActiveTabIndex);
    }

    [Fact]
    public void RemoveActiveTab_SkipsDisabledNeighbour()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A") { IsEnabled = false });
        tc.AddTab(new TabItem("B"));
        var c = new TabItem("C");
        tc.AddTab(c);
        tc.ActiveTabIndex = 1; // B (enabled)

        tc.RemoveTabAt(1); // remove B -> [A(disabled), C]; left neighbour A is disabled -> select C

        Assert.Same(c, tc.ActiveTab);
    }

    [Fact]
    public void MoveTab_PreservesActiveTabIdentity()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        var b = new TabItem("B");
        tc.AddTab(b);
        tc.AddTab(new TabItem("C"));
        tc.ActiveTabIndex = 1; // B

        tc.MoveTab(0, 2); // [B, C, A] — B is now at index 0

        Assert.Same(b, tc.ActiveTab);
        Assert.Equal(0, tc.ActiveTabIndex);
    }

    [Fact]
    public void HeaderTemplate_ControlRemoved_WhenTabRemoved()
    {
        var tc = new TabControl();
        int creates = 0;
        var tab = new TabItem
        {
            Header = "Custom",
            HeaderTemplate = _ =>
            {
                creates++;
                return new Label();
            },
        };
        tc.AddTab(tab);
        tc.AddTab(new TabItem("B"));
        tc.RemoveTab(tab);

        // After removal the factory should not be re-invoked, and no exception should occur.
        Assert.Equal(1, creates);
    }
}
