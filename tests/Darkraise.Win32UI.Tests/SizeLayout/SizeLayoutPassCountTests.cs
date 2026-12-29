namespace Darkraise.Win32UI.Tests.SizeLayout;

using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The layout pass counts of the size paths, measured at 102fb5a53 (the base of the control size layout plan) and
/// held as literals: a step, a tick, a drag move, a size change or a theme change that gains or loses a pass fails.
/// No test creates a window: every window here is never shown and laid out with <c>ArrangeForHostTest</c>. Every test
/// installs the pending host layout test scheduler, and each counted frame runs the flushes a paint would run first.
/// </summary>
/// <remarks>
/// The scene theory drives <see cref="AnimationClock.Advance"/>, so this class runs in the non-parallel
/// <c>AnimationClock</c> collection; the tests that switch or read the theme are in
/// <see cref="SizeLayoutPassCountTests_ThemeChange"/>, in the <c>ThemeManager</c> collection.
/// </remarks>
[Collection(AnimationClockCollectionDefinition.Name)]
public sealed class SizeLayoutPassCountTests(ITestOutputHelper output)
{
    private const int Steps = 20;

    // Measured at the base, twenty steps per scene, in SceneRunner's order (step, advance, paint).
    private static readonly Dictionary<string, int[]> SceneExpected = new()
    {
        ["animation"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["cards-50"] = [1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0],
        ["code-edit-10mb"] = [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1],
        ["grid-sort-100k"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["list-scroll"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
    };

    // 64 of the size-layout base, and the one that holds the UI Automation state.
    private const int ControlFieldsExpected = 65;
    private const int ContainerControlFieldsExpected = 8;

    public static TheoryData<string> SceneIds => [.. SceneCatalog.Ids];

    [Theory]
    [MemberData(nameof(SceneIds))]
    public void Scene_steps_run_the_base_pass_counts(string id)
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        ThemeManager.Initialize();
        var scene = SceneCatalog.All.Single(s => s.Id == id);
        var built = scene.Build();
        using var headless = new HeadlessSceneHost();
        ISceneHost host = headless;
        host.Mount(built.Root);
        host.BeginStep(-1);
        host.Advance(SceneRunner.SettleAdvance);
        _ = host.Paint();
        Assert.Equal(0, scope.PendingCount);

        var measured = new int[Steps];
        for (int index = 0; index < Steps; index++)
        {
            host.BeginStep(index);
            built.Step(index);
            host.Advance(SceneRunner.FrameAdvance);
            measured[index] = host.Paint()!.Value.LayoutPasses;
            Assert.Equal(0, scope.PendingCount);
        }
        host.Unmount();

        output.WriteLine($"{id}: [{string.Join(", ", measured)}]");
        Assert.True(SceneExpected.TryGetValue(id, out var expected), $"no literal for {id}");
        Assert.Equal(expected, measured);
    }

    /// <summary>
    /// The worst case of UX-2: every one of cards-50's 450 value labels (1,852 controls) gets a changed <c>Width</c>
    /// in one step, and the next paint lays them out in one pass; clearing them with <c>Width = 0</c> costs one more.
    /// The headless window's flush counts its pass without moving anything (it is never shown), so the geometry of the
    /// flush is held by <see cref="SizeLayoutSetterTests"/>; this test holds the count.
    /// </summary>
    [Fact]
    public void Every_cards_50_value_resized_in_one_step_costs_one_pass()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        ThemeManager.Initialize();
        var built = SceneCatalog.All.Single(s => s.Id == "cards-50").Build();
        Assert.Equal(1852, SceneTree.Count(built.Root));
        var values = Labels(built.Root).Where(l => l.Text.StartsWith("Value ", StringComparison.Ordinal)).ToList();
        Assert.Equal(450, values.Count);
        using var headless = new HeadlessSceneHost();
        ISceneHost host = headless;
        host.Mount(built.Root);
        host.BeginStep(-1);
        host.Advance(SceneRunner.SettleAdvance);
        _ = host.Paint();
        int natural = values[0].Width;
        Assert.NotEqual(120, natural);

        PendingHostLayout.ResetCountersForTest();
        host.BeginStep(0);
        foreach (var label in values)
            label.Width = 120;
        Assert.True(PendingHostLayout.CountersForTest.Recorded > 0);
        host.Advance(SceneRunner.FrameAdvance);
        int resized = host.Paint()!.Value.LayoutPasses;
        Assert.Equal(0, scope.PendingCount);

        host.BeginStep(1);
        foreach (var label in values)
            label.Width = 0;
        host.Advance(SceneRunner.FrameAdvance);
        int cleared = host.Paint()!.Value.LayoutPasses;
        Assert.Equal(0, scope.PendingCount);
        host.Unmount();

        output.WriteLine($"resized: {resized}; cleared: {cleared}; natural width {natural}");
        Assert.Equal(1, resized);
        Assert.Equal(1, cleared);
        Assert.All(values, label => Assert.False(label.HasExplicitWidth));
    }

    private static IEnumerable<Label> Labels(Control root)
    {
        if (root is Label label)
            yield return label;
        if (root is ContainerControl container)
        {
            foreach (Control child in container.Children)
            {
                foreach (var found in Labels(child))
                    yield return found;
            }
        }
    }

    [Fact]
    public void Control_and_ContainerControl_keep_their_instance_field_counts()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        const BindingFlags Fields =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        int control = typeof(Control).GetFields(Fields).Length;
        int container = typeof(ContainerControl).GetFields(Fields).Length;

        output.WriteLine($"Control {control}; ContainerControl {container}");
        Assert.Equal(ControlFieldsExpected, control);
        Assert.Equal(ContainerControlFieldsExpected, container);
    }

