using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// Acceptance tests for the Automator v1.0 design (docs/dforge/specs/2026-11-18-automator-v1.0-design.md) that reach the
/// framework: focus rings (A7, A9), scrolling to a focused control (A12), the dispatcher (A24), segment tooltips (A29),
/// the file browser's drive probes (A35), element release (A36) and the design docs (A8, A11).
/// </summary>
[Collection("ThemeManager")]
public class AutomatorV10QaFocusRingAcceptance
{
    public AutomatorV10QaFocusRingAcceptance() => ThemeManager.Initialize();

    static List<RecordingDrawingContext.RecordedRect> Render(Control control)
    {
        var host = new Panel();
        host.Add(control);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 240, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 240, 60);
        return ctx.Rects;
    }

    static List<RecordingDrawingContext.RecordedRect> RingOps(Control control)
    {
        control.IsFocusVisible = false;
        var plain = Render(control);
        control.IsFocusVisible = true;
        var focused = Render(control);
        control.IsFocusVisible = false;
        return
        [
            .. focused.Where(op =>
                !plain.Any(old =>
                    old.Op == op.Op
                    && old.X == op.X
                    && old.Y == op.Y
                    && old.W == op.W
                    && old.H == op.H
                    && old.Color.Equals(op.Color)
                )
            ),
        ];
    }

    static double Contrast(Color a, Color b) =>
        ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(a), ColorHelper.GetLuminance(b));

    [Theory(DisplayName = "A7: CheckBox and RadioButton focus rings surround the indicator only")]
    [InlineData("check", ControlSize.Sm)]
    [InlineData("check", ControlSize.Md)]
    [InlineData("check", ControlSize.Lg)]
    [InlineData("radio", ControlSize.Sm)]
    [InlineData("radio", ControlSize.Md)]
    [InlineData("radio", ControlSize.Lg)]
    public void A7_rings_stay_on_the_indicator(string kind, ControlSize size)
    {
        Control control =
            kind == "check"
                ? new CheckBox { Text = "Ignore case this label is long enough to be told apart", Size = size }
                : new RadioButton { Text = "Ignore case this label is long enough to be told apart", Size = size };
        var indicator = kind == "check" ? ((CheckBox)control).IndicatorSize : ((RadioButton)control).IndicatorSize;
        var gap = kind == "check" ? ((CheckBox)control).IndicatorGap : ((RadioButton)control).IndicatorGap;

        var ring = RingOps(control);

        Assert.NotEmpty(ring);
        foreach (var op in ring)
        {
            Assert.True(op.W <= indicator + 8, $"{op.Op} is {op.W} px wide for a {indicator} px indicator");
            Assert.True(
                op.X + op.W <= indicator + gap,
                $"{op.Op} reaches {op.X + op.W}, into the label that starts at {indicator + gap}"
            );
            Assert.True(op.H <= indicator + 8, $"{op.Op} is {op.H} px tall for a {indicator} px indicator");
        }
    }

    [Theory(
        DisplayName = "A9: the focus ring is at least 3:1 against a Primary Button fill, a checked CheckBox and a selected RadioButton"
    )]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void A9_ring_meets_three_to_one_against_primary_fills(AppTheme mode)
    {
        ThemeManager.Initialize(mode);
        var cases = new (string Name, Control Control, Func<List<RecordingDrawingContext.RecordedRect>, Color> Fill)[]
        {
            (
                "Primary Button",
                new Button { Text = "Save", Variant = ButtonVariant.Primary },
                rects => rects.OrderByDescending(r => r.W * r.H).First().Color
            ),
            (
                "checked CheckBox",
                new CheckBox { Text = "Ignore case", IsChecked = true },
                rects =>
                    rects
                        .Last(r =>
                            r.Op.StartsWith("Fill", StringComparison.Ordinal)
                            && Math.Abs(r.W - new CheckBox().IndicatorSize) < 0.5f
                        )
                        .Color
            ),
            (
                "selected RadioButton",
                new RadioButton { Text = "Ignore case", IsSelected = true },
                rects =>
                    rects
                        .Last(r =>
                            r.Op.StartsWith("Fill", StringComparison.Ordinal)
                            && Math.Abs(r.W - new RadioButton().IndicatorSize) < 0.5f
                        )
                        .Color
            ),
        };
        foreach (var (name, control, fillOf) in cases)
        {
            control.IsFocusVisible = false;
            var fill = fillOf(Render(control));
            var ring = RingOps(control)
                .Where(op => op.Color.A == 255 && op.Op.StartsWith("Draw", StringComparison.Ordinal))
                .ToList();

            Assert.NotEmpty(ring);
            var best = ring.Max(op => Contrast(op.Color, fill));
            Assert.True(best >= 3.0, $"{mode} {name}: the ring is {best:F2}:1 against its fill");
        }
    }

    [Theory(DisplayName = "A9: a checked invalid CheckBox's stroke is at least 3:1 against its fill")]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void A9_invalid_checked_stroke_meets_three_to_one(AppTheme mode)
    {
        ThemeManager.Initialize(mode);
        var valid = new CheckBox { Text = "Ignore case", IsChecked = true };
        var fill = Render(valid)
            .Last(r => r.Op.StartsWith("Fill", StringComparison.Ordinal) && Math.Abs(r.W - valid.IndicatorSize) < 0.5f)
            .Color;
        var invalid = new CheckBox
        {
            Text = "Ignore case",
            IsChecked = true,
            HasError = true,
        };
        var plain = Render(valid);

        var stroke = Render(invalid)
            .Where(op => op.Op.StartsWith("Draw", StringComparison.Ordinal) && op.Color.A == 255 && !plain.Contains(op))
            .ToList();

        Assert.NotEmpty(stroke);
        Assert.True(
            stroke.Max(op => Contrast(op.Color, fill)) >= 3.0,
            $"{mode}: the invalid stroke is {stroke.Max(op => Contrast(op.Color, fill)):F2}:1 against the fill"
        );
    }

    static string DesignDoc(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "docs", "win32ui", "design", name);
            if (File.Exists(path))
                return File.ReadAllText(path);
        }
        throw new FileNotFoundException(name);
    }

    [Fact(DisplayName = "A8: selection.md describes the focus ring over a checked indicator and on a Primary fill")]
    public void A8_selection_md_describes_the_ring_on_fills()
    {
        var text = DesignDoc("selection.md");

        var at = text.IndexOf("Focus ring over a checked indicator", StringComparison.Ordinal);
        Assert.True(at >= 0, "selection.md has no paragraph on the focus ring over a checked indicator");
        var paragraph = text[at..].Split("\n\n")[0];
        Assert.Contains("Primary", paragraph);
        Assert.Contains("RadioButton", paragraph);
        Assert.Contains("Button", paragraph);
        Assert.Contains("3:1", paragraph);
    }

    [Fact(DisplayName = "A11: navigation.md states where focus lands after a tab chord")]
    public void A11_navigation_md_states_where_focus_lands()
    {
        var text = DesignDoc("navigation.md");

        var at = text.IndexOf("After a tab chord", StringComparison.Ordinal);
        Assert.True(at >= 0, "navigation.md has no statement on focus after a tab chord");
        var paragraph = text[at..].Split("\n\n")[0];
        Assert.Contains("Ctrl+Tab", paragraph);
        Assert.Contains("focus", paragraph);
        Assert.Contains("tab strip", paragraph);
    }
}

