namespace Darkraise.Win32UI.Tests.SizeLayout;

using System.Reflection;
using System.Runtime.ExceptionServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Acceptance tests for the control size layout epic, written from the spec's acceptance statements (A1 to A21).
// Every test that records a request installs the pending host layout test scheduler, so nothing is posted and no
// test creates a window: every Window here is never shown.

internal sealed class AcceptanceHost : Panel
{
    // A non-visual host that arranges its children against fixed client bounds and counts its passes. Its override
    // does not call the base PerformLayout, so a direct call on it clears nothing.
    public AcceptanceHost(Window? owner = null)
    {
        IsVisualNode = false;
        OwnerWindow = owner ?? new Window();
    }

    public Rectangle ClientBounds { get; set; } = new(0, 0, 400, 600);

    public int Passes { get; private set; }

    public Action? DuringPass { get; set; }

    public override void PerformLayout()
    {
        Passes++;
        DuringPass?.Invoke();
        Layout?.Arrange(Children, ClientBounds, Padding);
    }
}

internal sealed class AcceptanceBaseHost : ContainerControl
{
    // A non-visual host that keeps the base ContainerControl.PerformLayout (and counts the calls that reach it).
    public AcceptanceBaseHost(Window? owner = null)
    {
        IsVisualNode = false;
        OwnerWindow = owner ?? new Window();
    }

    public int Passes { get; private set; }

    public override void PerformLayout()
    {
        Passes++;
        base.PerformLayout();
    }
}

internal sealed class AcceptanceAsker : Panel
{
    public void Ask() => RequestHostLayout();
}

internal sealed class AcceptanceProbe : Control
{
    public AcceptanceProbe() => Focusable = true;
}

internal sealed class AcceptanceRow
{
    public string Name { get; set; } = "";
}

internal sealed class AcceptanceFrames : IDisposable
{
    private readonly Window _window;
    private FrameTimings? _last;

    public AcceptanceFrames(Window window)
    {
        _window = window;
        _window.FrameTimed += Observe;
    }

    private void Observe(FrameTimings timings) => _last = timings;

    /// <summary>Times one frame as it is, with no flush before it.</summary>
    public FrameTimings TakeRaw()
    {
        _last = null;
        _window.TimeFrameForTest(false);
        return _last ?? throw new InvalidOperationException("TimeFrameForTest raised no FrameTimed.");
    }

    /// <summary>The flushes a painted frame sees (the window's paint entry, then the posted flush), then the frame.</summary>
    public FrameTimings TakeWithFlushes()
    {
        _window.FlushPendingLayoutBeforePaint();
        PendingHostLayout.Flush();
        return TakeRaw();
    }

    public void Dispose() => _window.FrameTimed -= Observe;
}

[Collection("ThemeManager")]
public sealed class ControlSizeLayoutAcceptanceTests
{
    public ControlSizeLayoutAcceptanceTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private const string LongText =
        "A label long enough to wrap onto several lines when its width is narrowed, so its height grows at the flush.";

    /// <summary>A plain changed assignment on an attached sibling: proves the scheduler records, so a zero is not vacuous.</summary>
    private static void AssertSchedulerRecords(PendingHostLayout.TestScope scope)
    {
        var host = new AcceptanceHost();
        var sibling = new Panel();
        host.Add(sibling);
        PendingHostLayout.ResetCountersForTest();
        sibling.Width = 31;
        Assert.Equal(1, PendingHostLayout.CountersForTest.Recorded);
        Assert.True(scope.IsPending(host));
        scope.Flush();
        PendingHostLayout.ResetCountersForTest();
    }

    private static (AcceptanceHost Host, Label Label, Panel Sibling) WrappedLabelStack(int labelWidth)
    {
        var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
        var label = new Label
        {
            Text = LongText,
            Wrap = true,
            Width = labelWidth,
        };
        var sibling = new Panel { Height = 20 };
        host.Add(label);
        host.Add(sibling);
        host.PerformLayout();
        return (host, label, sibling);
    }

    [Fact(DisplayName = "A1: a narrower wrapped label moves its sibling at the flush, not before")]
    public void a1_narrower_wrapped_label_moves_sibling_at_flush()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var (host, label, sibling) = WrappedLabelStack(300);
        // The oracle: the same stack built at the narrower width from the start.
        var (_, oracleLabel, oracleSibling) = WrappedLabelStack(100);
        int wideHeight = label.Height;
        int narrowHeight = oracleLabel.Height;
        int siblingYBefore = sibling.Y;
        Assert.True(narrowHeight > wideHeight, $"the narrow label must wrap onto more lines ({narrowHeight} vs {wideHeight})");
        Assert.Equal(oracleSibling.Y - siblingYBefore, narrowHeight - wideHeight);
        int passesBefore = host.Passes;

        label.Width = 100;

        Assert.Equal(passesBefore, host.Passes); // zero layouts before the flush
        Assert.Equal(wideHeight, label.Height);
        scope.Flush();

