namespace Darkraise.Win32UI.Tests;

using System.Collections.Concurrent;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HostTestSeamsTests
{
    public HostTestSeamsTests() => ThemeManager.Initialize();

    private sealed class KeySink(bool consume) : Panel
    {
        public readonly List<int> Keys = [];

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return consume;
        }
    }

    private static (Panel Root, Panel Middle, Label Leaf) Tree()
    {
        var leaf = new Label { Text = "hello" };
        var middle = new Panel { Layout = new StackLayout(Orientation.Vertical) };
        middle.Add(leaf);
        var root = new Panel { Layout = new StackLayout(Orientation.Vertical) };
        root.Add(middle);
        return (root, middle, leaf);
    }

    private static void LayOutByHand(Panel root, int width, int height)
    {
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        root.Measure(new Size(width, height));
        root.ArrangeOverride(new Rectangle(0, 0, width, height));
    }

    private static (int X, int Y, int Width, int Height)[] Bounds(params Control[] controls) =>
        controls.Select(c => (c.X, c.Y, c.Width, c.Height)).ToArray();

    [Fact]
    public void LayOutForHostTest_MarksTheWholeTreeVisualAndArrangesItAsRetainedModeDoes()
    {
        var (root, middle, leaf) = Tree();
        var (expectedRoot, expectedMiddle, expectedLeaf) = Tree();
        LayOutByHand(expectedRoot, 300, 120);

        root.LayOutForHostTest(300, 120);

        Assert.True(root.IsVisualNode && middle.IsVisualNode && leaf.IsVisualNode);
        Assert.Equal((0, 0, 300, 120), (root.X, root.Y, root.Width, root.Height));
        Assert.True(leaf.Width > 0 && leaf.Height > 0, $"leaf {leaf.Width}x{leaf.Height}");
        Assert.Equal(Bounds(expectedRoot, expectedMiddle, expectedLeaf), Bounds(root, middle, leaf));
    }

    [Fact]
    public void RenderForHostTest_PaintsWhatTheWindowRendererPaints()
    {
        var (root, _, _) = Tree();
        root.LayOutForHostTest(300, 120);
        var expected = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, expected, 300, 120);
        var context = new RecordingDrawingContext();

        root.RenderForHostTest(context, 300, 120);

        Assert.Contains(context.Texts, text => text.Text == "hello");
        Assert.Equal(expected.Texts.Select(t => t.Text), context.Texts.Select(t => t.Text));
        Assert.Equal(expected.Rects.Count, context.Rects.Count);
    }

    [Fact]
    public void KeyDownForHostTest_BubblesFromTheControlUntilOneConsumesIt()
    {
        var top = new KeySink(consume: true);
        var parent = new KeySink(consume: false);
        var child = new KeySink(consume: false);
        top.Add(parent);
        parent.Add(child);

        Assert.True(child.KeyDownForHostTest(0x41));

        Assert.Equal([0x41], child.Keys);
        Assert.Equal([0x41], parent.Keys);
        Assert.Equal([0x41], top.Keys);
    }

    [Fact]
    public void KeyDownForHostTest_StopsAtTheFirstConsumerAndReportsAnUnclaimedKey()
    {
        var parent = new KeySink(consume: false);
        var consumer = new KeySink(consume: true);
        parent.Add(consumer);
        var alone = new KeySink(consume: false);

        Assert.True(consumer.KeyDownForHostTest(0x0D));
        Assert.False(alone.KeyDownForHostTest(0x0D));

        Assert.Empty(parent.Keys);
        Assert.Equal([0x0D], alone.Keys);
    }

    [Fact]
    public void Enter_ThroughKeyDownForHostTest_ActivatesTheSelectedListItem()
    {
        var list = new ListBox();
        list.Items.AddRange(["one", "two", "three"]);
        list.RefreshItems();
        list.SelectedIndex = 1;
        var activated = new List<int>();
        list.ItemActivated += activated.Add;

        Assert.True(list.KeyDownForHostTest(0x0D));

        Assert.Equal([1], activated);
    }

    [Fact]
    public void TypeTextForHostTest_SetsTheTextAndRaisesTextChangedOnceWithIt()
    {
        var box = new TextBox();
        var raised = new List<string>();
        box.TextChanged += raised.Add;

        box.TypeTextForHostTest("abc");

        Assert.Equal("abc", box.Text);
        Assert.Equal(["abc"], raised);
    }

    [Fact]
    public void CommitLeftFractionForHostTest_SetsTheSplitAndReportsItOnceAsADragDoes()
    {
        var resizable = new Resizable
        {
            Orientation = Orientation.Horizontal,
            Left = new Panel(),
            Right = new Panel(),
        };
        var commits = new List<float>();
        resizable.LeftFractionCommitted += commits.Add;

        resizable.CommitLeftFractionForHostTest(0.3f);

        Assert.Equal(0.3f, resizable.LeftFraction, 3);
        Assert.Equal(30f, resizable.SizeForTest(0), 1);
        Assert.Equal(resizable.LeftFraction, Assert.Single(commits));
    }

    [Fact]
    public void ItemHeight_IsPublicAndReadsTheRowHeightTheTreeLaysRowsOutAt()
    {
        var tree = new TreeView { NodeHeight = 31 };

        Assert.Equal(31, tree.ItemHeight);
        Assert.Equal(tree.RowHeightForTest, tree.ItemHeight);
    }

    // Other test classes construct controls on other threads while these run, so each test records into its own
    // queue and asserts only about its own instances, never about the total.
    private static bool Seen(ConcurrentQueue<(Control Control, int Thread)> seen, Control control, int thread) =>
        seen.Any(entry => ReferenceEquals(entry.Control, control) && entry.Thread == thread);

    private static Action<Control> RecordInto(ConcurrentQueue<(Control Control, int Thread)> seen) =>
        control => seen.Enqueue((control, Environment.CurrentManagedThreadId));

    private sealed class ProbeLabel : Label
    {
        public ProbeLabel(ConcurrentQueue<(Control Control, int Thread)> seen) =>
            SeenBeforeOwnConstructor = Seen(seen, this, Environment.CurrentManagedThreadId);

        public bool SeenBeforeOwnConstructor { get; }
    }

    [Fact]
    public void ConstructedForHostTest_SeesEachControlOnItsThreadBeforeTheDerivedConstructorRuns()
    {
        var seen = new ConcurrentQueue<(Control Control, int Thread)>();
        var record = RecordInto(seen);
        Control.ConstructedForHostTest += record;
        try
        {
            var probe = new ProbeLabel(seen);
            var panel = new Panel();

            Assert.True(probe.SeenBeforeOwnConstructor);
            Assert.True(Seen(seen, panel, Environment.CurrentManagedThreadId));
            Assert.Single(seen, entry => ReferenceEquals(entry.Control, probe));
        }
        finally
        {
            Control.ConstructedForHostTest -= record;
        }
    }

    [Fact]
    public void ConstructedForHostTest_StopsReportingToAnUnsubscribedHandlerOnly()
    {
        var kept = new ConcurrentQueue<(Control Control, int Thread)>();
        var dropped = new ConcurrentQueue<(Control Control, int Thread)>();
        var keep = RecordInto(kept);
        var drop = RecordInto(dropped);
        Control.ConstructedForHostTest += keep;
        Control.ConstructedForHostTest += drop;
        Control.ConstructedForHostTest -= drop;
        try
        {
            var label = new Label();

            Assert.Contains(kept, entry => ReferenceEquals(entry.Control, label));
            Assert.DoesNotContain(dropped, entry => ReferenceEquals(entry.Control, label));
        }
        finally
        {
            Control.ConstructedForHostTest -= keep;
        }
    }

    [Fact]
    public async Task ConstructedForHostTest_ReportsAControlBuiltInsideTaskRunOnTheThreadThatBuiltIt()
    {
        var seen = new ConcurrentQueue<(Control Control, int Thread)>();
        var record = RecordInto(seen);
        Control.ConstructedForHostTest += record;
        try
        {
            var (label, thread) = await Task.Run(() => (new Label(), Environment.CurrentManagedThreadId));

            Assert.True(Seen(seen, label, thread));
        }
        finally
        {
            Control.ConstructedForHostTest -= record;
        }
    }

    private sealed class HandlerFailure : Exception;

    [Fact]
    public void ConstructedForHostTest_LetsAHandlersExceptionEscapeTheConstructor()
    {
        var thread = Environment.CurrentManagedThreadId;
        var failure = new HandlerFailure();
        // Other test classes construct controls concurrently; throwing for them would fail their tests.
        Action<Control> fail = _ =>
        {
            if (Environment.CurrentManagedThreadId == thread)
                throw failure;
        };
        Control.ConstructedForHostTest += fail;
        try
        {
            Assert.Same(failure, Assert.Throws<HandlerFailure>(() => new Label()));
        }
        finally
        {
            Control.ConstructedForHostTest -= fail;
        }
    }

    private static (Window Window, Control[] Stops) WindowWith(params Control[] children)
    {
        var panel = new Panel { Layout = new StackLayout(Orientation.Vertical) };
        foreach (var child in children)
            panel.Add(child);
        var window = new Window { Width = 400, Height = 300 };
        window.Add(panel);
        return (window, children);
    }

    [Fact]
    public void AttachInputForHostTest_LetsANeverShownWindowTakeFocus()
    {
        var (window, stops) = WindowWith(new Button { Text = "A" }, new Button { Text = "B" });

        window.AttachInputForHostTest();
        window.SetFocus(stops[0], focusVisible: true);

        Assert.Same(stops[0], window.FocusedControl);
        Assert.True(stops[0].IsFocusVisible);
        Assert.Equal(IntPtr.Zero, window.Handle);
    }

    [Fact]
    public void AttachInputForHostTest_TwiceKeepsTheFocus()
    {
        var (window, stops) = WindowWith(new Button { Text = "A" });
        window.AttachInputForHostTest();
        window.SetFocus(stops[0], focusVisible: true);

        window.AttachInputForHostTest();

        Assert.Same(stops[0], window.FocusedControl);
    }

    [Fact]
    public void MoveFocusForHostTest_WalksTabOrderBothWays()
    {
        var (window, stops) = WindowWith(new Button { Text = "A" }, new Button { Text = "B" }, new Button { Text = "C" });
        window.AttachInputForHostTest();

        var forward = Enumerable
            .Range(0, 4)
            .Select(_ =>
            {
                var stop = window.MoveFocusForHostTest()!.Value;
                return (stop.Control, Ring: stop.Control.IsFocusVisible);
            })
            .ToArray();

        Assert.Equal([stops[0], stops[1], stops[2], stops[0]], forward.Select(stop => stop.Control));
        Assert.All(forward, stop => Assert.True(stop.Ring));
        Assert.Same(stops[0], window.FocusedControl);
        Assert.Same(stops[2], window.MoveFocusForHostTest(reverse: true)!.Value.Control);
        Assert.Same(stops[2], window.FocusedControl);
    }

    [Fact]
    public void MoveFocusForHostTest_ReportsAStopThatKeepsTab()
    {
        var (window, stops) = WindowWith(new CodeDisplay { ReadOnly = false }, new Button { Text = "OK" });
        window.AttachInputForHostTest();

        var editor = window.MoveFocusForHostTest()!.Value;
        var button = window.MoveFocusForHostTest()!.Value;

        Assert.Same(stops[0], editor.Control);
        Assert.True(editor.KeepsTab);
        Assert.Same(stops[1], button.Control);
        Assert.False(button.KeepsTab);
    }

    [Fact]
    public void MoveFocusForHostTest_WithoutStops_ReturnsNullAndChangesNothing()
    {
        var (window, _) = WindowWith(new Label { Text = "no stop" });
        window.AttachInputForHostTest();

        Assert.Null(window.MoveFocusForHostTest());
        Assert.Null(window.FocusedControl);

        var (detached, _) = WindowWith(new Button { Text = "A" });
        var error = Assert.Throws<InvalidOperationException>(() => detached.MoveFocusForHostTest());
        Assert.Equal("Call AttachInputForHostTest first.", error.Message);
    }

    private static Rectangle BoundsOf(Control control) => new(control.X, control.Y, control.Width, control.Height);

    [Fact]
    public void ArrangeForHostTest_LaysOutTheTitleBarAndBody()
    {
        var titleBar = new WindowTitleBar();
        var button = new Button { Text = "Go" };
        var body = new Panel { Layout = new StackLayout(Orientation.Vertical) };
        body.Add(button);
        var window = new Window { TitleBar = titleBar };
        window.Chrome.TitleBarHeight = 32;
        window.Add(body);

        window.ArrangeForHostTest(800, 600);

        Assert.Equal(new Rectangle(0, 0, 800, 32), BoundsOf(titleBar));
        Assert.Equal(new Rectangle(0, 32, 800, 568), BoundsOf(body));
        Assert.True(button.Width > 0 && button.Height > 0, $"button arranged at {BoundsOf(button)}");
    }

    [Fact]
    public void ArrangeForHostTest_HonoursAnAssignedLayout()
    {
        var dock = new DockLayout();
        var top = new Panel { Height = 40 };
        var fill = new Panel();
        dock.SetDockPosition(top, DockPosition.Top);
        dock.SetDockPosition(fill, DockPosition.Fill);
        var window = new Window { Layout = dock };
        window.Add(top);
        window.Add(fill);

        window.ArrangeForHostTest(400, 300);

        Assert.Equal(new Rectangle(0, 40, 400, 260), BoundsOf(fill));
    }
}