[Collection("ThemeManager")]
public class AutomatorV10QaScrollAcceptance
{
    public AutomatorV10QaScrollAcceptance() => ThemeManager.Initialize();

    [Fact(DisplayName = "A12: a ScrollViewer brings a focused control into view horizontally as well as vertically")]
    public void A12_focus_scrolls_both_axes()
    {
        const int cell = 100;
        var rows = new Panel { Layout = new StackLayout(Orientation.Vertical, 0) };
        Button? target = null;
        for (var row = 0; row < 8; row++)
        {
            var line = new Panel { Layout = new StackLayout(Orientation.Horizontal, 0) };
            for (var col = 0; col < 8; col++)
            {
                var button = new Button
                {
                    Text = $"{row},{col}",
                    Width = cell,
                    Height = 40,
                };
                if (row == 6 && col == 6)
                    target = button;
                line.Add(button);
            }
            rows.Add(line);
        }
        var viewer = new ScrollViewer
        {
            Width = 300,
            Height = 200,
            Overflow = ScrollOverflow.Both,
        };
        viewer.Add(rows);
        var window = new Window { IsVisualNode = true };
        window.Add(viewer);
        ContainerControl.PropagateVisualMode(window);
        viewer.Measure(new Size(300, 200));
        viewer.ArrangeOverride(new Rectangle(0, 0, 300, 200));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        Assert.Equal((0, 0), (viewer.ScrollX, viewer.ScrollY));

        router.SetFocus(target, focusVisible: true);

        Assert.True(viewer.ScrollX > 0, "the viewer did not scroll sideways to the focused control");
        Assert.True(viewer.ScrollY > 0, "the viewer did not scroll down to the focused control");
        Assert.True(viewer.ScrollX + 300 >= 7 * cell, "the focused control is not fully in view horizontally");
    }
}