        Assert.Equal(passesBefore + 1, host.Passes);
        Assert.Equal(narrowHeight, label.Height);
        Assert.Equal(siblingYBefore + (narrowHeight - wideHeight), sibling.Y);
    }

    [Fact(DisplayName = "A2: Width and Height on several controls of one host cost one pass at the flush")]
    public void a2_many_assignments_one_pass()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
        var children = new List<Panel>();
        for (int i = 0; i < 6; i++)
        {
            var child = new Panel { Width = 50 + i, Height = 10 + i };
            children.Add(child);
            host.Add(child);
        }
        host.PerformLayout();
        int before = host.Passes;
        PendingHostLayout.ResetCountersForTest();

        for (int i = 0; i < children.Count; i++)
        {
            children[i].Width = 100 + i;
            children[i].Height = 30 + i;
        }

        Assert.Equal(before, host.Passes);
        scope.Flush();
        Assert.Equal(before + 1, host.Passes);
        Assert.Equal(1, PendingHostLayout.CountersForTest.Flushed);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact(DisplayName = "A3: an assignment then RequestHostLayout() is one pass and the flush runs none")]
    public void a3_request_host_layout_absorbs()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
        var asker = new AcceptanceAsker();
        host.Add(asker);
        host.PerformLayout();
        int before = host.Passes;
        PendingHostLayout.ResetCountersForTest();

        asker.Width = 77;
        asker.Ask();

        Assert.Equal(before + 1, host.Passes);
        Assert.Equal(0, scope.PendingCount);
        scope.Flush();
        Assert.Equal(before + 1, host.Passes);
        Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);
    }

    [Fact(DisplayName = "A3: an assignment then a base PerformLayout of the host is one pass and the flush runs none")]
    public void a3_base_perform_layout_absorbs()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceBaseHost { Layout = new StackLayout(Orientation.Vertical) };
        var child = new Panel();
        host.Add(child);
        host.PerformLayout();
        scope.Flush();
        int before = host.Passes;
        PendingHostLayout.ResetCountersForTest();

        child.Width = 77;
        Assert.True(scope.IsPending(host));
        host.PerformLayout();

        Assert.Equal(before + 1, host.Passes);
        Assert.Equal(0, scope.PendingCount);
        scope.Flush();
        Assert.Equal(before + 1, host.Passes);
        Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);
    }

    [Fact(DisplayName = "A3: an assignment then ArrangeForHostTest of the window is absorbed and the flush runs none")]
    public void a3_arrange_for_host_test_absorbs()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        int WithAssignment()
        {
            var window = new Window();
            var child = new Panel();
            window.Add(child);
            window.ArrangeForHostTest(800, 600);
            using var frames = new AcceptanceFrames(window);
            _ = frames.TakeRaw();
            child.Width = 77;
            Assert.True(scope.IsPending(window));
            PendingHostLayout.ResetCountersForTest();
            window.ArrangeForHostTest(800, 600);
            Assert.False(scope.IsPending(window));
            scope.Flush();
            Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);
            return frames.TakeWithFlushes().LayoutPasses;
        }

        int Plain()
        {
            var window = new Window();
            window.Add(new Panel());
            window.ArrangeForHostTest(800, 600);
            using var frames = new AcceptanceFrames(window);
            _ = frames.TakeRaw();
            window.ArrangeForHostTest(800, 600);
            return frames.TakeWithFlushes().LayoutPasses;
        }

        Assert.Equal(Plain(), WithAssignment());
        Assert.True(Plain() >= 1);
    }

    [Fact(DisplayName = "A3: an assignment then a direct PerformLayout on a host that skips base is flushed as one further pass")]
    public void a3_direct_perform_layout_on_override_is_flushed()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
        var child = new Panel();
        host.Add(child);
        host.PerformLayout();
        int before = host.Passes;
        PendingHostLayout.ResetCountersForTest();

        child.Width = 77;
        host.PerformLayout();

        Assert.Equal(before + 1, host.Passes);
        Assert.True(scope.IsPending(host));
        scope.Flush();
        Assert.Equal(before + 2, host.Passes);
        Assert.Equal(1, PendingHostLayout.CountersForTest.Flushed);
        Assert.Equal(0, scope.PendingCount);
    }

    public static TheoryData<string> DroppedCases =>
        ["same-value", "detached", "unattached-parent", "resolving-responsive", "during-host-pass"];

    [Theory(DisplayName = "A4: requests that must not lay out")]
    [MemberData(nameof(DroppedCases))]
    public void a4_no_extra_pass(string kind)
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        AssertSchedulerRecords(scope);
        var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
        var child = new Panel { Width = 50 };
        var asker = new AcceptanceAsker();
        host.Add(child);
        host.Add(asker);
        host.PerformLayout();
        int before = host.Passes;
        PendingHostLayout.ResetCountersForTest();

        switch (kind)
        {
            case "same-value":
                child.Width = 50;
                var same = PendingHostLayout.CountersForTest;
                Assert.Equal(0, same.Recorded);
                break;
            case "detached":
                new Panel().Width = 9;
                var detached = PendingHostLayout.CountersForTest;
                Assert.Equal(0, detached.Recorded);
                Assert.Equal(1, detached.DroppedNoHost);
                break;
            case "unattached-parent":
                var parent = new Panel { IsVisualNode = false };
                var orphan = new Panel();
                parent.Add(orphan);
                orphan.Width = 9;
                var unattached = PendingHostLayout.CountersForTest;
                Assert.Equal(0, unattached.Recorded);
                Assert.Equal(1, unattached.DroppedNoHost);
                break;
            case "resolving-responsive":
                Control.BeginResponsiveResolve();
                try
                {
                    child.Width = 61;
                }
                finally
                {
                    Control.EndResponsiveResolve();
                }
                var resolving = PendingHostLayout.CountersForTest;
                Assert.Equal(0, resolving.Recorded);
                Assert.Equal(1, resolving.DroppedResolving);
                Assert.Equal(61, child.Width); // the value still lands
                break;
            default:
                host.DuringPass = () => child.Width = 62;
                asker.Ask(); // a layout pass of the host, which assigns during the pass
                host.DuringPass = null;
                Assert.Equal(before + 1, host.Passes);
                Assert.Equal(62, child.Width);
                break;
        }

        Assert.Equal(0, scope.PendingCount);
        scope.Flush();
        Assert.Equal(kind == "during-host-pass" ? before + 1 : before, host.Passes);
        Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);
    }

    [Fact(DisplayName = "A5: Width = 0 clears the explicit width and the flush gives the stretched width")]
    public void a5_zero_clears_explicit_width()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
        var child = new Panel { Width = 120, Height = 30 };
        host.Add(child);
        host.PerformLayout();
        Assert.True(child.HasExplicitWidth);
        Assert.Equal(120, child.Width);

        child.Width = 0;

        Assert.False(child.HasExplicitWidth);
        Assert.True(child.HasExplicitHeight);
        scope.Flush();
        Assert.False(child.HasExplicitWidth);
        Assert.Equal(400, child.Width); // a vertical stack stretches to the host's 400 pixels
    }

    [Fact(DisplayName = "A6: a top-level window sizing itself records nothing")]
    public void a6_window_records_nothing()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        AssertSchedulerRecords(scope);
        var window = new Window();
        window.Add(new Panel());
        window.ArrangeForHostTest(800, 600);
        PendingHostLayout.ResetCountersForTest();

        window.Width = 700;
        window.Height = 500;

        Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);
        Assert.Equal(0, scope.PendingCount);
        Assert.False(scope.IsPending(window));
    }

    [Fact(DisplayName = "A6: a child that is not a visual node records its parent host, not itself")]
    public void a6_non_visual_child_records_parent()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceHost();
        var child = new Panel { IsVisualNode = false };
        host.Add(child);
        PendingHostLayout.ResetCountersForTest();

        child.Width = 33;

        Assert.Equal(1, scope.PendingCount);
        Assert.True(scope.IsPending(host));
        Assert.False(scope.IsPending(child));
    }

    public static TheoryData<string> PaintedHosts => ["grid", "tree", "code-find-bar"];

    [Theory(DisplayName = "A7: painting and hit-testing hosts records no request and runs no host layout pass")]
    [MemberData(nameof(PaintedHosts))]
    public void a7_painting_requests_nothing(string kind)
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var sibling = new Panel();
        window.Add(sibling);
        Action paint;
        Action<int> hitTest;
        Func<bool> hostedControlsPaint; // liveness: the painted surface really holds hosted controls
        switch (kind)
        {
            case "grid":
            {
                var cell = new DataGridColumn { Header = "P", Width = 120 }.WithCellControl(_ => new AcceptanceProbe());
                var header = new DataGridColumn
                {
                    Header = "Sel",
                    Width = 120,
                    HeaderAlignment = DataGridColumnAlignment.Center,
                }.WithHeaderControl(new CheckBox());
                var grid = new DataGrid();
                grid.Columns.Add(cell);
                grid.Columns.Add(header);
                grid.ItemsSource = new List<object>
                {
                    new AcceptanceRow { Name = "a" },
                    new AcceptanceRow { Name = "b" },
                };
                window.Add(grid);
                window.ArrangeForHostTest(960, 640);
                paint = () => grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, 298, 198));
                hostedControlsPaint = () =>
                {
                    var recording = new RecordingDrawingContext();
                    grid.PaintContentForTest(recording, new Rectangle(1, 1, 298, 198));
                    return recording.Clips.Count >= 2; // a cell slot and a header slot
                };
                hitTest = i =>
                {
                    grid.RouteMouseMoveForTest(20 + i % 200, grid.HeaderHeight + grid.RowHeight / 2);
                    grid.RouteMouseMoveForTest(180, grid.HeaderHeight / 2);
                    _ = HitTestEngine.HitTest(window, 20 + i % 200, grid.HeaderHeight / 2);
                };
                break;
            }
            case "tree":
            {
                var tree = new TreeView();
                for (int i = 0; i < 3; i++)
                    tree.Nodes.Add(new TreeNode { Text = $"n{i}", HostedContent = new AcceptanceProbe() });
                tree.RefreshNodes();
                window.Add(tree);
                window.ArrangeForHostTest(960, 640);
                paint = () => VisualTreeRenderer.Render(tree, new RecordingDrawingContext(), tree.Width, tree.Height);
                hostedControlsPaint = () =>
                {
                    var recording = new RecordingDrawingContext();
                    VisualTreeRenderer.Render(tree, recording, tree.Width, tree.Height);
                    return recording.Clips.Count >= 3;
                };
                hitTest = i =>
                {
                    int y = (i % 3) * tree.ItemHeight + tree.ItemHeight / 2;
                    tree.OnMouseMove(150, y);
                    _ = HitTestEngine.HitTest(window, 150, y);
                };
                break;
            }
            default:
            {
                var code = new CodeDisplay { Code = "abc\ndef" };
                window.Add(code);
                window.ArrangeForHostTest(960, 640);
                code.ShowFindBar();
                code.TickFrameForTest(10_000f);
                paint = () => VisualTreeRenderer.Render(code, new RecordingDrawingContext(), code.Width, code.Height);
                hostedControlsPaint = () => code.FindBarRectForTest.Width > 0;
                hitTest = i =>
                {
                    var bar = code.FindBarRectForTest;
                    code.RouteMouseMoveForTest(bar.X + 4 + i % 40, bar.Y + bar.Height / 2);
                    _ = HitTestEngine.HitTest(window, bar.X + 4 + i % 40, bar.Y + bar.Height / 2);
                };
                break;
            }
        }

        AssertSchedulerRecords(scope); // the scheduler works on this thread
        sibling.Width = 21;
        Assert.True(scope.IsPending(window)); // and the window records
        using var frames = new AcceptanceFrames(window);
        _ = frames.TakeWithFlushes();
        PendingHostLayout.ResetCountersForTest();

        // The first paint, which creates and sizes the hosted controls, counts too.
        for (int i = 0; i < 100; i++)
        {
            paint();
            hitTest(i);
        }

        Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);
        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(0, frames.TakeRaw().LayoutPasses);
        Assert.True(hostedControlsPaint());
    }

    [Fact(DisplayName = "A8: no Drop or Preserve method assigns another control's Width or Height through the public setter")]
    public void a8_placement_methods_assign_no_public_size()
    {
        string root = FindRepositoryRoot();
        string w = Path.Combine(root, "src", "Darkraise.Win32UI") + Path.DirectorySeparatorChar;
        (string File, string? Class, string Method)[] sites =
        [
            (w + "Controls/NodeGraph/GraphZoomControls.cs", "ToolbarGrid", "PerformLayout"),
            (w + "Controls/NodeGraph/NodeGraph.Overlay.cs", null, "SyncPanelBounds"),
            (w + "Controls/NodeGraph/NodeGraph.Overlay.cs", null, "SyncOverlayBounds"),
            (w + "Controls/NodeGraph/NodeGraph.Overlay.cs", null, "SyncNodeToolbars"),
            (w + "Controls/NodeGraph/NodeGraph.Overlay.cs", null, "SyncEdgeToolbars"),
            (w + "Controls/CodeDisplay.FindBar.cs", null, "ArrangeFindBar"),
            (w + "Controls/DataGrid.Editing.cs", null, "FocusCompositeEditor"),
            (w + "Controls/DataGrid.HeaderHost.cs", null, "RenderHeaderControl"),
            (w + "Controls/DataGrid.HeaderHost.cs", null, "HeaderControlHit"),
            (w + "Controls/HostedControlSlot.cs", "HostedControlSlot", "Arrange"),
            (w + "Controls/InlineEditorHost.cs", null, "FocusTextEditor"),
            (w + "Controls/NodeGraph/NodeGraph.LabelEdit.cs", null, "PlaceLabelEditor"),
        ];

        // The scanner finds an assignment where there is one.
        Assert.Equal(1, PublicSizeAssignments("class C { void M(Control c) { c.Width = 5; } }", null, "M").Count);
        Assert.Equal(1, PublicSizeAssignments("class C { void M(Control c) { c.Height += 5; } }", null, "M").Count);
        Assert.Equal(
            0,
            PublicSizeAssignments("class C { void M(Control c) { c.SetVisualBoundsSilently(1, 2, 3, 4); } }", null, "M").Count
        );

        foreach (var (file, className, method) in sites)
        {
            Assert.True(File.Exists(file), $"{file} exists");
            var found = PublicSizeAssignments(File.ReadAllText(file), className, method);
            Assert.True(found.Methods > 0, $"{method} is declared in {Path.GetFileName(file)}");
            Assert.True(
                found.Count == 0,
                $"{Path.GetFileName(file)} {method} assigns Width or Height {found.Count} time(s): {found.Text}"
            );
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Darkraise Framework.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static (int Methods, int Count, string Text) PublicSizeAssignments(string source, string? className, string method)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var methods = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText == method)
            .Where(m =>
                className is null || m.Ancestors().OfType<ClassDeclarationSyntax>().Any(c => c.Identifier.ValueText == className)
            )
            .ToList();
        var hits = new List<string>();
        foreach (var declaration in methods)
        {
            foreach (var assignment in declaration.DescendantNodes().OfType<AssignmentExpressionSyntax>())
            {
                if (assignment.Left is not MemberAccessExpressionSyntax access)
                    continue; // a bare Width = ... assigns the control's own size, and an initializer is a construction
                if (access.Expression is ThisExpressionSyntax)
                    continue;
                string name = access.Name.Identifier.ValueText;
                if (name is "Width" or "Height")
                    hits.Add(assignment.ToString());
            }
        }
        return (methods.Count, hits.Count, string.Join("; ", hits));
    }

    // The test's own expectations for A9, A10 and A14 are in the second class below: they hold literals measured at the
    // base, and some run on the AnimationClock.

    [Fact(DisplayName = "A11: Sidebar.ExpandedWidth while expanded costs one pass at the flush")]
    public void a11_sidebar_expanded_width()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
        var sidebar = new Sidebar();
        sidebar.AddSection("Main").AddItem(IconKind.House, "Home");
        host.Add(sidebar);
        host.PerformLayout();
        scope.Flush();
        Assert.False(sidebar.IsCollapsed);
        int before = host.Passes;
        PendingHostLayout.ResetCountersForTest();

        sidebar.ExpandedWidth += 40;

        Assert.Equal(before, host.Passes);
        scope.Flush();
        Assert.Equal(before + 1, host.Passes);
        Assert.Equal(0, scope.PendingCount);
    }

    private sealed class WidthViewModel : System.ComponentModel.INotifyPropertyChanged
    {
        private int _w;

        public int W
        {
            get => _w;
            set
            {
                _w = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(W)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    [Fact(DisplayName = "A11: a Draml {Bind} push to Width costs one pass at the flush")]
    public void a11_draml_bind_width()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
        var vm = new WidthViewModel { W = 240 };
        var view = DramlView.Parse("""<View><Stack><Panel Width="{Bind W}" /><Label Text="x" /></Stack></View>""", vm);
        host.Add(view.Root);
        host.PerformLayout();
        scope.Flush();
        int before = host.Passes;
        PendingHostLayout.ResetCountersForTest();

        vm.W = 300;

        Assert.Equal(before, host.Passes);
        scope.Flush();
        Assert.Equal(before + 1, host.Passes);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact(DisplayName = "A11: RichTooltip tokens costs one pass at the flush")]
    public void a11_rich_tooltip_tokens()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        try
        {
            var host = new AcceptanceHost { Layout = new StackLayout(Orientation.Vertical) };
            var tip = RichTooltip.Attach(new Button(), "Move", "V");
            host.Add(Assert.IsType<StackPanel>(tip.Content));
            host.PerformLayout();
            scope.Flush();
            int before = host.Passes;
            int spacing = ThemeManager.Current.SpacingSm;
            ThemeManager.SetDensity(Density.Compact);
            Assert.NotEqual(spacing, ThemeManager.Current.SpacingSm);
            PendingHostLayout.ResetCountersForTest();

            tip.OnThemeChanged();

            Assert.Equal(before, host.Passes);
            scope.Flush();
            Assert.Equal(before + 1, host.Passes);
            Assert.Equal(0, scope.PendingCount);
        }
        finally
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        }
    }

    [Fact(DisplayName = "A16: ten thousand changed assignments, and a thousand assignment-and-flush cycles, allocate nothing")]
    public void a16_assignments_allocate_nothing()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var host = new AcceptanceHost();
        var children = new Panel[8];
        for (int i = 0; i < children.Length; i++)
        {
            children[i] = new Panel();
            host.Add(children[i]);
        }

        // Warm-up cycle.
        children[0].Width = 11;
        children[0].Height = 11;
        scope.Flush();
        children[0].Width = 12;
        scope.Flush();

        children[0].Width = 13; // the first assignment records the host
        Assert.True(scope.IsPending(host));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            var child = children[i & 7];
            child.Width = 20 + (i & 15) + ((i >> 4) & 1) * 16;
            child.Height = 20 + (i & 15) + ((i >> 4) & 1) * 16;
        }
        long assigned = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, assigned);

        scope.Flush();
        children[1].Width = 71;
        scope.Flush(); // a warm-up cycle after the loop
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000; i++)
        {
            children[i & 7].Width = 40 + ((i >> 3) & 1) + ((i * 7) & 3) * 2;
            children[(i + 3) & 7].Width = 90 + (i & 1);
            scope.Flush();
        }
        long cycled = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, cycled);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact(DisplayName = "A16: Control and ContainerControl declare the same number of instance fields as the base")]
    public void a16_instance_field_counts()
    {
        const BindingFlags Fields =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        Assert.Equal(BaseControlFields, typeof(Control).GetFields(Fields).Length);
        Assert.Equal(BaseContainerControlFields, typeof(ContainerControl).GetFields(Fields).Length);
    }

    // Counted at 102fb5a53 (a detached worktree at 8d0c2a270, which has the same src tree), plus the one field
    // that holds a control's UI Automation state.
    private const int BaseControlFields = 64 + 1;
    private const int BaseContainerControlFields = 8;

    [Fact(DisplayName = "A17: the pending set holds each host once and is empty after a flush or a clearing pass")]
    public void a17_set_holds_each_host_once()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var first = new AcceptanceHost();
        var second = new AcceptanceHost();
        var firstChildren = new List<Panel>();
        var secondChildren = new List<Panel>();
        for (int i = 0; i < 5; i++)
        {
            firstChildren.Add(new Panel());
            secondChildren.Add(new Panel());
            first.Add(firstChildren[i]);
            second.Add(secondChildren[i]);
        }

        int firstBefore = first.Passes; // ContainerControl.Add lays its host out
        int secondBefore = second.Passes;
        for (int round = 0; round < 20; round++)
        {
            for (int i = 0; i < 5; i++)
            {
                firstChildren[i].Width = 10 + round * 5 + i;
                secondChildren[i].Height = 10 + round * 5 + i;
                firstChildren[i].Height = 10 + round * 5 + i;
            }
        }

        Assert.Equal(2, scope.PendingCount);
        Assert.True(scope.IsPending(first));
        Assert.True(scope.IsPending(second));
        scope.Flush();
        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(firstBefore + 1, first.Passes);
        Assert.Equal(secondBefore + 1, second.Passes);

        // A clearing pass of its last host empties the set: the window, the base host and RequestHostLayout.
        var asker = new AcceptanceAsker();
        first.Add(asker);
        asker.Width = 17;
        Assert.Equal(1, scope.PendingCount);
        asker.Ask();
        Assert.Equal(0, scope.PendingCount);

        var baseHost = new AcceptanceBaseHost();
        var baseChild = new Panel();
        baseHost.Add(baseChild);
        baseChild.Width = 17;
        baseChild.Height = 19;
        Assert.Equal(1, scope.PendingCount);
        baseHost.PerformLayout();
        Assert.Equal(0, scope.PendingCount);

        var window = new Window();
        var windowChild = new Panel();
        window.Add(windowChild);
        window.ArrangeForHostTest(640, 480);
        windowChild.Width = 17;
        windowChild.Height = 19;
        Assert.Equal(1, scope.PendingCount);
        window.ArrangeForHostTest(640, 480);
        Assert.Equal(0, scope.PendingCount);
    }

    private static void OnThreadWithNoScheduler(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        });
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    [Fact(DisplayName = "A17: on a thread with no scheduler the set stays empty however many assignments are made")]
    public void a17_no_scheduler_set_stays_empty()
    {
        OnThreadWithNoScheduler(() =>
        {
            var host = new AcceptanceHost();
            var children = new List<Panel>();
            for (int i = 0; i < 4; i++)
            {
                children.Add(new Panel());
                host.Add(children[i]);
            }
            int passesBefore = host.Passes;
            PendingHostLayout.ResetCountersForTest();

            for (int i = 0; i < 5_000; i++)
                children[i & 3].Width = 20 + i;

            var counters = PendingHostLayout.CountersForTest;
            Assert.Equal(0, counters.Recorded);
            Assert.Equal(0, counters.Posted);
            PendingHostLayout.Flush();
            Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);
            Assert.Equal(passesBefore, host.Passes);
        });
    }

    [Fact(DisplayName = "A18: with no UI thread pump and no test scheduler an assignment records nothing and counts one drop")]
    public void a18_no_scheduler_assignment_is_dropped()
    {
        OnThreadWithNoScheduler(() =>
        {
            var host = new AcceptanceHost();
            var child = new Panel();
            host.Add(child);
            int passesBefore = host.Passes;
            PendingHostLayout.ResetCountersForTest();

            child.Width = 44;

            var counters = PendingHostLayout.CountersForTest;
            Assert.Equal(0, counters.Recorded);
            Assert.Equal(0, counters.Posted);
            Assert.Equal(1, counters.DroppedNoScheduler);
            Assert.Equal(passesBefore, host.Passes);
            PendingHostLayout.Flush();
            Assert.Equal(passesBefore, host.Passes);
            Assert.Equal(0, PendingHostLayout.CountersForTest.Flushed);
            Assert.Equal(44, child.Width); // the size itself still lands
        });
    }

    [Fact(
        DisplayName = "A21: the paint entry lays the window out in the frame it paints, and the scheduled flush then runs none"
    )]
    public void a21_paint_entry_flush_lays_out_before_the_frame()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var child = new Panel { Width = 50, Height = 50 };
        window.Add(child);
        window.ArrangeForHostTest(800, 600);
        using var frames = new AcceptanceFrames(window);
        _ = frames.TakeRaw();
        PendingHostLayout.ResetCountersForTest();

        child.Width = 90;

        Assert.True(scope.IsPending(window));
        Assert.Equal(1, scope.ScheduledFlushes); // the posted flush is scheduled and has not run

        window.FlushPendingLayoutBeforePaint();

        Assert.False(scope.IsPending(window));
        Assert.Equal(0, scope.PendingCount);
        Assert.Equal(1, PendingHostLayout.CountersForTest.Flushed);
        var painted = frames.TakeRaw();
        Assert.Equal(1, painted.LayoutPasses);

        scope.Flush(); // the scheduled flush
        Assert.Equal(1, PendingHostLayout.CountersForTest.Flushed);
        Assert.Equal(0, frames.TakeRaw().LayoutPasses);
        Assert.Equal(90, child.Width);
    }

    [Fact(DisplayName = "A21: HandleRetainedPaint runs the entry flush before it reads the update region or begins painting")]
    public void a21_retained_paint_calls_the_entry_flush_first()
    {
        string source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "Darkraise.Win32UI", "Controls", "Window.cs"));
        var tree = CSharpSyntaxTree.ParseText(source);
        var paint = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "HandleRetainedPaint");
        var statements = paint.Body!.Statements;
        var first = Assert.IsType<ExpressionStatementSyntax>(statements[0]);
        var call = Assert.IsType<InvocationExpressionSyntax>(first.Expression);
        string name = call.Expression is IdentifierNameSyntax id ? id.Identifier.ValueText : call.Expression.ToString();
        Assert.Equal("FlushPendingLayoutBeforePaint", name);

        // The seam the tests call is that very method, and it flushes the window itself.
        var seam = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "FlushPendingLayoutBeforePaint");
        Assert.Contains("PendingHostLayout.FlushFor(this)", seam.ToString());
        string rest = string.Join("\n", statements.Skip(1).Select(s => s.ToString()));
        Assert.Contains("BeginPaint", rest);
        Assert.Contains("ReadWindow", rest);
    }
}

