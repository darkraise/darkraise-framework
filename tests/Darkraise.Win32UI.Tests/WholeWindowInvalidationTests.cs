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

    private static Rectangle BoxInWindow(Control control)
    {
        var (x, y) = (0, 0);
        for (Control? c = control; c is not null and not Window; c = c.Parent)
            (x, y) = (x + c.X, y + c.Y);
        return new Rectangle(x, y, control.Width, control.Height);
    }

    private static bool Covers(Rectangle? dirty, Rectangle box) =>
        dirty is { } d
        && box.X >= d.X
        && box.Y >= d.Y
        && box.X + box.Width <= d.X + d.Width
        && box.Y + box.Height <= d.Y + d.Height;

    [Fact]
    public void A_wheel_scroll_then_a_grandchild_invalidation_dirties_the_whole_viewport()
    {
        using var clock = new SmoothScrollerClock();
        var window = WindowTreeFixture.Create(withScheduler: true);
        var viewer = new ScrollViewer();
        window.Add(viewer);
        var panel = new Panel { Width = 200, Height = 1000 };
        viewer.Add(panel);
        var grandchild = new Label { Text = "row" };
        panel.Add(grandchild);
        (viewer.X, viewer.Y, viewer.Width, viewer.Height) = (100, 100, 200, 100);
        viewer.PerformLayout();
        (grandchild.X, grandchild.Y, grandchild.Width, grandchild.Height) = (20, 140, 40, 10);
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        window.TakePendingInvalidation();

        viewer.SimulateWheel(-1);
        clock.Advance(16);
        window.FrameScheduler!.Step(16f);
        grandchild.Invalidate();

        Assert.True(viewer.ScrollY > 0, $"the wheel moved nothing (offset {viewer.ScrollY})");
        var viewport = BoxInWindow(viewer);
        Assert.False(window.PendingWholeWindowForTest);
        Assert.True(
            Covers(window.PendingDirtyForTest, viewport),
            $"pending {window.PendingDirtyForTest} does not cover the viewport {viewport}"
        );
    }

    private static readonly Dictionary<string, Func<Control>> SilentMovers = new()
    {
        ["ScrollViewer"] = () => new ScrollViewer(),
        ["Carousel"] = () => new Carousel(),
        ["CascadeOverlay"] = () => new CascadeOverlay(new CascadeSelect()),
    };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && dir.GetFiles("Darkraise Framework.slnx").Length == 0)
            dir = dir.Parent;

        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void Every_silent_mover_is_on_the_guard_list()
    {
        var source = Path.Combine(RepoRoot(), "src", "Darkraise.Win32UI");
        var callSite = new System.Text.RegularExpressions.Regex(@"(?<!void )\bSetPositionOnly\(");
        var typeDeclaration = new System.Text.RegularExpressions.Regex(
            @"^(\s*)(?:(?:public|internal|private|protected|file|sealed|static|abstract|partial)\s+)*(?:class|struct|record)\s+(\w+)"
        );

        var found = new Dictionary<string, string>();
        foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                continue;
            string[] lines = File.ReadAllLines(file);
            // CSharpier closes a type body on its own line at the declaration's indent, so that line ends its span.
            var types = new List<(string Name, int Start, int End)>();
            for (int i = 0; i < lines.Length; i++)
            {
                var declaration = typeDeclaration.Match(lines[i]);
                if (!declaration.Success)
                    continue;
                string close = declaration.Groups[1].Value + "}";
                int end = lines[i].TrimEnd().EndsWith(';') ? i : Array.FindIndex(lines, i + 1, line => line == close);
                types.Add((declaration.Groups[2].Value, i, end < 0 ? lines.Length - 1 : end));
            }
            for (int i = 0; i < lines.Length; i++)
            {
                if (!callSite.IsMatch(lines[i]))
                    continue;
                var owner = types.Where(type => type.Start <= i && i <= type.End).MaxBy(type => type.Start);
                found[owner.Name ?? $"<no type at line {i + 1}>"] = Path.GetFileName(file);
            }
        }

        var unlisted = found.Where(kv => !SilentMovers.ContainsKey(kv.Key)).Select(kv => $"{kv.Key} ({kv.Value})").ToList();
        Assert.True(unlisted.Count == 0, $"new silent movers, not on the guard list: {string.Join(", ", unlisted)}");
        Assert.Equal(SilentMovers.Keys.Order(), found.Keys.Order());
        foreach (var (name, create) in SilentMovers)
            Assert.True(create().CurrentBoxStyle.ClipChildren, $"{name} does not clip the children it moves");
    }

    [Theory]
    [InlineData("Carousel")]
    [InlineData("CascadeOverlay")]
    public void A_silent_mover_tick_dirties_its_whole_box(string mover)
    {
        var window = WindowTreeFixture.Create(withScheduler: true);
        Control control;
        Action start;
        if (mover == "Carousel")
        {
            var carousel = new Carousel();
            window.Add(carousel);
            carousel.Add(new Panel());
            carousel.Add(new Panel());
            (carousel.X, carousel.Y, carousel.Width, carousel.Height) = (100, 100, 300, 200);
            control = carousel;
            start = carousel.Next;
        }
        else
        {
            var select = new CascadeSelect();
            var branch = new CascadeNode("United States");
            branch.Children.Add(new CascadeNode("New York"));
            select.Roots.Add(branch);
            var overlay = new CascadeOverlay(select);
            window.Add(overlay);
            (overlay.X, overlay.Y, overlay.Width, overlay.Height) = (100, 100, 220, 240);
            overlay.SyncToSelection();
            control = overlay;
            start = () => overlay.SimulateRowActivatedForTest(0, chevronZone: true);
        }
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);

        start();
        window.TakePendingInvalidation();
        window.FrameScheduler!.Step(16f);

        var box = BoxInWindow(control);
        Assert.False(window.PendingWholeWindowForTest, $"{mover}: a tick repainted the whole window");
        Assert.True(
            Covers(window.PendingDirtyForTest, box),
            $"{mover}: pending {window.PendingDirtyForTest} does not cover {box}"
        );
    }
}
