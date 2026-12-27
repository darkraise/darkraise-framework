namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>The framework controls that read a size once: changed live they look like new ones, and what a caller set stays.</summary>
[Collection("ThemeManager")]
public sealed class BindTokensControlsTests : IDisposable
{
    private static readonly string Code = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"int line{i} = {i};"));

    public BindTokensControlsTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    [Fact]
    public void Banner_follows() =>
        LiveDensity.AssertFollows(() =>
            new Banner
            {
                Text = "The branch is 3 commits behind origin/main.",
                Icon = IconKind.Info,
                Action = new Button { Text = "Pull" },
                Arrangement = Banner.BannerArrangement.Spread,
                Dismissible = true,
            }
        );

    [Fact]
    public void Chart_follows() => LiveDensity.AssertFollows(() => ChartRenderTests.GroupedBars());

    [Fact]
    public void CodeDisplay_follows() => LiveDensity.AssertFollows(() => new CodeDisplay { Code = Code });

    [Fact]
    public void EmptyState_follows() =>
        LiveDensity.AssertFollows(() =>
            new EmptyState
            {
                Icon = IconKind.Search,
                Text = "No commits match",
                Hint = "Try another word",
                ActionText = "Clear",
            }
        );

    [Fact]
    public void FormGrid_follows() =>
        LiveDensity.AssertFollows(() =>
        {
            var grid = new FormGrid();
            grid.AddRow("Name", new TextBox());
            grid.AddRow("Remote", new TextBox());
            grid.AddSpan(new CheckBox { Text = "Track it" });
            return grid;
        });

    [Fact]
    public void MergePanes_follow() =>
        LiveDensity.AssertFollows(() =>
            new MergePanes { Palette = () => MergeViewTests.Colors, Document = MergeResolutionTests.Sample() }
        );

    [Fact]
    public void StatusLine_follows() =>
        LiveDensity.AssertFollows(() => StatusLine.Create(IconKind.Info, ThemeColor.Warning, "2 of 3 conflicts resolved"));

    [Fact]
    public void A_padding_the_caller_set_stays()
    {
        var banner = new Banner { Padding = new Padding(3) };
        var chart = new Chart { Padding = new Padding(3) };

        ChangeLive(Density.Spacious, banner, chart);

        Assert.Equal(new Padding(3), banner.Padding);
        Assert.Equal(new Padding(3), chart.Padding);
    }

    [Fact]
    public void A_layout_the_caller_gave_a_FormGrid_stays() => AssertKeepsItsLayout(new FormGrid());

    [Fact]
    public void A_layout_the_caller_gave_an_EmptyState_stays() => AssertKeepsItsLayout(new EmptyState());

    [Fact]
    public void A_font_size_the_caller_set_stays_even_one_that_equals_the_default()
    {
        var own = new CodeDisplay { FontSize = 17f };
        var equal = new CodeDisplay { FontSize = ThemeManager.Current.FontSizeBody };
        float before = ThemeManager.Current.FontSizeBody;

        ChangeLive(Density.Spacious, own, equal);

        Assert.NotEqual(before, ThemeManager.Current.FontSizeBody);
        Assert.Equal(17f, own.FontSize);
        Assert.Equal(before, equal.FontSize);
    }

    [Fact]
    public void Zoomed_code_keeps_its_size_until_the_zoom_is_reset_and_then_follows_again()
    {
        var code = new CodeDisplay();
        code.ZoomIn();
        float zoomed = code.FontSize;

        ChangeLive(Density.Spacious, code);
        Assert.Equal(zoomed, code.FontSize);

        code.ResetZoom();
        Assert.Equal(ThemeManager.Current.FontSizeBody, code.FontSize);

        ChangeLive(Density.Compact, code);
        Assert.Equal(ThemeManager.Current.FontSizeBody, code.FontSize);
    }

    private static void AssertKeepsItsLayout(Control control)
    {
        var own = new StackLayout(Orientation.Vertical, 40);
        control.Layout = own;

        ChangeLive(Density.Spacious, control);

        Assert.Same(own, control.Layout);
    }

    private static void ChangeLive(Density density, params Control[] controls)
    {
        ThemeManager.SetDensity(density);
        foreach (var control in controls)
            ContainerControl.RefreshThemeTree(control);
    }
}