[Collection("MessageLoop")]
public class AutomatorV10QaMessageLoopAcceptance
{
    [Fact(
        DisplayName = "A24: MessageLoop.Initialize treats a live HWND owned by another thread as dead and creates a new dispatcher"
    )]
    public void A24_initialize_replaces_a_dispatcher_owned_by_another_thread()
    {
        MessageLoop.ResetForTest();
        var ready = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        IntPtr first = IntPtr.Zero;
        var owner = new Thread(() =>
        {
            MessageLoop.Initialize();
            first = MessageLoop.DispatcherHwnd;
            ready.Set();
            release.Wait(TimeSpan.FromSeconds(30));
        });
        owner.Start();
        try
        {
            Assert.True(ready.Wait(TimeSpan.FromSeconds(10)));
            Assert.NotEqual(IntPtr.Zero, first);
            Assert.True(NativeMethods.IsWindow(first), "the first dispatcher window is not live");

            MessageLoop.Initialize();

            Assert.NotEqual(first, MessageLoop.DispatcherHwnd);
            Assert.True(MessageLoop.CheckAccess());
            Assert.Equal(
                NativeMethods.GetCurrentThreadId(),
                NativeMethods.GetWindowThreadProcessId(MessageLoop.DispatcherHwnd, out _)
            );
        }
        finally
        {
            release.Set();
            owner.Join(TimeSpan.FromSeconds(10));
            MessageLoop.ResetForTest();
        }
    }
}

[Collection("ThemeManager")]
public class AutomatorV10QaControlsAcceptance
{
    public AutomatorV10QaControlsAcceptance() => ThemeManager.Initialize();

    [Fact(DisplayName = "A29: a SegmentedControl segment's tooltip opens on pointer hover")]
    public void A29_hovering_a_segment_points_the_tooltip_at_it()
    {
        var control = new SegmentedControl { Width = 300, Height = 32 };
        control.AddItem("System", tooltip: "Follow Windows");
        control.AddItem("Light", tooltip: "Always light");
        control.AddItem("Dark", tooltip: "Always dark");
        control.ArrangeOverride(new Rectangle(0, 0, 300, 32));

        control.OnMouseMove(150, 16);

        var tip = control.TooltipForTest;
        Assert.NotNull(tip);
        Assert.Same(control, tip!.Target);
        Assert.Equal("Always light", tip.Text);

        control.OnMouseMove(250, 16);
        Assert.Equal("Always dark", control.TooltipForTest!.Text);

        control.OnMouseLeave();
        Assert.Null(control.TooltipForTest!.Target);
    }

    sealed class QaDrives(IReadOnlyList<string> names) : IDriveProbe
    {
        readonly List<int> _threads = [];

        public IReadOnlyList<string> Names() => names;

        public DriveFacts? Probe(string name)
        {
            lock (_threads)
                _threads.Add(Environment.CurrentManagedThreadId);
            return new DriveFacts(true, "OS", 1, 1);
        }

        public int Probed
        {
            get
            {
                lock (_threads)
                    return _threads.Count;
            }
        }

        public int CallsOn(int thread)
        {
            lock (_threads)
                return _threads.Count(id => id == thread);
        }
    }

