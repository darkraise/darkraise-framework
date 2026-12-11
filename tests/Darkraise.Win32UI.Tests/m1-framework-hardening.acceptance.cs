namespace Darkraise.Win32UI.Tests;

using System.Reflection;
using System.Text.RegularExpressions;
using Darkraise.Git.Execution;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Git;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Tests.Git;
using Darkraise.Win32UI.Theming;

// Acceptance tests of the M1 framework hardening spec (Win32UI rows), written from its Acceptance section. Expected
// values are literal: a box-model node with no shadow or focus ring has 32 logical pixels of overscan on every side,
// and window coordinates add up X and Y along the parent chain.

public sealed class M1ProcessLauncherAcceptanceTests
{
    [Fact(DisplayName = "A3: two default pipe names differ and each ends in a 32-digit hex GUID")]
    public void a3_default_pipe_names_differ_and_end_in_a_guid()
    {
        var names = Enumerable.Range(0, 8).Select(_ => WindowsProcessLauncher.DefaultPipeName()).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        foreach (var name in names)
            Assert.Matches(@"-[0-9a-f]{32}$", name);
    }
}

[Collection("GitThreadPool")]
public sealed class M1GitThreadPoolAcceptanceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-m1-qa", Guid.NewGuid().ToString("N"));
    private readonly List<WaitingStream> _streams = [];

    public void Dispose()
    {
        foreach (var stream in _streams)
            stream.Release();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact(DisplayName = "A9: WindowsGitThreadPoolTests.A2 disposes every process even when one wait throws")]
    public async Task a9_the_thread_pool_test_cleanup_disposes_every_process_when_a_wait_throws()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, ".gitconfig"), string.Empty);
        var git =
            await GitExecutable.ResolveAsync()
            ?? throw new InvalidOperationException("git 2.43.1+ is required to run these tests.");
        var runner = new GitRunner(git, new GitRunnerOptions { Isolation = new GitIsolation(home) });

        using var cancellation = new CancellationTokenSource();
        var processes = new List<GitProcess>
        {
            Start(runner, TimeSpan.FromMilliseconds(300), cancellation.Token),
            Start(runner, null, cancellation.Token),
            Start(runner, null, cancellation.Token),
        };
        await Assert.ThrowsAsync<TimeoutException>(() => processes[0].Completion.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.All(processes, process => Assert.True(process.StandardOutput.CanRead));

        var cleanup =
            typeof(WindowsGitThreadPoolTests).GetMethod("StopAllAsync", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("WindowsGitThreadPoolTests has no cleanup helper to drive.");
        try
        {
            await (Task)cleanup.Invoke(null, [cancellation, processes, new List<Task<int>>()])!;
        }
        catch (Exception)
        {
            // The failure the wait raised may be reported once the loop is over; only the disposals are asserted.
        }

        Assert.All(processes, process => Assert.False(process.StandardOutput.CanRead, "a process was left undisposed"));
    }

    private GitProcess Start(GitRunner runner, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        var stream = new WaitingStream();
        _streams.Add(stream);
        return runner.Start(
            new GitInvocation(_root, ["hash-object", "--stdin"]) { StandardInputStream = stream, Timeout = timeout },
            cancellationToken
        );
    }

    private sealed class WaitingStream : Stream
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _released.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _released.Task.Wait();
            return 0;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

[Collection("ThemeManager")]
public sealed class M1ModalForwardingAcceptanceTests : IDisposable
{
    public M1ModalForwardingAcceptanceTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    public void Dispose() => ThemeManager.Initialize();

    private static readonly Func<IntPtr, bool> Live = _ => true;
    private static readonly Func<IntPtr, bool> Dead = _ => false;

    private static Func<Window, bool> EnabledAre(params Window[] enabled) => window => enabled.Contains(window);

    [Fact(DisplayName = "A17: the forward goes to the enabled end of the blocking chain")]
    public void a17_the_target_is_the_enabled_end_of_the_chain()
    {
        var owner = new Window();
        var lower = new WindowDialog();
        var upper = new WindowDialog();
        owner.BlockingDialog = lower;
        lower.BlockingDialog = upper;

        Assert.Same(lower, ModalForwarding.Target(owner, false, EnabledAre(lower), Live));
        Assert.Same(upper, ModalForwarding.Target(owner, false, EnabledAre(upper), Live));
        Assert.Same(upper, ModalForwarding.Target(lower, false, EnabledAre(upper), Live));
    }

    [Fact(DisplayName = "A17: a window whose activation arrives minimized forwards nothing until it is restored")]
    public void a17_a_minimized_window_forwards_nothing_and_a_restored_one_does()
    {
        var owner = new Window();
        var dialog = new WindowDialog();
        owner.BlockingDialog = dialog;

        Assert.Null(ModalForwarding.Target(owner, true, EnabledAre(dialog), Live));
        Assert.Same(dialog, ModalForwarding.Target(owner, false, EnabledAre(dialog), Live));
    }

    [Fact(DisplayName = "A17: at delivery a forward is dropped when a handle is dead or the window is no longer blocked")]
    public void a17_a_dead_target_or_a_window_no_longer_blocked_is_dropped()
    {
        var owner = new Window();
        var dialog = new WindowDialog();
        owner.BlockingDialog = dialog;
        Assert.Same(dialog, ModalForwarding.Target(owner, false, EnabledAre(dialog), Live));

        Assert.Null(ModalForwarding.Target(owner, false, EnabledAre(dialog), Dead));

        Assert.Null(ModalForwarding.Target(owner, false, EnabledAre(dialog, owner), Live));

        owner.BlockingDialog = null;
        Assert.Null(ModalForwarding.Target(owner, false, EnabledAre(dialog), Live));
    }

    [Fact(DisplayName = "A18: activating a window that no dialog disables never forwards activation")]
    public void a18_an_enabled_window_never_forwards()
    {
        var plain = new Window();
        var dialog = new WindowDialog();

        Assert.Null(ModalForwarding.Target(plain, false, EnabledAre(plain, dialog), Live));
        Assert.Null(ModalForwarding.Target(plain, false, EnabledAre(dialog), Live));

        // A dialog link left behind on a window that was re-enabled: the window is enabled, so nothing is forwarded.
        var reenabled = new Window { BlockingDialog = dialog };
        Assert.Null(ModalForwarding.Target(reenabled, false, EnabledAre(reenabled, dialog), Live));
    }
}

/// <summary>A box-model leaf whose fill and shadow are plain properties, each invalidating its box style.</summary>
internal sealed class M1StyleProbe : Control
{
    private Color _fill = Color.White;
    private BoxShadow? _shadow;

    public M1StyleProbe() => UsesBoxModel = true;

    public Color Fill
    {
        get => _fill;
        set
        {
            _fill = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    public BoxShadow? Shadow
    {
        get => _shadow;
        set
        {
            _shadow = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new() { Background = _fill, Shadows = _shadow is { } shadow ? new[] { shadow } : ReadOnlyMemory<BoxShadow>.Empty };
}

[Collection("ThemeManager")]
public sealed class M1PartialRepaintAcceptanceTests : IDisposable
{
    private static readonly BoxShadow DropShadow = new(0, 12, 24, 8, Color.Black);

    public M1PartialRepaintAcceptanceTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    public void Dispose() => ThemeManager.Initialize();

    private static (Window Window, M1StyleProbe Probe) ProbeInPanel(bool shown)
    {
        var window = WindowTreeFixture.Create();
        if (shown)
            window.MarkShownForTest();
        var panel = new Panel();
        window.Add(panel);
        var probe = new M1StyleProbe();
        panel.Add(probe);
        (panel.X, panel.Y, panel.Width, panel.Height) = (10, 10, 400, 300);
        (probe.X, probe.Y, probe.Width, probe.Height) = (100, 50, 80, 20);
        window.TakePendingInvalidation();
        return (window, probe);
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

    // ---------------------------------------------------------------- A14

    [Fact(DisplayName = "A14: a first property change made before the style was ever built invalidates and applies the style")]
    public void a14_the_first_box_style_change_invalidates_and_applies_the_new_style()
    {
        var (window, probe) = ProbeInPanel(shown: false);
        var built = typeof(Control).GetField("_boxStyleInitialized", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(built);
        Assert.False((bool)built.GetValue(probe)!, "the style was built before the first property change");

        probe.Fill = new Color(250, 1, 2);

        Assert.Equal(new Color(250, 1, 2), probe.CurrentBoxStyle.Background);
        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
        Assert.NotNull(probe.LastInvalidationForHostTest);
    }

    // ---------------------------------------------------------------- A15

    [Fact(DisplayName = "A15: offscreen renders of a shown tree leave the paint record as the on-screen paint left it")]
    public void a15_offscreen_renders_of_a_shown_tree_keep_the_box_and_overscan()
    {
        var (window, probe) = ProbeInPanel(shown: true);
        VisualTreeRenderer.Render(window, new RecordingDrawingContext(), 800, 600);
        var box = probe.LastPaintedBox;
        var overscan = probe.LastPaintedOverscan;
        Assert.Equal((Rectangle?)new Rectangle(100, 50, 80, 20), box);

        probe.SetPositionOnly(140, 90);
        probe.Shadow = DropShadow;

        using (var renderer = new OffscreenRenderer(800, 600))
            renderer.Render(window);
        Assert.Equal(box, probe.LastPaintedBox);
        Assert.Equal(overscan, probe.LastPaintedOverscan);

        Assert.NotNull(ControlRasterizer.Render(probe.Parent!, 400));
        Assert.Equal(box, probe.LastPaintedBox);
        Assert.Equal(overscan, probe.LastPaintedOverscan);

        // The control: the on-screen paint is what moves the record.
        VisualTreeRenderer.Render(window, new RecordingDrawingContext(), 800, 600);
        Assert.Equal((Rectangle?)new Rectangle(140, 90, 80, 20), probe.LastPaintedBox);
        Assert.NotEqual(overscan, probe.LastPaintedOverscan);
    }

    [Fact(DisplayName = "A15: a popover bitmap of a shown popover leaves its content's paint record alone")]
    public void a15_a_popover_bitmap_keeps_the_paint_record()
    {
        var popover = new Popover();
        var content = new Panel();
        var inner = new M1StyleProbe();
        content.Add(inner);
        popover.Content = content;
        popover.OpenForRenderTest(200, 120);
        popover.MarkShownForTest();
        (inner.X, inner.Y, inner.Width, inner.Height) = (10, 10, 60, 20);
        VisualTreeRenderer.Render(content, new RecordingDrawingContext(), content.Width, content.Height);
        var box = inner.LastPaintedBox;
        var overscan = inner.LastPaintedOverscan;
        Assert.NotNull(box);
        inner.SetPositionOnly(30, 40);
        inner.Shadow = DropShadow;

        Assert.NotNull(popover.RenderToBitmap(out _, out _));

        Assert.Equal(box, inner.LastPaintedBox);
        Assert.Equal(overscan, inner.LastPaintedOverscan);
    }

    [Fact(DisplayName = "A15: an offscreen render of a shown tree leaves a code display's popup-painted flag alone")]
    public void a15_an_offscreen_render_keeps_the_code_display_popup_flag()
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
        Assert.True(code.PaintsBeyondOverscan, "the last on-screen paint drew the picker");

        using (var renderer = new OffscreenRenderer(800, 600))
            renderer.Render(window);
        Assert.True(code.PaintsBeyondOverscan, "an offscreen render erased what the last on-screen paint drew");

        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        Assert.False(code.PaintsBeyondOverscan, "the next on-screen paint should record that the picker is gone");
    }

    [Fact(DisplayName = "A15: an offscreen render of a shown tree leaves an image view's hit-test cache alone")]
    public void a15_an_offscreen_render_keeps_the_image_view_hit_test_cache()
    {
        var window = WindowTreeFixture.Create();
        window.MarkShownForTest();
        using var view = new ImageView();
        window.Add(view);
        (view.X, view.Y, view.Width, view.Height) = (0, 0, 400, 300);
        view.SetImage(new byte[100 * 75 * 4], 100, 75);
        D2DOffscreenHarness.Render(512, ctx => VisualTreeRenderer.Render(window, ctx, 800, 600));
        Assert.True(view.TryViewToImage(300f, 200f, out var onScreenX, out var onScreenY));
        Assert.Equal(75f, onScreenX, 3);
        Assert.Equal(50f, onScreenY, 3);

        view.Width = 200;
        view.Height = 150;
        using (var renderer = new OffscreenRenderer(100, 75))
            renderer.Render(view);

        Assert.True(view.TryViewToImage(300f, 200f, out var afterX, out var afterY));
        Assert.Equal(75f, afterX, 3);
        Assert.Equal(50f, afterY, 3);
    }

    [Fact(DisplayName = "A15: the shown predicate is false for a tree whose window has no handle")]
    public void a15_the_shown_predicate_needs_a_shown_or_visible_window()
    {
        var noHandle = WindowTreeFixture.Create();
        var panel = new Panel();
        noHandle.Add(panel);
        var detachedPanel = new Panel();
        var shown = WindowTreeFixture.Create();
        shown.MarkShownForTest();
        var shownPanel = new Panel();
        shown.Add(shownPanel);

        Assert.False(OffscreenRenderScope.IsShownTree(noHandle));
        Assert.False(OffscreenRenderScope.IsShownTree(panel));
        Assert.False(OffscreenRenderScope.IsShownTree(detachedPanel));
        Assert.True(OffscreenRenderScope.IsShownTree(shown));
        Assert.True(OffscreenRenderScope.IsShownTree(shownPanel));
    }

    // ---------------------------------------------------------------- A25

    [Fact(DisplayName = "A25: a detached tree painted offscreen or through RenderForHostTest still fills its paint-time state")]
    public void a25_a_detached_tree_still_fills_its_paint_record()
    {
        var panel = new Panel
        {
            Width = 200,
            Height = 100,
            IsVisualNode = true,
        };
        var probe = new M1StyleProbe();
        panel.Add(probe);
        (probe.X, probe.Y, probe.Width, probe.Height) = (20, 10, 80, 20);

        using (var renderer = new OffscreenRenderer(200, 100))
            renderer.Render(panel);
        Assert.Equal((Rectangle?)new Rectangle(20, 10, 80, 20), probe.LastPaintedBox);
        Assert.Equal(PartialRepaint.OverscanOf(probe.CurrentBoxStyle), probe.LastPaintedOverscan);

        probe.SetPositionOnly(40, 30);
        panel.RenderForHostTest(new RecordingDrawingContext(), 200, 100);
        Assert.Equal((Rectangle?)new Rectangle(40, 30, 80, 20), probe.LastPaintedBox);

        probe.SetPositionOnly(60, 20);
        Assert.NotNull(ControlRasterizer.Render(panel, 200));
        Assert.Equal((Rectangle?)new Rectangle(60, 20, 80, 20), probe.LastPaintedBox);
    }

    [Fact(DisplayName = "A25: a detached image view rendered offscreen fills its hit-test cache")]
    public void a25_a_detached_image_view_fills_its_hit_test_cache()
    {
        using var view = new ImageView { Width = 400, Height = 300 };
        view.SetImage(new byte[100 * 75 * 4], 100, 75);

        using (var renderer = new OffscreenRenderer(400, 300))
            renderer.Render(view);

        Assert.True(view.TryViewToImage(200f, 150f, out var x, out var y));
        Assert.Equal(50f, x, 3);
        Assert.Equal(37.5f, y, 3);
    }

    // ---------------------------------------------------------------- A16

    [Fact(
        DisplayName = "A16: a wheel scroll ticked by the frame scheduler, then a grandchild's invalidation, dirties the viewport"
    )]
    public void a16_a_wheel_tick_then_a_grandchild_invalidation_dirties_the_whole_viewport()
    {
        using var clock = new SmoothScrollerClock();
        var window = WindowTreeFixture.Create(withScheduler: true);
        var viewer = new ScrollViewer();
        window.Add(viewer);
        var content = new Panel { Width = 200, Height = 1000 };
        viewer.Add(content);
        var grandchild = new Label { Text = "row" };
        content.Add(grandchild);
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
        Assert.False(window.PendingWholeWindowForTest);
        Assert.True(
            Covers(window.PendingDirtyForTest, new Rectangle(100, 100, 200, 100)),
            $"pending {window.PendingDirtyForTest} does not cover the viewport (100, 100, 200, 100)"
        );
    }

    private static readonly Regex CallSite = new(@"(?<!void\s)\bSetPositionOnly\(");

    private static readonly string[] AllowedCallerFiles = ["Control.cs", "ScrollViewer", "Carousel", "CascadeOverlay"];

    private static IEnumerable<string> CallerFiles(IEnumerable<(string Name, string Text)> files) =>
        files.Where(file => CallSite.IsMatch(file.Text)).Select(file => file.Name);

    private static bool IsAllowed(string fileName) =>
        AllowedCallerFiles.Any(prefix => fileName.StartsWith(prefix, StringComparison.Ordinal));

    [Fact(DisplayName = "A16: every SetPositionOnly caller is on the allowlist of controls that clip their children")]
    public void a16_every_silent_mover_is_on_the_allowlist_and_clips_its_children()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && dir.GetFiles("Darkraise Framework.slnx").Length == 0)
            dir = dir.Parent;
        Assert.NotNull(dir);
        var source = Path.Combine(dir.FullName, "src", "Darkraise.Win32UI");
        var files = Directory
            .EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path)))
            .ToList();

        var callers = CallerFiles(files).Distinct().ToList();

        Assert.Contains(callers, name => name.StartsWith("ScrollViewer", StringComparison.Ordinal));
        Assert.DoesNotContain(callers, name => !IsAllowed(name));
        Assert.True(new ScrollViewer().CurrentBoxStyle.ClipChildren);
        Assert.True(new Carousel().CurrentBoxStyle.ClipChildren);
        Assert.True(new CascadeOverlay(new CascadeSelect()).CurrentBoxStyle.ClipChildren);
    }

    [Fact(DisplayName = "A16: a SetPositionOnly caller outside the allowlist is reported")]
    public void a16_the_scan_reports_a_caller_outside_the_allowlist()
    {
        var files = new[]
        {
            ("Control.cs", "internal void SetPositionOnly(int x, int y) { }"),
            ("Carousel.cs", "child.SetPositionOnly(1, 2);"),
            ("Sneaky.cs", "child.SetPositionOnly(1, 2);"),
        };

        var offenders = CallerFiles(files).Where(name => !IsAllowed(name)).ToList();

        Assert.Equal(["Sneaky.cs"], offenders);
    }

    // ---------------------------------------------------------------- A19

    [Fact(
        DisplayName = "A19: after Items changes and one Invalidate, a focus-visible menu bar's dirty rectangle and style follow the ring"
    )]
    public void a19_the_menu_bar_ring_follows_its_item_count_after_one_invalidate()
    {
        var window = WindowTreeFixture.Create();
        var menu = new Menu();
        window.Add(menu);
        menu.Items.Add(new MenuItem { Text = "File" });
        (menu.X, menu.Y, menu.Width, menu.Height) = (20, 20, 300, 28);
        menu.IsFocusVisible = true;
        Assert.Null(menu.CurrentBoxStyle.FocusRing);
        window.TakePendingInvalidation();

        menu.Items.Clear();
        menu.Invalidate();

        var emptyRing = menu.CurrentBoxStyle.FocusRing;
        Assert.NotNull(emptyRing);
        var outset = (int)Math.Ceiling(emptyRing.Value.Width + emptyRing.Value.Offset);
        var reach = new Rectangle(20 - outset, 20 - outset, 300 + 2 * outset, 28 + 2 * outset);
        Assert.True(Covers(window.PendingDirtyForTest, reach), $"pending {window.PendingDirtyForTest} does not cover {reach}");

        window.TakePendingInvalidation();
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Invalidate();

        Assert.Null(menu.CurrentBoxStyle.FocusRing);
        Assert.True(Covers(window.PendingDirtyForTest, reach), $"pending {window.PendingDirtyForTest} does not cover {reach}");
    }
}
