namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary><see cref="Control.BindTokens"/>: a size read from the tokens follows a live theme change, in the window's one pass.</summary>
[Collection("ThemeManager")]
public sealed class BindTokensTests : IDisposable
{
    public BindTokensTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    [Fact]
    public void It_applies_at_once_and_then_once_for_each_change()
    {
        var window = new CountingWindow();
        var panel = new Panel();
        window.Add(panel);
        var applied = new List<ThemeTokens>();

        panel.BindTokens(applied.Add);
        Assert.Equal([ThemeManager.Current], applied);

        var before = ThemeManager.Current;
        ThemeManager.SetDensity(Density.Spacious);
        window.OnThemeChanged();
        Assert.Equal([before, ThemeManager.Current], applied);
        Assert.NotEqual(before.SpacingLg, ThemeManager.Current.SpacingLg);
    }

    [Fact]
    public void On_a_change_it_applies_after_everything_under_the_control()
    {
        var log = new List<string>();
        var window = new CountingWindow();
        window.Add(Nested(log));
        log.Clear();

        ThemeManager.SetDensity(Density.Spacious);
        window.OnThemeChanged();

        Assert.Equal(["outer", "inner", "leaf", "leaf applied", "inner applied", "outer applied"], log);
    }

    [Fact]
    public void Attached_after_a_change_it_applies_after_everything_under_the_control()
    {
        var log = new List<string>();
        var window = new CountingWindow();
        var host = new Panel();
        window.Add(host);
        window.ArrangeForHostTest(400, 300);
        var cached = Nested(log);
        host.Add(cached);
        host.Detach(cached);
        ThemeManager.SetDensity(Density.Spacious);
        window.OnThemeChanged();
        log.Clear();

        host.Add(cached);

        Assert.Equal(["outer", "inner", "leaf", "leaf applied", "inner applied", "outer applied"], log);
    }

    [Fact]
    public void However_many_controls_bind_a_change_lays_the_window_out_once()
    {
        var window = new CountingWindow();
        window.SimulateHandleCreatedForTest();
        var column = new Panel { Layout = new StackLayout(Orientation.Vertical) };
        window.Add(column);
        for (int i = 0; i < 50; i++)
        {
            var row = new Panel();
            column.Add(row);
            row.BindTokens(t => row.Padding = new Padding(t.SpacingLg));
            row.BindTokens(t => row.Margin = Margin.Zero with { Top = t.SpacingSm });
        }

        int before = window.Layouts;
        ThemeManager.SetDensity(Density.Spacious);
        window.OnThemeChanged();

        Assert.Equal(before + 1, window.Layouts);
        Assert.All(column.Children, row => Assert.Equal(new Padding(ThemeManager.Current.SpacingLg), row.Padding));
    }

    [Fact]
    public void A_control_with_a_window_handle_of_its_own_is_refused()
    {
        Assert.Throws<NotSupportedException>(() => new Window().BindTokens(_ => { }));
        Assert.Throws<NotSupportedException>(() => new WindowDialog().BindTokens(_ => { }));
        Assert.Throws<NotSupportedException>(() => new Popover().BindTokens(_ => { }));
        Assert.Throws<NotSupportedException>(() => NotificationBanner.NewForTest().BindTokens(_ => { }));
    }

    [Fact]
    public void A_popover_opened_after_a_change_is_measured_at_the_new_density()
    {
        ThemeManager.SetDensity(Density.Compact);
        var closed = ListPopover();
        var compact = closed.MeasurePopupContentForTest();

        ThemeManager.SetDensity(Density.Spacious);

        var spacious = ListPopover().MeasurePopupContentForTest();
        Assert.NotEqual(compact, spacious);
        Assert.Equal(spacious, closed.MeasurePopupContentForTest());
    }

    private static Popover ListPopover()
    {
        var rows = new StackPanel { Gap = StackGap.Lg };
        rows.Add(new Panel { Width = 80, Height = 20 });
        rows.Add(new Panel { Width = 80, Height = 20 });
        var content = new Panel { Layout = new DockLayout() };
        content.BindTokens(t => content.Padding = new Padding(t.SpacingLg));
        content.Add(rows);
        return new Popover { Content = content };
    }

    // outer > inner > leaf, each logging when it takes a theme change up and when its binding runs.
    private static Logged Nested(List<string> log)
    {
        var leaf = new Logged("leaf", log);
        var inner = new Logged("inner", log);
        var outer = new Logged("outer", log);
        inner.Add(leaf);
        outer.Add(inner);
        return outer;
    }

    private sealed class Logged : Panel
    {
        private readonly string _name;
        private readonly List<string> _log;

        public Logged(string name, List<string> log)
        {
            _name = name;
            _log = log;
            BindTokens(_ => log.Add(name + " applied"));
        }

        protected internal override void OnThemeChanged()
        {
            base.OnThemeChanged();
            _log.Add(_name);
        }
    }

    private sealed class CountingWindow : Window
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }
}