    [Theory(DisplayName = "A35: FileBrowserView's This PC listing and Folder-mode fallback never probe a drive on the UI thread")]
    [InlineData(false)]
    [InlineData(true)]
    public void A35_drive_probes_run_off_the_ui_thread(bool folderMode)
    {
        var mode = folderMode ? FileBrowserMode.Folder : FileBrowserMode.Open;
        var probe = new QaDrives([@"C:\", @"D:\"]);
        var posted = new System.Collections.Concurrent.BlockingCollection<Action>();

        var view = FileBrowserView.CreateForTest(probe, posted.Add, mode);
        for (var i = 0; i < 2 && posted.TryTake(out var action, TimeSpan.FromSeconds(5)); i++)
            action();

        Assert.NotNull(view);
        Assert.Equal(0, probe.CallsOn(Environment.CurrentManagedThreadId));
        Assert.True(probe.Probed > 0, "no drive was probed at all");
    }

    sealed class QaBackend : IElementBackend
    {
        long _next = 1000;

        public HashSet<long> Released { get; } = [];

        static ElementInfo Make(ElementHandle handle) =>
            new(handle, "Button", "n" + handle.Id, "0/1", AutoRect.FromXYWH(0, 0, 10, 10), 0);

        ElementHandle Fresh(long generation) => new(Interlocked.Increment(ref _next), generation);

        public ElementInfo? At(AutoPoint point, ElementHandle handle) => Make(handle);

        public IReadOnlyList<ElementInfo> ChildrenOf(ElementHandle handle) => [Make(Fresh(handle.Generation))];

        public IReadOnlyList<ElementInfo>? BranchTo(ElementHandle handle) => [Make(Fresh(handle.Generation)), Make(handle)];

        public ElementInfo? Describe(ElementHandle handle) => Make(handle);

        public IReadOnlyList<ElementInfo> FindAll(nint window, ElementFindQuery query, int limit) =>
            [Make(Fresh(1)), Make(Fresh(1))];

        public void Release(long id) => Released.Add(id);

        public void ReleaseAll() { }
    }

    [Fact(
        DisplayName = "A36: elements from LookupAt are released when the next LookupAt replaces them, and a released handle answers stale"
    )]
    public async Task A36_lookup_at_releases_the_previous_element()
    {
        var backend = new QaBackend();
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));

        var first = (await session.LookupAtAsync(new AutoPoint(1, 1))).Element!;
        var second = (await session.LookupAtAsync(new AutoPoint(2, 2))).Element!;

        Assert.Contains(first.Handle.Id, backend.Released);
        Assert.DoesNotContain(second.Handle.Id, backend.Released);
        Assert.Null(await session.DescribeAsync(first.Handle));
        Assert.Null(await session.ChildrenOfAsync(first.Handle));
        Assert.NotNull(await session.DescribeAsync(second.Handle));
    }

    [Fact(DisplayName = "A36: elements from FindAll are released when the next FindAll replaces them")]
    public async Task A36_find_all_releases_the_previous_elements()
    {
        var backend = new QaBackend();
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var query = new ElementFindQuery("button", null, false, null);

        var first = (await session.FindAllAsync(1, query, 10))!;
        var second = (await session.FindAllAsync(1, query, 10))!;

        Assert.All(first, element => Assert.Contains(element.Handle.Id, backend.Released));
        Assert.All(second, element => Assert.DoesNotContain(element.Handle.Id, backend.Released));
        Assert.Null(await session.DescribeAsync(first[0].Handle));
    }

    [Fact(DisplayName = "A36: releasing a BranchTo result also releases what was expanded under it")]
    public async Task A36_branch_to_release_takes_its_expansions()
    {
        var backend = new QaBackend();
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var anchor = (await session.LookupAtAsync(new AutoPoint(1, 1))).Element!;

        var branch = (await session.BranchToAsync(anchor.Handle))!;
        var ancestor = branch.First(element => element.Handle.Id != anchor.Handle.Id);
        var children = (await session.ChildrenOfAsync(ancestor.Handle))!;
        Assert.NotEmpty(children);

        var again = (await session.BranchToAsync(anchor.Handle))!;

        Assert.Contains(ancestor.Handle.Id, backend.Released);
        Assert.All(children, child => Assert.Contains(child.Handle.Id, backend.Released));
        Assert.Null(await session.ChildrenOfAsync(ancestor.Handle));
        Assert.Null(await session.DescribeAsync(children[0].Handle));
        Assert.DoesNotContain(anchor.Handle.Id, backend.Released);
        Assert.NotEmpty(again);
    }
}
