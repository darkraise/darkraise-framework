namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class Ep02TestSuiteAcceptanceTests
{
    private const int VkReturn = 0x0D;

    public Ep02TestSuiteAcceptanceTests() => ThemeManager.Initialize();

    [Fact]
    public void a15_detached_layout_places_split_panels_at_the_given_size()
    {
        var left = new Panel();
        var right = new Panel();
        var split = new Resizable
        {
            Orientation = Orientation.Horizontal,
            Left = left,
            Right = right,
        };
        split.LeftFraction = 0.25f;

        split.LayOutForHostTest(800, 200);

        Assert.True(left.Width > 0);
        Assert.True(right.Width > 0);
        Assert.Equal(200, left.Height);
        Assert.Equal(200, right.Height);
        Assert.Equal(0, left.X);
        Assert.True(right.X >= left.X + left.Width);
        Assert.True(right.X + right.Width <= 800);
        Assert.InRange(left.Width, 150, 250);
        Assert.True(right.Width > left.Width);
    }

    [Fact]
    public void a15_detached_layout_follows_the_size_it_is_given()
    {
        var left = new Panel();
        var right = new Panel();
        var split = new Resizable
        {
            Orientation = Orientation.Horizontal,
            Left = left,
            Right = right,
        };
        split.LeftFraction = 0.5f;

        split.LayOutForHostTest(400, 100);
        int narrow = left.Width;
        split.LayOutForHostTest(1000, 100);
        int wide = left.Width;

        Assert.True(wide > narrow);
        Assert.InRange(wide, 450, 550);
    }

    [Fact]
    public void a15_detached_rendering_draws_a_laid_out_tree_into_the_context()
    {
        var label = new Label { Text = "Detached render marker" };
        var panel = new Panel();
        panel.Add(label);
        panel.LayOutForHostTest(400, 100);
        var context = new RecordingDrawingContext();

        panel.RenderForHostTest(context, 400, 100);

        Assert.Contains(context.Texts, t => t.Text == "Detached render marker");
    }

    [Fact]
    public void a15_tree_view_item_height_is_readable_and_follows_node_height()
    {
        var tree = new TreeView();

        Assert.Equal(ThemeManager.Current.ControlHeight, tree.ItemHeight);

        tree.NodeHeight = 31;
        Assert.Equal(31, tree.ItemHeight);

        tree.NodeHeight = 0;
        tree.UseListRowHeight = true;
        Assert.Equal(ThemeManager.Current.ListRowHeight, tree.ItemHeight);
    }

    [Fact]
    public void a15_typed_text_sets_the_text_and_raises_text_changed_once()
    {
        var box = new TextBox();
        var raised = new List<string>();
        box.TextChanged += raised.Add;

        box.TypeTextForHostTest("hello");

        Assert.Equal("hello", box.Text);
        Assert.Equal(new[] { "hello" }, raised);
    }

    [Fact]
    public void a15_key_down_enter_on_a_selected_list_box_item_raises_item_activated()
    {
        var list = new ListBox();
        list.Items.Add("alpha");
        list.Items.Add("beta");
        list.Items.Add("gamma");
        list.SelectedIndex = 1;
        var activated = new List<int>();
        list.ItemActivated += activated.Add;

        bool consumed = list.KeyDownForHostTest(VkReturn);

        Assert.True(consumed);
        Assert.Equal(new[] { 1 }, activated);
    }

    [Fact]
    public void a15_key_down_enter_without_a_selection_is_not_consumed_and_raises_nothing()
    {
        var list = new ListBox();
        list.Items.Add("alpha");
        list.SelectedIndex = -1;
        var activated = new List<int>();
        list.ItemActivated += activated.Add;

        bool consumed = list.KeyDownForHostTest(VkReturn);

        Assert.False(consumed);
        Assert.Empty(activated);
    }

    [Fact]
    public void a15_left_fraction_commit_sets_the_fraction_and_raises_the_event_once()
    {
        var split = new Resizable
        {
            Orientation = Orientation.Horizontal,
            Left = new Panel(),
            Right = new Panel(),
        };
        var committed = new List<float>();
        split.LeftFractionCommitted += committed.Add;

        split.CommitLeftFractionForHostTest(0.3f);

        Assert.Single(committed);
        Assert.Equal(0.3f, committed[0], 3);
        Assert.Equal(0.3f, split.LeftFraction, 3);
    }

    [Fact]
    public void a15_construction_observer_reports_each_control_on_the_constructing_thread()
    {
        int constructingThread = Environment.CurrentManagedThreadId;
        var seen = new List<Control>();
        var threads = new List<int>();

        void Observe(Control control)
        {
            lock (seen)
            {
                seen.Add(control);
                threads.Add(Environment.CurrentManagedThreadId);
            }
        }

        Control.ConstructedForHostTest += Observe;
        Label label;
        TextBox box;
        try
        {
            label = new Label();
            box = new TextBox();
        }
        finally
        {
            Control.ConstructedForHostTest -= Observe;
        }

        Control[] mine;
        lock (seen)
        {
            mine = seen.Where((c, i) => threads[i] == constructingThread).ToArray();
        }

        Assert.Equal(1, mine.Count(c => ReferenceEquals(c, label)));
        Assert.Equal(1, mine.Count(c => ReferenceEquals(c, box)));
    }

    [Fact]
    public void a15_construction_observer_is_silent_after_unsubscribing()
    {
        int constructingThread = Environment.CurrentManagedThreadId;
        var seen = new List<Control>();

        void Observe(Control control)
        {
            if (Environment.CurrentManagedThreadId == constructingThread)
                lock (seen)
                    seen.Add(control);
        }

        Control.ConstructedForHostTest += Observe;
        Control.ConstructedForHostTest -= Observe;
        var label = new Label();

        lock (seen)
            Assert.DoesNotContain(seen, c => ReferenceEquals(c, label));
    }
}