    /// <summary>
    /// The scene host of <c>WindowSceneHost</c> without a window handle: a never-shown window laid out at 960x640, a
    /// frame scheduler driven by <see cref="AnimationClock.Advance"/>, and a paint that times one frame.
    /// </summary>
    private sealed class HeadlessSceneHost : ISceneHost, IDisposable
    {
        private readonly Window _window = new();
        private readonly PassCounter _counter;
        private Control? _root;

        public HeadlessSceneHost()
        {
            _window.SetFrameSchedulerForTest(new FrameScheduler(_window));
            _counter = new PassCounter(_window);
        }

        public (int Width, int Height) LogicalClientSize => (SceneRunner.ClientWidth, SceneRunner.ClientHeight);

        public void Mount(Control root)
        {
            _window.Add(root);
            _root = root;
            _window.ArrangeForHostTest(SceneRunner.ClientWidth, SceneRunner.ClientHeight);
        }

        public void Unmount()
        {
            if (_root is not { } root)
                return;
            _root = null;
            _window.Remove(root);
        }

        public void Advance(TimeSpan duration) => AnimationClock.Advance(_window, duration);

        public FrameTimings? Paint() => _counter.TakeTimings();

        public void Dispose()
        {
            _counter.Dispose();
            _window.FrameScheduler?.ForceStop();
        }
    }
}

/// <summary>
/// The size paths that read or switch the theme, measured at 102fb5a53 like <see cref="SizeLayoutPassCountTests"/>: a
/// class holds one collection, and these need <c>ThemeManager</c>'s. The name keeps the filter text
/// <c>SizeLayoutPassCountTests</c> running them.
/// </summary>
[Collection("ThemeManager")]
public sealed class SizeLayoutPassCountTests_ThemeChange(ITestOutputHelper output)
{
    // The tick relayouts its panel through Panel.PerformLayout, which does not enter FrameTimer.EnterLayout, so the
    // base counts no pass for it.
    private static readonly int[] SidebarTickExpected = [0, 0, 0, 0, 0];
    private const int TextareaDragExpected = 1;
    private const int SplitButtonSizeExpected = 3;
    private const int ThemeChangeExpected = 1;

