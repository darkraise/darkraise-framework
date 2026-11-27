namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class ThemeChangeLayoutTests : IDisposable
{
    public ThemeChangeLayoutTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    [Fact]
    public void A_theme_change_lays_the_window_out_once_however_many_panels_rebuild()
    {
        var window = new CountingWindow { Width = 800, Height = 600 };
        window.SimulateHandleCreatedForTest();
        var column = new StackPanel();
        window.Add(column);
        for (int i = 0; i < 50; i++)
            column.Add(new StackPanel());

        int before = window.Layouts;
        window.OnThemeChanged();

        Assert.Equal(before + 1, window.Layouts);
    }

    [Fact]
    public void A_batch_lays_a_non_window_host_out_once_after_it_ends()
    {
        // A handle-less, parentless Panel is a non-visual host: its children's requests stop at it.
        var host = new CountingHost();
        var panels = Enumerable.Range(0, 5).Select(_ => new StackPanel()).ToArray();
        foreach (var panel in panels)
            host.Add(panel);

        int before = host.Layouts;
        Control.BatchHostLayouts(() =>
        {
            foreach (var panel in panels)
                panel.OnThemeChanged();
            Assert.Equal(before, host.Layouts);
        });

        Assert.Equal(before + 1, host.Layouts);
    }

    private sealed class CountingHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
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