[Collection("ThemeManager")]
public sealed class ControlSizeLayoutAcceptanceHostedTests
{
    public ControlSizeLayoutAcceptanceHostedTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    public static TheoryData<string, bool> HostedKinds =>
        [
            ("grid-cell", false),
            ("tree-row", false),
            ("inline-editor", false),
            ("grid-cell", true),
            ("tree-row", true),
            ("inline-editor", true),
        ];

    [Theory(DisplayName = "A9: a hosted control keeps its authored size intent after the first paint")]
    [MemberData(nameof(HostedKinds))]
    public void a9_hosted_control_size_intent(string kind, bool authored)
    {
        Control control;
        switch (kind)
        {
            case "grid-cell":
            {
                AcceptanceProbe? probe = null;
                var column = new DataGridColumn { Header = "P" }.WithCellControl(_ =>
                    probe = authored ? new AcceptanceProbe { Width = 40, Height = 12 } : new AcceptanceProbe()
                );
                var grid = new DataGrid { Width = 300, Height = 200 };
                grid.Columns.Add(column);
                grid.ItemsSource = new List<object> { new AcceptanceRow { Name = "r0" } };
                grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, 298, 198));
                grid.RouteMouseMoveForTest(20, grid.HeaderHeight + grid.RowHeight / 2);
                grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, 298, 198));
                control = probe!;
                break;
            }
            case "tree-row":
            {
                var probe = authored ? new AcceptanceProbe { Width = 40, Height = 12 } : new AcceptanceProbe();
                var window = new Window();
                var tree = new TreeView();
                tree.Nodes.Add(new TreeNode { Text = "n", HostedContent = probe });
                tree.RefreshNodes();
                window.Add(tree);
                window.ArrangeForHostTest(960, 640);
                VisualTreeRenderer.Render(tree, new RecordingDrawingContext(), tree.Width, tree.Height);
                VisualTreeRenderer.Render(tree, new RecordingDrawingContext(), tree.Width, tree.Height);
                control = probe;
                break;
            }
            default:
            {
                var owner = new Panel { Width = 300, Height = 200 };
                owner.OwnerWindow = new Window();
                var host = new InlineEditorHost(owner);
                var editor = authored ? new TextBox { Width = 40, Height = 12 } : new TextBox();
                var cell = new Rectangle(10, 20, 120, 30);
                host.Open(editor, cell);
                host.Paint(new RecordingDrawingContext());
                _ = host.HitTest(cell.X + 5, cell.Y + 3);
                host.Paint(new RecordingDrawingContext());
                control = editor;
                break;
            }
        }

        if (authored)
        {
            Assert.True(control.HasExplicitWidth);
            Assert.True(control.HasExplicitHeight);
            var measured = control.Measure(new Size(500, 500));
            Assert.Equal(40, measured.Width);
            Assert.Equal(12, measured.Height);
        }
        else
        {
            Assert.False(control.HasExplicitWidth);
            Assert.False(control.HasExplicitHeight);
        }
    }

    // Counted at 102fb5a53 (a detached worktree at 8d0c2a270, which has the same src tree), in a never-shown window
    // laid out with ArrangeForHostTest(960, 640), one frame timed after each action.
    private static readonly int[] SidebarTicksAtBase = [0, 0, 0, 0, 0];
    private const int TextareaMoveAtBase = 1;
    private const int SplitButtonSizeAtBase = 3;
    private const int ThemeChangeAtBase = 1;

    [Fact(DisplayName = "A10: each Sidebar animation tick under a visual-node panel runs the base's host passes")]
    public void a10_sidebar_tick()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var panel = new Panel { Layout = new StackLayout(Orientation.Horizontal) };
        var sidebar = new Sidebar { ForceAnimateForTests = true };
        sidebar.AddSection("Main").AddItem(IconKind.House, "Home");
        panel.Add(sidebar);
        panel.Add(new Label { Text = "Content" });
        window.Add(panel);
        window.ArrangeForHostTest(960, 640);
        Assert.True(panel.IsVisualNode);
        using var frames = new AcceptanceFrames(window);
        _ = frames.TakeWithFlushes();

        sidebar.IsCollapsed = true;
        _ = frames.TakeWithFlushes();
        var widths = new List<int>();
        var passes = new List<int>();
        for (int tick = 0; tick < SidebarTicksAtBase.Length; tick++)
        {
            ((IFrameTickable)sidebar).OnFrameTick(16f);
            widths.Add(sidebar.Width);
            passes.Add(frames.TakeWithFlushes().LayoutPasses);
        }

        Assert.True(widths.Distinct().Count() > 1, "the collapse animates: " + string.Join(",", widths));
        Assert.Equal(SidebarTicksAtBase, passes);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact(DisplayName = "A10: a Textarea resize-drag move with a displacement runs the base's host passes")]
    public void a10_textarea_drag_move()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var stack = new StackPanel();
        var textarea = new Textarea
        {
            LineHeightOverrideForTest = 20f,
            Width = 200,
            Height = 120,
            Resize = TextareaResize.Vertical,
        };
        stack.Add(textarea);
        stack.Add(new Label { Text = "Below" });
        window.Add(stack);
        window.ArrangeForHostTest(960, 640);
        using var frames = new AcceptanceFrames(window);
        _ = frames.TakeWithFlushes();

        textarea.CursorScreenYForTests = 500;
        textarea.OnMouseDown(MouseButton.Left, textarea.Width - 4, textarea.Height - 4);
        _ = frames.TakeWithFlushes();
        int heightBefore = textarea.Height;
        textarea.CursorScreenYForTests = 510;
        textarea.OnMouseMove(textarea.Width - 4, textarea.Height - 4);
        int passes = frames.TakeWithFlushes().LayoutPasses;

        Assert.NotEqual(heightBefore, textarea.Height); // a displacement
        Assert.Equal(TextareaMoveAtBase, passes);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact(DisplayName = "A10: SplitButton.Size runs the base's host passes")]
    public void a10_split_button_size()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var stack = new StackPanel();
        var split = new SplitButton { Text = "Run" };
        stack.Add(split);
        window.Add(stack);
        window.ArrangeForHostTest(960, 640);
        using var frames = new AcceptanceFrames(window);
        _ = frames.TakeWithFlushes();

        split.Size = split.Size == ButtonSize.Lg ? ButtonSize.Sm : ButtonSize.Lg;
        int passes = frames.TakeWithFlushes().LayoutPasses;

        Assert.Equal(SplitButtonSizeAtBase, passes);
        Assert.Equal(0, scope.PendingCount);
    }

    [Fact(
        DisplayName = "A10: a theme change on a window holding a FindReplaceBar and a TagsInput runs the base's passes, at most two"
    )]
    public void a10_theme_change()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        ThemeManager.Initialize(AppTheme.Dark);
        try
        {
            var window = new Window();
            var stack = new StackPanel();
            stack.Add(new FindReplaceBar(new CodeDisplay()));
            stack.Add(new TagsInput());
            window.Add(stack);
            window.ArrangeForHostTest(960, 640);
            using var frames = new AcceptanceFrames(window);
            _ = frames.TakeWithFlushes();

            ThemeManager.Initialize(AppTheme.Light);
            window.OnThemeChanged();
            int passes = frames.TakeWithFlushes().LayoutPasses;

            Assert.True(passes <= 2, $"{passes} passes");
            Assert.Equal(ThemeChangeAtBase, passes);
            Assert.Equal(0, scope.PendingCount);
        }
        finally
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        }
    }
}