    [Fact]
    public void Sidebar_tick_under_a_panel_runs_the_base_pass_count()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        ThemeManager.Initialize();
        var window = new Window();
        var panel = new Panel { Layout = new StackLayout(Orientation.Horizontal) };
        var sidebar = new Sidebar { ForceAnimateForTests = true };
        sidebar.AddSection("Main").AddItem(IconKind.House, "Home");
        panel.Add(sidebar);
        panel.Add(new Label { Text = "Content" });
        window.Add(panel);
        window.ArrangeForHostTest(960, 640);
        Assert.True(panel.IsVisualNode);

        using var counter = new PassCounter(window);
        sidebar.IsCollapsed = true;
        int start = counter.Take();
        Assert.Equal(0, scope.PendingCount);

        var measured = new int[5];
        var widths = new int[5];
        for (int tick = 0; tick < measured.Length; tick++)
        {
            ((IFrameTickable)sidebar).OnFrameTick(16f);
            widths[tick] = sidebar.Width;
            measured[tick] = counter.Take();
            Assert.Equal(0, scope.PendingCount);
        }

        output.WriteLine(
            $"collapse start: {start}; ticks: [{string.Join(", ", measured)}]; widths: [{string.Join(", ", widths)}]"
        );
        Assert.Equal(SidebarTickExpected, measured);
    }

    [Fact]
    public void Textarea_drag_move_runs_the_base_pass_count()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        ThemeManager.Initialize();
        var window = new Window();
        var stack = new StackPanel();
        var ta = new Textarea
        {
            LineHeightOverrideForTest = 20f,
            Width = 200,
            Height = 120,
            Resize = TextareaResize.Vertical,
        };
        stack.Add(ta);
        stack.Add(new Label { Text = "Below" });
        window.Add(stack);
        window.ArrangeForHostTest(960, 640);

        using var counter = new PassCounter(window);
        ta.CursorScreenYForTests = 500;
        ta.OnMouseDown(MouseButton.Left, ta.Width - 4, ta.Height - 4);
        _ = counter.Take();
        Assert.Equal(0, scope.PendingCount);
        int heightBefore = ta.Height;
        ta.CursorScreenYForTests = 510;
        ta.OnMouseMove(ta.Width - 4, ta.Height - 4);
        int passes = counter.Take();
        Assert.Equal(0, scope.PendingCount);

        output.WriteLine($"height {heightBefore} -> {ta.Height}; passes {passes}");
        Assert.NotEqual(heightBefore, ta.Height);
        Assert.Equal(TextareaDragExpected, passes);
    }

    [Fact]
    public void SplitButton_size_runs_the_base_pass_count()
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        ThemeManager.Initialize();
        var window = new Window();
        var stack = new StackPanel();
        var split = new SplitButton { Text = "Run" };
        stack.Add(split);
        window.Add(stack);
        window.ArrangeForHostTest(960, 640);

        using var counter = new PassCounter(window);
        split.Size = split.Size == ButtonSize.Lg ? ButtonSize.Sm : ButtonSize.Lg;
        int passes = counter.Take();
        Assert.Equal(0, scope.PendingCount);

        output.WriteLine($"passes {passes}");
        Assert.Equal(SplitButtonSizeExpected, passes);
    }

    [Fact]
    public void Theme_change_runs_at_most_two_passes()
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

            using var counter = new PassCounter(window);
            // Initialize fires no TokensChanged, so no other test's control sees this switch; the window's own
            // theme entry then runs the batched path a live switch runs.
            ThemeManager.Initialize(AppTheme.Light);
            window.OnThemeChanged();
            int passes = counter.Take();
            Assert.Equal(0, scope.PendingCount);

            output.WriteLine($"passes {passes}");
            Assert.True(passes <= 2, $"{passes} passes");
            Assert.Equal(ThemeChangeExpected, passes);
        }
        finally
        {
            ThemeManager.Initialize(AppTheme.Dark);
        }
    }
}
