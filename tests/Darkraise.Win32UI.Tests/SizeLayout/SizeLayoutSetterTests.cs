namespace Darkraise.Win32UI.Tests.SizeLayout;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A changed <see cref="Control.Width"/> or <see cref="Control.Height"/> records its host once and is laid out by the
/// flush before the next paint. Every test installs the test scheduler, so nothing is posted; no test creates a window.
/// </summary>
[Collection("ThemeManager")]
public sealed class SizeLayoutSetterTests
{
    public SizeLayoutSetterTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private const string LongText =
        "A label long enough to wrap onto more lines when its width is halved, so its height grows at the flush.";

    /// <summary>A child that can ask for the synchronous host layout.</summary>
    private sealed class Relayouting : Panel
    {
        public void Relayout() => RequestHostLayout();
    }

    /// <summary>
    /// The positive control: one changed <c>Width</c> on an attached sibling records its host. It is what fails while
    /// the setters request nothing. The counters are zeroed and the set emptied afterwards.
    /// </summary>
    private static int PositiveControl(PendingHostLayout.TestScope scope, Control attachedSibling)
    {
        int value = attachedSibling.Width == 37 ? 38 : 37;
        attachedSibling.Width = value;
        Assert.Equal(1, PendingHostLayout.CountersForTest.Recorded);
        PendingHostLayout.ResetCountersForTest();
        scope.Flush();
        PendingHostLayout.ResetCountersForTest();
        return value;
    }

    private static (CountingHost Host, Panel Sibling) HostWithSibling()
    {
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        var sibling = new Panel();
        host.Add(sibling);
        Assert.True(sibling.IsVisualNode);
        host.PerformLayout();
        return (host, sibling);
    }

    [Fact]
    public void A_narrower_wrapped_label_moves_its_sibling_at_the_flush()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        host.ClientBounds = new Rectangle(0, 0, 400, 600);
        var label = new Label
        {
            Text = LongText,
            Wrap = true,
            Width = 300,
        };
        var sibling = new Label { Text = "Below" };
        host.Add(label);
        host.Add(sibling);
        host.PerformLayout();
        int heightBefore = label.Height;
        int siblingYBefore = sibling.Y;
        int passes = host.LayoutCount;

        label.Width = 150;

        Assert.Equal(1, PendingHostLayout.CountersForTest.Recorded);
        Assert.Equal(passes, host.LayoutCount);

        scope.Flush();

