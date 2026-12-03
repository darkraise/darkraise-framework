namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class WholeWindowInvalidationTests
{
    public WholeWindowInvalidationTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class TranslatingPanel : Panel
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(1f, 1f, 5f, 0f);
    }

    private sealed class WholeWindowPanel : Panel
    {
        protected override bool InvalidatesWholeWindow => true;
    }

    private static (Window Window, ContainerControl Panel, Label Label) LabelIn(ContainerControl? container = null)
    {
        var window = WindowTreeFixture.Create();
        var panel = container ?? new Panel();
        window.Add(panel);
        var label = new Label { Text = "label" };
        panel.Add(label);
        (panel.X, panel.Y, panel.Width, panel.Height) = (10, 10, 400, 300);
        (label.X, label.Y, label.Width, label.Height) = (100, 50, 80, 20);
        window.TakePendingInvalidation();
        return (window, panel, label);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("width")]
    [InlineData("visible without layout")]
    [InlineData("visible")]
    [InlineData("insert")]
    [InlineData("remove")]
    [InlineData("detach")]
    public void A2_paths_that_move_or_reveal_pixels_mark_the_whole_window(string path)
    {
        var (window, panel, label) = LabelIn();

        switch (path)
        {
            case "x":
                label.X = 120;
                break;
            case "width":
                label.Width = 90;
                break;
            case "visible without layout":
                label.SetVisibleWithoutLayout(false);
                break;
            case "visible":
                label.Visible = false;
                break;
            case "insert":
                panel.Insert(0, new Label());
                break;
            case "remove":
                panel.Remove(label);
                break;
            default:
                panel.Detach(label);
                break;
        }

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Theory]
    [InlineData("transition")]
    [InlineData("toast")]
    [InlineData("child transform")]
    [InlineData("opt-out")]
    [InlineData("child of opt-out")]
    public void A2_effect_space_and_the_opt_out_mark_the_whole_window(string row)
    {
        ContainerControl container = row switch
        {
            "transition" => new Transition(),
            "toast" => (Toast)Activator.CreateInstance(typeof(Toast), nonPublic: true)!,
            "child transform" => new TranslatingPanel(),
            _ => new WholeWindowPanel(),
        };
        var (window, panel, label) = LabelIn(container);
        Control target = row == "opt-out" ? panel : label;

        target.Invalidate();

        Assert.True(window.PendingWholeWindowForTest);
        Assert.Null(window.PendingDirtyForTest);
        Assert.True(target.LastInvalidationForHostTest?.WholeWindow);
    }

    [Theory]
    [InlineData("layout")]
    [InlineData("theme")]
    [InlineData("zoom")]
    public void A6_layout_theme_and_zoom_mark_the_whole_window_without_a_handle(string path)
    {
        var window = WindowTreeFixture.Create();
        window.TakePendingInvalidation();

        switch (path)
        {
            case "layout":
                window.PerformLayout();
                break;
            case "theme":
                window.OnThemeChanged();
                break;
            default:
                window.RequestZoom(1.25f);
                break;
        }

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void A2_a_scroll_dirties_the_viewport_it_moves()
    {
        var window = WindowTreeFixture.Create();
        var viewer = new ScrollViewer();
        window.Add(viewer);
        for (int i = 0; i < 10; i++)
            viewer.Add(new Label { Width = 200, Height = 40 });
        (viewer.X, viewer.Y, viewer.Width, viewer.Height) = (100, 100, 200, 100);
        viewer.PerformLayout();
        window.TakePendingInvalidation();

        viewer.ScrollTo(60);

        Assert.Equal(new Rectangle(68, 68, 264, 164), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void A2_a_code_popup_repaints_whole_until_a_paint_has_erased_it()
    {
        var window = WindowTreeFixture.Create();
        var code = new CodeDisplay { Language = Controls.CodeHighlighting.CodeLanguage.CSharp };
        window.Add(code);
        (code.X, code.Y, code.Width, code.Height) = (100, 100, 400, 60);
        code.Code = "class C\n{\n    void M() { }\n    void N() { }\n}";
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        window.TakePendingInvalidation();

        code.ShowGoToSymbol();
        Assert.True(code.DebugSymbolPickerActive);
        Assert.True(window.TakePendingInvalidation().WholeWindow);
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);

        code.HandleKey(0x1B, ctrl: false, shift: false);
        code.TickFrameForTest(1000f);
        window.TakePendingInvalidation();
        code.Invalidate();
        Assert.True(window.TakePendingInvalidation().WholeWindow, "the picker the last paint drew is erased whole");

        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        code.Invalidate();
        Assert.False(window.TakePendingInvalidation().WholeWindow);
    }

    [Fact]
    public void A3_a_partial_paint_on_a_popups_overflow_is_not_culled()
    {
        var window = WindowTreeFixture.Create();
        var below = new Panel { BackgroundColor = new Color(10, 20, 30) };
        window.Add(below);
        var code = new CodeDisplay { Language = Controls.CodeHighlighting.CodeLanguage.CSharp };
        window.Add(code);
        (below.X, below.Y, below.Width, below.Height) = (100, 220, 400, 200);
        (code.X, code.Y, code.Width, code.Height) = (100, 100, 400, 60);
        code.Code = "class C\n{\n" + string.Concat(Enumerable.Range(0, 10).Select(i => $"    void M{i}() {{ }}\n")) + "}";
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        // 240 lies past the editor's box plus 32 px (100 + 60 + 32 = 192).
        var dirty = new Rectangle(150, 240, 50, 20);
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, dirty);
        int hidden = VisualTreeRenderer.CulledNodeCountForTest;

        code.ShowGoToSymbol();
        Assert.True(code.DebugSymbolPickerActive);
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, dirty);

        Assert.True(
            VisualTreeRenderer.CulledNodeCountForTest == hidden - 1,
            "the editor whose picker overflows the dirty rectangle is not culled"
        );
    }

    [Fact]
    public void A_capture_after_a_popup_closes_keeps_the_whole_window_repaint()
    {
        var window = WindowTreeFixture.Create();
        window.MarkShownForTest();
        var code = new CodeDisplay { Language = Controls.CodeHighlighting.CodeLanguage.CSharp };
        window.Add(code);
        (code.X, code.Y, code.Width, code.Height) = (100, 100, 400, 60);
        code.Code = "class C\n{\n    void M() { }\n    void N() { }\n}";
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        code.ShowGoToSymbol();
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        code.HandleKey(0x1B, ctrl: false, shift: false);
        code.TickFrameForTest(1000f);

        using (var renderer = new OffscreenRenderer(800, 600))
            renderer.Render(window);

        Assert.True(code.PaintsBeyondOverscan, "the picker the last on-screen paint drew is still to be erased whole");
    }
}
