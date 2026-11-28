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
}