[Collection(AnimationClockCollectionDefinition.Name)]
public sealed class ControlSizeLayoutAcceptanceSceneTests
{
    // Layout passes per step of each fixed scene's first twenty steps, measured at 102fb5a53 (a detached worktree at
    // 8d0c2a270, which has the same src tree) in a never-shown window laid out with ArrangeForHostTest(960, 640), one
    // frame timed after each step.
    private static readonly Dictionary<string, int[]> AtBase = new()
    {
        ["cards-50"] = [1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0],
        ["list-scroll"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["animation"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["code-edit-10mb"] = [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1],
        ["grid-sort-100k"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
    };

    public static TheoryData<string> SceneIds => [.. SceneCatalog.Ids];

    [Theory(DisplayName = "A14: each fixed scene reports the base's layout pass counts per step")]
    [MemberData(nameof(SceneIds))]
    public void a14_scene_pass_counts(string id)
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        ThemeManager.Initialize();
        var built = SceneCatalog.All.Single(scene => scene.Id == id).Build();
        var window = new Window();
        window.Add(built.Root);
        window.ArrangeForHostTest(960, 640);
        using var frames = new AcceptanceFrames(window);
        _ = frames.TakeWithFlushes();

        var passes = new int[20];
        for (int step = 0; step < passes.Length; step++)
        {
            built.Step(step);
            passes[step] = frames.TakeWithFlushes().LayoutPasses;
        }

        Assert.Equal(AtBase[id], passes);
        Assert.Equal(0, scope.PendingCount);
    }
}