        Assert.Equal(passes + 1, host.LayoutCount);
        int expected = label.Measure(new Size(150, int.MaxValue)).Height;
        Assert.True(expected > heightBefore, $"precondition: {expected} <= {heightBefore}, the label must wrap further");
        Assert.Equal(expected, label.Height);
        Assert.Equal(siblingYBefore + (label.Height - heightBefore), sibling.Y);
    }

    [Fact]
    public void Many_assignments_under_one_host_cost_one_pass()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        var children = new List<Panel>();
        for (int i = 0; i < 5; i++)
        {
            var child = new Panel();
            host.Add(child);
            children.Add(child);
        }
        host.PerformLayout();
        int passes = host.LayoutCount;

        for (int i = 0; i < children.Count; i++)
        {
            children[i].Width = 100 + i;
            children[i].Height = 20 + i;
        }

        Assert.Equal(10, PendingHostLayout.CountersForTest.Recorded);
        Assert.Equal(1, scope.PendingCount);
        Assert.Equal(1, scope.ScheduledFlushes);
        Assert.Equal(passes, host.LayoutCount);

        scope.Flush();

        Assert.Equal(passes + 1, host.LayoutCount);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact]
    public void An_explicit_host_pass_absorbs_the_assignment()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();

        // A synchronous request from a child lays the host out once and clears the recorded entry.
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        var child = new Relayouting();
        host.Add(child);
        host.PerformLayout();
        int passes = host.LayoutCount;
        child.Width = 150;
        Assert.True(scope.IsPending(host));
        child.Relayout();
        Assert.Equal(passes + 1, host.LayoutCount);
        Assert.False(scope.IsPending(host));
        scope.Flush();
        Assert.Equal(passes + 1, host.LayoutCount);
        Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);

        // A window's arrange is a pass of the window: nothing is left for the flush.
        PendingHostLayout.ResetCountersForTest();
        var window = new Window();
        var panel = new Panel();
        window.Add(panel);
        window.ArrangeForHostTest(960, 640);
        panel.Width = 150;
        Assert.True(scope.IsPending(window));
        window.ArrangeForHostTest(960, 640);
        Assert.False(scope.IsPending(window));
        scope.Flush();
        Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);

        // A direct PerformLayout of a host that skips the base is no clearing point: the flush runs one more.
        PendingHostLayout.ResetCountersForTest();
        var direct = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        var directChild = new Panel();
        direct.Add(directChild);
        direct.PerformLayout();
        int directPasses = direct.LayoutCount;
        directChild.Width = 150;
        direct.PerformLayout();
        Assert.Equal(directPasses + 1, direct.LayoutCount);
        Assert.True(scope.IsPending(direct));
        scope.Flush();
        Assert.Equal(directPasses + 2, direct.LayoutCount);
        Assert.Equal(1, PendingHostLayout.CountersForTest.Flushed);
    }

    public static TheoryData<string> MustNotLayOut =>
        ["re-asserted", "detached", "unattached-parent", "responsive", "inside-host-pass"];

    [Theory]
    [MemberData(nameof(MustNotLayOut))]
    public void Assignments_that_must_not_lay_out(string kind)
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (host, sibling) = HostWithSibling();
        int authored = PositiveControl(scope, sibling);
        int passes = host.LayoutCount;

        switch (kind)
        {
            case "re-asserted":
            {
                sibling.Width = authored;
                Assert.Equal(default, PendingHostLayout.CountersForTest);
                break;
            }
            case "detached":
            {
                var lone = new Panel();
                lone.Width = 120;
                Assert.Equal(1, PendingHostLayout.CountersForTest.DroppedNoHost);
                Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);
                break;
            }
            case "unattached-parent":
            {
                var parent = new Panel();
                var child = new Panel();
                parent.Add(child);
                child.Width = 120;
                Assert.Equal(1, PendingHostLayout.CountersForTest.DroppedNoHost);
                Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);
                break;
            }
            case "responsive":
            {
                Control.BeginResponsiveResolve();
                try
                {
                    sibling.Width = 120;
                }
                finally
                {
                    Control.EndResponsiveResolve();
                }
                Assert.Equal(1, PendingHostLayout.CountersForTest.DroppedResolving);
                Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);
                break;
            }
            default:
            {
                host.OnPass = () => sibling.Width = 120;
                Control.LayoutHost(host);
                host.OnPass = null;
                Assert.Equal(0, scope.PendingCount);
                Assert.Equal(passes + 1, host.LayoutCount);
                passes = host.LayoutCount;
                break;
            }
        }

        Assert.Equal(0, scope.PendingCount);
        scope.Flush();
        Assert.Equal(passes, host.LayoutCount);
        Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);
    }

    [Fact]
    public void Width_zero_clears_the_explicit_size()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        host.ClientBounds = new Rectangle(0, 0, 400, 600);
        var child = new Panel { Width = 200, Height = 30 };
        host.Add(child);
        host.PerformLayout();
        Assert.Equal(200, child.Width);

        child.Width = 0;

        Assert.False(child.HasExplicitWidth);
        scope.Flush();
        Assert.Equal(400, child.Width);
    }

    [Fact]
    public void A_window_sizing_itself_records_nothing()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var (_, sibling) = HostWithSibling();
        PositiveControl(scope, sibling);
        window.ArrangeForHostTest(960, 640);

        window.Width = 800;
        window.Height = 500;

        Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);

        var child = new CountingHost(window);
        window.Add(child);
        child.IsVisualNode = false;
        child.Width = 300;

        Assert.True(scope.IsPending(window));
        Assert.False(scope.IsPending(child));
    }

    private sealed class WidthViewModel : INotifyPropertyChanged
    {
        private int _w = 100;

        public int W
        {
            get => _w;
            set
            {
                _w = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public static TheoryData<string> NewlyLaidOutSites => ["sidebar-expanded-width", "draml-bind", "rich-tooltip-density"];

    [Theory]
    [MemberData(nameof(NewlyLaidOutSites))]
    public void Sites_that_laid_out_nothing_now_cost_one_pass(string site)
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        try
        {
            Action change;
            switch (site)
            {
                case "sidebar-expanded-width":
                {
                    var sidebar = new Sidebar();
                    sidebar.AddSection("Main").AddItem(IconKind.House, "Home");
                    host.Add(sidebar);
                    Assert.False(sidebar.IsCollapsed);
                    change = () => sidebar.ExpandedWidth = sidebar.ExpandedWidth + 40;
                    break;
                }
                case "draml-bind":
                {
                    var vm = new WidthViewModel { W = 240 };
                    var view = DramlView.Parse(
                        """<View><Stack><Panel Width="{Bind W}" /><Label Text="x" /></Stack></View>""",
                        vm
                    );
                    host.Add(view.Root);
                    change = () => vm.W = 300;
                    break;
                }
                default:
                {
                    var tip = RichTooltip.Attach(new Button(), "Move", "V");
                    var root = Assert.IsType<StackPanel>(tip.Content);
                    host.Add(root);
                    int before = ThemeManager.Current.SpacingSm;
                    ThemeManager.SetDensity(Density.Compact);
                    Assert.NotEqual(before, ThemeManager.Current.SpacingSm); // precondition: the root's width changes
                    change = tip.OnThemeChanged;
                    break;
                }
            }

            host.PerformLayout();
            PendingHostLayout.ResetCountersForTest();
            scope.Flush();
            int passes = host.LayoutCount;

            change();

            Assert.True(PendingHostLayout.CountersForTest.Recorded >= 1);
            Assert.Equal(passes, host.LayoutCount);
            scope.Flush();
            Assert.Equal(passes + 1, host.LayoutCount);
            Assert.Equal(0, scope.PendingCount);
        }
        finally
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        }
    }

    [Fact]
    public void Size_assignments_allocate_nothing()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new CountingHost();
        var children = new Panel[4];
        for (int i = 0; i < children.Length; i++)
        {
            children[i] = new Panel();
            host.Add(children[i]);
        }

        // Warm-up cycle: the set's list, the flush buffer and the JIT.
        children[0].Width = 11;
        children[0].Height = 11;
        scope.Flush();
        children[0].Width = 12;
        scope.Flush();

        children[0].Width = 13;
        Assert.True(scope.IsPending(host));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            var child = children[i & 3];
            child.Width = 20 + (i & 7);
            child.Height = 20 + (i & 7);
        }
        for (int i = 0; i < 1_000; i++)
        {
            children[i & 3].Width = 40 + ((i >> 2) & 1);
            scope.Flush();
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }
}
