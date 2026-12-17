using Darkraise.Git.Diff;
using Darkraise.Git.Staging;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.DiffLayoutTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class DiffViewTests
{
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkDown = 0x28;

    private static readonly DiffViewColors Colors = new(
        new Color(0, 80, 0),
        new Color(80, 0, 0),
        new Color(0, 160, 0),
        new Color(160, 0, 0),
        new Color(0, 0, 80)
    );

    public DiffViewTests() => ThemeManager.Initialize();

    private static DiffView Arranged(FileDiff? diff, int width = 800, int height = 200)
    {
        var view = new DiffView { Diff = diff, Palette = () => Colors };
        view.ArrangeOverride(new Rectangle(0, 0, width, height));
        return view;
    }

    private static FileDiff Long(int lines) =>
        Diff(
            new DiffHunk(
                1,
                lines,
                1,
                lines,
                "@@ -1,100 +1,100 @@",
                Enumerable.Range(1, lines).Select(i => Context(i, i, $"line {i}")).ToArray()
            )
        );

    private static FileDiff AddedLines(int lines) =>
        Diff(
            new DiffHunk(
                0,
                0,
                1,
                lines,
                $"@@ -0,0 +1,{lines} @@",
                Enumerable.Range(1, lines).Select(i => Added(i, $"line {i}")).ToArray()
            )
        );

    [Fact]
    public void A_press_in_the_bottom_padding_selects_nothing()
    {
        var view = Arranged(AddedLines(30), width: 400, height: 220);
        view.Padding = new Padding(10);
        view.AllowLineSelection = true;
        view.ShiftDown = () => false;

        view.MouseDownForTest(MouseButton.Left, 50, 215);
        view.MouseUpForTest(MouseButton.Left, 50, 215);

        Assert.Empty(view.SelectedLines);
    }

    [Fact]
    public void Navigation_keys_do_not_scroll_a_placeholder()
    {
        var view = Arranged(Sample() with { IsBinary = true, Hunks = [] }, height: 60);

        Assert.False(view.KeyDownForTest(VkEnd));
        Assert.Equal(0, view.ScrollOffset);
    }

    [Fact]
    public void An_unconstrained_measure_includes_the_padding()
    {
        var view = new DiffView { Diff = Long(10), Padding = new Padding(10) };

        Assert.Equal(240, view.MeasureOverride(new Size(400, int.MaxValue)).Height);
    }

    [Fact]
    public void Changing_the_row_height_drops_the_old_button_targets()
    {
        var view = Arranged(Sample());
        view.ShowHunkActions = true;
        view.HunkActions = [DiffHunkAction.Stage];
        var requests = 0;
        view.HunkActionRequested += (_, _) => requests++;
        Painted(view);

        view.RowHeight = 40;
        view.MouseDownForTest(MouseButton.Left, 750, 10);

        Assert.Equal(0, requests);
    }

    private static (float X, float Y) TextPosition(CommitGraphRecorder recorder, string text)
    {
        var call = recorder.Calls.First(call =>
            call.Method == nameof(IDrawingContext.DrawText) && (string)call.Arguments[0]! == text
        );
        return ((float)call.Arguments[5]!, (float)call.Arguments[6]!);
    }

    [Fact]
    public void The_contract_defaults_apply()
    {
        var view = new DiffView();

        Assert.Equal(DiffViewMode.Unified, view.Mode);
        Assert.False(view.ShowHunkActions);
        Assert.Empty(view.HunkActions);
        Assert.Null(view.EmptyText);
        Assert.Null(view.Diff);
        Assert.Equal(20, view.RowHeight);
        Assert.Equal(80, view.ContentHeight);
        Assert.True(view.Focusable);
    }

    [Fact]
    public void Rows_follow_the_diff_and_the_mode()
    {
        var view = Arranged(Sample());

        Assert.Equal(7, view.Rows.Count);
        Assert.Equal(140, view.ContentHeight);

        view.Mode = DiffViewMode.SideBySide;

        Assert.Equal(5, view.Rows.Count);
        Assert.Equal(100, view.ContentHeight);
    }

    [Fact]
    public void A_unified_diff_paints_numbers_markers_text_and_backgrounds()
    {
        var view = Arranged(Sample());
        var (context, recorder) = CommitGraphRecorder.Create();

        view.PaintForTest(context);

        Assert.Contains("@@ -1,4 +1,4 @@ class A", recorder.Texts);
        Assert.Contains("using System;", recorder.Texts);
        Assert.Contains("new line", recorder.Texts);
        Assert.Contains("+", recorder.Texts);
        Assert.Contains("-", recorder.Texts);
        Assert.Equal((80f, 20f), TextPosition(recorder, "using System;"));
        Assert.Contains(recorder.Rectangles, r => r == (0f, 0f, 800f, 20f, Colors.HunkHeader));
        Assert.Contains(recorder.Rectangles, r => r == (0f, 40f, 800f, 20f, Colors.DeletedLine));
        Assert.Contains(recorder.Rectangles, r => r == (0f, 60f, 800f, 20f, Colors.AddedLine));
        Assert.Contains(recorder.Rectangles, r => r == (152f, 40f, 6f, 20f, Colors.DeletedWord));
        Assert.Contains(recorder.Rectangles, r => r == (152f, 60f, 6f, 20f, Colors.AddedWord));
    }

    [Fact]
    public void Side_by_side_puts_the_new_text_in_the_right_half()
    {
        var view = Arranged(Sample());
        view.Mode = DiffViewMode.SideBySide;
        var (context, recorder) = CommitGraphRecorder.Create();

        view.PaintForTest(context);

        Assert.Equal((50f, 40f), TextPosition(recorder, "int count = 1;"));
        Assert.Equal((450f, 40f), TextPosition(recorder, "int count = 2;"));
        Assert.Contains((400f, 0f, 400f, 200f), recorder.Lines);
    }

    [Fact]
    public void Only_visible_rows_are_painted_and_the_wheel_moves_them()
    {
        var view = Arranged(Long(100));
        var (before, beforeRecorder) = CommitGraphRecorder.Create();
        view.PaintForTest(before);

        Assert.True(view.MouseWheelForTest(-120));
        var (after, afterRecorder) = CommitGraphRecorder.Create();
        view.PaintForTest(after);

        Assert.Contains("line 9", beforeRecorder.Texts);
        Assert.DoesNotContain("line 10", beforeRecorder.Texts);
        Assert.Equal(60, view.ScrollOffset);
        Assert.Contains("line 12", afterRecorder.Texts);
        Assert.DoesNotContain("line 2", afterRecorder.Texts);
    }

    [Fact]
    public void Keys_scroll_by_row_and_to_either_end()
    {
        var view = Arranged(Long(100));

        Assert.True(view.KeyDownForTest(VkDown));
        Assert.Equal(20, view.ScrollOffset);
        Assert.True(view.KeyDownForTest(VkEnd));
        Assert.Equal(1820, view.ScrollOffset);
        Assert.True(view.KeyDownForTest(VkHome));
        Assert.Equal(0, view.ScrollOffset);
        Assert.False(view.KeyDownForTest(0x41));
    }

    [Fact]
    public void Long_lines_scroll_sideways_within_their_width()
    {
        var wide = Diff(new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Context(1, 1, new string('x', 200))]));
        var view = Arranged(wide, width: 400);
        var (context, _) = CommitGraphRecorder.Create();
        view.PaintForTest(context);

        Assert.True(view.MouseWheelForTest(120, horizontal: true));
        Assert.Equal(48, view.HorizontalOffset);
        Assert.True(view.MouseWheelForTest(-120 * 50, modifiers: KeyModifiers.Shift));
        Assert.Equal(880, view.HorizontalOffset);
        Assert.False(Arranged(Sample()).MouseWheelForTest(120, horizontal: true));
    }

    [Fact]
    public void A_new_diff_scrolls_back_to_the_top()
    {
        var view = Arranged(Long(100));
        view.KeyDownForTest(VkEnd);

        view.Diff = Long(50);

        Assert.Equal(0, view.ScrollOffset);
    }

    [Fact]
    public void Placeholders_explain_missing_binary_and_empty_diffs()
    {
        var empty = Arranged(null);
        empty.EmptyText = "Select a file to see its changes.";
        var binary = Arranged(Sample() with { IsBinary = true, Hunks = [] });
        var renamed = Arranged(Sample() with { Hunks = [], Kind = Darkraise.Git.Log.ChangeKind.Renamed, OldPath = "src/old.cs" });

        Assert.Contains("Select a file to see its changes.", Painted(empty));
        Assert.Contains("Binary file not shown.", Painted(binary));
        Assert.Contains("Renamed from src/old.cs without content changes.", Painted(renamed));
        Assert.Empty(binary.Rows);
    }

    [Fact]
    public void A_truncated_diff_offers_show_anyway()
    {
        var view = Arranged(Sample() with { IsTruncated = true, Hunks = [] });
        var requests = 0;
        view.ShowFullDiffRequested += (_, _) => requests++;

        var texts = Painted(view);
        view.MouseDownForTest(MouseButton.Left, 400, 50);
        view.MouseDownForTest(MouseButton.Left, 10, 10);

        Assert.Contains("This diff is too large to show.", texts);
        Assert.Contains("Show anyway", texts);
        Assert.Equal(1, requests);
    }

    private static FileDiff TooLarge() => Sample() with { IsTruncated = true, Hunks = [] };

    // Sourced puts git's whole message in the placeholder ("Could not read the status: <git's message>").
    private static readonly string LongMessage =
        "Could not read the status: error: bad signature 0x00000000 fatal: index file corrupt "
        + "C:/Users/someone/source/repos/a-repository-with-a-long-name/.git/index";

    private static RecordingDrawingContext PaintWrapped(DiffView view)
    {
        var context = new RecordingDrawingContext { MeasuresWrapping = true };
        view.PaintForTest(context);
        return context;
    }

    [Fact]
    public void A_long_placeholder_message_wraps_inside_the_view()
    {
        var view = Arranged(null, width: 200, height: 300);
        view.EmptyText = LongMessage;

        var text = PaintWrapped(view).Texts.Single(text => text.Text == LongMessage);

        Assert.True(text.WordWrap);
        Assert.True(text.H > view.RowHeight, $"height {text.H}");
        Assert.True(text.X >= 0 && text.X + text.W <= 200, $"x {text.X}, width {text.W}");
        Assert.True(text.Y >= view.RowHeight && text.Y + text.H <= 300, $"y {text.Y}, height {text.H}");
    }

    [Fact]
    public void A_message_taller_than_the_view_is_top_aligned_and_clipped_at_its_bottom()
    {
        var view = Arranged(null, width: 200, height: 80);
        view.EmptyText = string.Concat(Enumerable.Repeat(LongMessage + " ", 5));

        var context = PaintWrapped(view);
        var text = context.Texts.Single(text => text.Text == view.EmptyText);
        var clip = context.Clips[^1];

        Assert.Equal(0, text.VAlign);
        Assert.Equal(view.RowHeight, text.Y);
        Assert.Equal((text.Y, text.Y + text.H), (clip.Y, clip.Y + clip.H));
        Assert.True(clip.Y + clip.H <= 80, $"clip bottom {clip.Y + clip.H}");
    }

    [Fact]
    public void The_too_large_button_sits_below_a_wrapped_message_and_is_hit_where_it_is_painted()
    {
        var view = Arranged(TooLarge(), width: 200, height: 300);
        view.TooLargeText = LongMessage;
        var requests = 0;
        view.ShowFullDiffRequested += (_, _) => requests++;

        var context = PaintWrapped(view);
        var message = context.Texts.Single(text => text.Text == LongMessage);
        var button = context.Texts.Single(text => text.Text == "Show anyway");
        view.MouseDownForTest(MouseButton.Left, 100, (int)(message.Y + message.H) - 2);
        var onText = requests;
        view.MouseDownForTest(MouseButton.Left, (int)(button.X + button.W / 2), (int)(button.Y + button.H / 2));

        Assert.True(message.H > view.RowHeight, $"height {message.H}");
        Assert.True(button.Y >= message.Y + message.H, $"button at {button.Y}, text ends at {message.Y + message.H}");
        Assert.Equal((0, 1), (onText, requests));
    }

    [Fact]
    public void The_too_large_placeholder_uses_the_host_text()
    {
        var view = Arranged(TooLarge());
        var requests = 0;
        view.ShowFullDiffRequested += (_, _) => requests++;

        var defaults = Painted(view);
        view.ClickTooLargeButtonForTest();

        Assert.Equal(new[] { "This diff is too large to show.", "Show anyway" }, defaults);
        Assert.Equal(1, requests);

        var opens = 0;
        view.TooLargeText = "Too big here.";
        view.TooLargeAction = DiffTooLargeAction.OpenExternally;
        view.OpenExternallyText = "Open as patch";
        view.OpenExternally = _ =>
        {
            opens++;
            return Task.CompletedTask;
        };
        var external = Painted(view);
        view.ClickTooLargeButtonForTest();

        Assert.Equal(new[] { "Too big here.", "Open as patch" }, external);
        Assert.Equal((1, 1), (requests, opens));

        view.OpenExternally = null;
        // The button painted before is still the click target until the next paint.
        view.ClickTooLargeButtonForTest();

        Assert.Equal(new[] { "Too big here." }, Painted(view));
        Assert.Equal((1, 1), (requests, opens));
    }

    private const int VkReturn = 0x0D;
    private const int VkSpace = 0x20;

    // The button lives in the placeholder, not in the Tab order: a focused view takes Enter or Space for it.
    [Fact]
    public void A_focused_view_presses_the_too_large_button_with_Enter_or_Space()
    {
        var view = Arranged(TooLarge());
        var requests = 0;
        view.ShowFullDiffRequested += (_, _) => requests++;
        Painted(view);

        Assert.True(view.KeyDownForTest(VkReturn));
        Assert.True(view.KeyDownForTest(VkSpace));
        Assert.Equal(2, requests);

        var opens = 0;
        view.TooLargeAction = DiffTooLargeAction.OpenExternally;
        view.OpenExternally = _ =>
        {
            opens++;
            return Task.CompletedTask;
        };
        Painted(view);

        Assert.True(view.KeyDownForTest(VkReturn));
        Assert.Equal((2, 1), (requests, opens));

        view.OpenExternally = null;
        Painted(view);

        Assert.False(view.KeyDownForTest(VkReturn));
        Assert.Equal((2, 1), (requests, opens));
    }

    [Fact]
    public void Enter_on_a_shown_diff_presses_nothing()
    {
        var view = Arranged(Sample());
        var requests = 0;
        view.ShowFullDiffRequested += (_, _) => requests++;
        Painted(view);

        Assert.False(view.KeyDownForTest(VkReturn));
        Assert.Equal(0, requests);
    }

    // Keyboard focus shows on the button Enter presses, not only around the view.
    [Fact]
    public void The_too_large_button_shows_the_focus_ring_while_focus_is_visible()
    {
        var view = Arranged(TooLarge());
        var focus = ThemeManager.Current.BorderFocus;
        bool Ring(DiffView v) =>
            PaintRecorded(v)
                .Calls.Any(call => call.Method == nameof(IDrawingContext.DrawRoundedRect) && Equals(call.Arguments[5], focus));

        Assert.False(Ring(view));

        view.IsFocusVisible = true;

        Assert.True(Ring(view));
    }

    // An open ends where its handler completes: without a context its continuation runs inside SetResult.
    private static void WithoutSynchronizationContext(Action body)
    {
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            body();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    private static DiffView Openable(List<(TaskCompletionSource Task, CancellationToken Token)> opens)
    {
        var view = Arranged(TooLarge());
        view.TooLargeAction = DiffTooLargeAction.OpenExternally;
        view.OpenExternally = token =>
        {
            var open = new TaskCompletionSource();
            opens.Add((open, token));
            return open.Task;
        };
        return view;
    }

    private static (string Text, Color Color) TooLargeButton(DiffView view)
    {
        var call = PaintRecorded(view).Calls.Last(call => call.Method == nameof(IDrawingContext.DrawText));
        return ((string)call.Arguments[0]!, (Color)call.Arguments[4]!);
    }

    [Fact]
    public void The_open_button_is_busy_while_its_task_runs() =>
        WithoutSynchronizationContext(() =>
        {
            var opens = new List<(TaskCompletionSource Task, CancellationToken Token)>();
            var view = Openable(opens);
            var tokens = ThemeManager.Current;
            Assert.Equal(("Open", tokens.Foreground), TooLargeButton(view));

            view.ClickTooLargeButtonForTest();
            Assert.Equal(("Opening…", tokens.ForegroundMuted), TooLargeButton(view));
            view.ClickTooLargeButtonForTest();
            Assert.Single(opens);

            opens[0].Task.SetResult();
            Assert.Equal(("Open", tokens.Foreground), TooLargeButton(view));

            view.BusyText = "Wait";
            view.ClickTooLargeButtonForTest();
            Assert.Equal(2, opens.Count);
            Assert.Equal("Wait", TooLargeButton(view).Text);
            opens[1].Task.SetException(new IOException("no editor"));
            Assert.Equal("Open", TooLargeButton(view).Text);

            view.OpenExternally = _ => throw new IOException("no editor");
            view.ClickTooLargeButtonForTest();
            Assert.Equal("Open", TooLargeButton(view).Text);
        });

    [Fact]
    public void Replacing_the_diff_cancels_the_open() =>
        WithoutSynchronizationContext(() =>
        {
            var opens = new List<(TaskCompletionSource Task, CancellationToken Token)>();
            var view = Openable(opens);
            Painted(view);
            view.ClickTooLargeButtonForTest();
            Assert.False(opens[0].Token.IsCancellationRequested);

            view.Diff = TooLarge();
            Assert.True(opens[0].Token.IsCancellationRequested);
            Assert.Equal("Open", TooLargeButton(view).Text);

            view.ClickTooLargeButtonForTest();
            Assert.Equal(2, opens.Count);
            opens[0].Task.SetResult();
            Assert.Equal("Opening…", TooLargeButton(view).Text);
            opens[1].Task.SetResult();
            Assert.Equal("Open", TooLargeButton(view).Text);

            view.ClickTooLargeButtonForTest();
            view.Dispose();
            Assert.True(opens[2].Token.IsCancellationRequested);
        });

    [Fact]
    public void Hunk_buttons_raise_their_action()
    {
        var view = Arranged(Sample());
        view.ShowHunkActions = true;
        view.HunkActions = [DiffHunkAction.Stage, DiffHunkAction.Discard];
        var requested = new List<(int, DiffHunkAction)>();
        view.HunkActionRequested += (_, e) => requested.Add((e.HunkIndex, e.Action));

        var texts = Painted(view);
        view.MouseDownForTest(MouseButton.Left, 752, 10);
        view.MouseDownForTest(MouseButton.Left, 666, 10);
        view.MouseDownForTest(MouseButton.Left, 300, 10);

        Assert.Contains("Stage hunk", texts);
        Assert.Contains("Discard hunk", texts);
        Assert.Equal(new[] { (0, DiffHunkAction.Discard), (0, DiffHunkAction.Stage) }, requested);
    }

    [Fact]
    public void Hunk_buttons_stay_hidden_unless_enabled()
    {
        var view = Arranged(Sample());
        view.HunkActions = [DiffHunkAction.Stage];

        Assert.DoesNotContain("Stage hunk", Painted(view));
    }

    [Fact]
    [Trait("Category", "RequiresDesktop")]
    public void A_side_by_side_diff_paints_offscreen()
    {
        var view = new DiffView { Diff = Sample(), Mode = DiffViewMode.SideBySide };
        using var renderer = new OffscreenRenderer(800, 200);

        view.Measure(new Size(800, 200));
        view.ArrangeOverride(new Rectangle(0, 0, 800, 200));
        renderer.Render(view);

        Assert.True(renderer.LastRenderMilliseconds >= 0);
    }

    [Fact]
    public void Hunk_buttons_stop_firing_when_the_diff_is_replaced()
    {
        var view = Arranged(Sample());
        view.ShowHunkActions = true;
        view.HunkActions = [DiffHunkAction.Stage, DiffHunkAction.Discard];
        var requests = 0;
        view.HunkActionRequested += (_, _) => requests++;
        Painted(view);

        view.Diff = Long(5);
        view.MouseDownForTest(MouseButton.Left, 752, 10);

        Assert.Equal(0, requests);
    }

    [Fact]
    public void Hunk_buttons_stop_firing_when_they_are_switched_off_or_replaced()
    {
        var off = Arranged(Sample());
        off.ShowHunkActions = true;
        off.HunkActions = [DiffHunkAction.Stage, DiffHunkAction.Discard];
        var replaced = Arranged(Sample());
        replaced.ShowHunkActions = true;
        replaced.HunkActions = [DiffHunkAction.Stage, DiffHunkAction.Discard];
        var requests = 0;
        off.HunkActionRequested += (_, _) => requests++;
        replaced.HunkActionRequested += (_, _) => requests++;
        Painted(off);
        Painted(replaced);

        off.ShowHunkActions = false;
        replaced.HunkActions = [DiffHunkAction.Discard];
        off.MouseDownForTest(MouseButton.Left, 752, 10);
        replaced.MouseDownForTest(MouseButton.Left, 666, 10);

        Assert.Equal(0, requests);
    }

    [Fact]
    public void Show_anyway_stops_firing_when_the_diff_is_replaced()
    {
        var view = Arranged(Sample() with { IsTruncated = true, Hunks = [] });
        var requests = 0;
        view.ShowFullDiffRequested += (_, _) => requests++;
        Painted(view);

        view.Diff = Sample();
        view.MouseDownForTest(MouseButton.Left, 400, 50);

        Assert.Equal(0, requests);
    }

    [Fact]
    public void A_placeholder_in_a_short_view_has_no_scrollbar_to_grab_or_wheel()
    {
        var view = Arranged(Sample() with { IsBinary = true, Hunks = [] }, height: 60);

        view.MouseDownForTest(MouseButton.Left, 790, 55);
        view.MouseUpForTest(MouseButton.Left, 790, 55);

        Assert.Equal(0, view.ScrollOffset);
        Assert.False(view.MouseWheelForTest(-120));
        Assert.Equal(0, view.ScrollOffset);
    }

    private static DiffView LongLine(int width, DiffViewMode mode)
    {
        var wide = Diff(new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Context(1, 1, new string('x', 200))]));
        var view = Arranged(wide, width: width);
        view.Mode = mode;
        Painted(view);
        view.MouseWheelForTest(-120 * 50, modifiers: KeyModifiers.Shift);
        return view;
    }

    [Fact]
    public void A_wider_view_pulls_the_horizontal_offset_back_in_range()
    {
        var view = LongLine(400, DiffViewMode.Unified);
        Assert.Equal(880, view.HorizontalOffset);

        view.ArrangeOverride(new Rectangle(0, 0, 1000, 200));
        Painted(view);

        Assert.Equal(280, view.HorizontalOffset);
    }

    [Fact]
    public void Switching_to_unified_pulls_the_horizontal_offset_back_in_range()
    {
        var view = LongLine(400, DiffViewMode.SideBySide);
        Assert.Equal(1050, view.HorizontalOffset);

        view.Mode = DiffViewMode.Unified;
        Painted(view);

        Assert.Equal(880, view.HorizontalOffset);
    }

    private static DiffView Padded(int width, int height)
    {
        var view = new DiffView
        {
            Diff = Sample(),
            Palette = () => Colors,
            AllowLineSelection = true,
            ShiftDown = () => false,
            Padding = new Padding(10, 20),
        };
        view.ArrangeOverride(new Rectangle(0, 0, width, height));
        return view;
    }

    [Fact]
    public void Padding_shifts_painted_rows_and_clicks_together()
    {
        var view = Padded(400, 240);
        var (context, recorder) = CommitGraphRecorder.Create();

        view.PaintForTest(context);
        view.MouseDownForTest(MouseButton.Left, 50, 65);
        view.MouseUpForTest(MouseButton.Left, 50, 65);

        Assert.Contains(recorder.Rectangles, r => r == (10f, 60f, 380f, 20f, Colors.DeletedLine));
        Assert.Equal([new DiffLineRef(0, 1)], view.SelectedLines);
    }

    [Fact]
    public void A_click_in_the_padding_selects_nothing()
    {
        var view = Padded(400, 240);

        view.MouseDownForTest(MouseButton.Left, 50, 10);
        view.MouseUpForTest(MouseButton.Left, 50, 10);

        Assert.Empty(view.SelectedLines);
    }

    [Fact]
    public void Padding_moves_the_scrollbar_track_with_the_content()
    {
        var inside = Arranged(Long(100), width: 400, height: 220);
        inside.Padding = new Padding(10);
        var beside = Arranged(Long(100), width: 400, height: 220);
        beside.Padding = new Padding(10);

        inside.MouseDownForTest(MouseButton.Left, 383, 205);
        inside.MouseUpForTest(MouseButton.Left, 383, 205);
        beside.MouseDownForTest(MouseButton.Left, 395, 205);
        beside.MouseUpForTest(MouseButton.Left, 395, 205);

        Assert.True(inside.ScrollOffset > 0);
        Assert.Equal(0, beside.ScrollOffset);
    }

    [Fact]
    public void Padding_shrinks_the_scrollable_viewport()
    {
        var view = Arranged(Long(100), width: 400, height: 220);
        view.Padding = new Padding(10);

        view.KeyDownForTest(VkEnd);

        Assert.Equal(1820, view.ScrollOffset);
    }

    private static DiffView WithTwoSelectedLines(int width)
    {
        var view = Arranged(Sample(), width: width);
        view.AllowLineSelection = true;
        view.ShiftDown = () => false;
        view.ShowHunkActions = true;
        view.HunkActions = [DiffHunkAction.Stage, DiffHunkAction.Discard];
        view.MouseDownForTest(MouseButton.Left, 50, 50);
        view.MouseUpForTest(MouseButton.Left, 50, 50);
        view.ShiftDown = () => true;
        view.MouseDownForTest(MouseButton.Left, 50, 70);
        view.MouseUpForTest(MouseButton.Left, 50, 70);
        return view;
    }

    private static CommitGraphRecorder PaintRecorded(DiffView view)
    {
        var (context, recorder) = CommitGraphRecorder.Create();
        view.PaintForTest(context);
        return recorder;
    }

    [Fact]
    public void A_narrow_header_shows_the_short_labels_instead_of_the_selected_line_labels()
    {
        var recorder = PaintRecorded(WithTwoSelectedLines(300));

        Assert.Contains("Stage hunk", recorder.Texts);
        Assert.Contains("Discard hunk", recorder.Texts);
        Assert.DoesNotContain("Stage 2 selected lines", recorder.Texts);
    }

    [Fact]
    public void A_very_narrow_header_keeps_the_first_buttons_that_fit()
    {
        var recorder = PaintRecorded(WithTwoSelectedLines(100));

        var buttonXs = recorder
            .Calls.Where(call => call.Method == nameof(IDrawingContext.FillRoundedRectWithBorder))
            .Select(call => (float)call.Arguments[0]!)
            .ToArray();
        Assert.Contains("Stage hunk", recorder.Texts);
        Assert.DoesNotContain("Discard hunk", recorder.Texts);
        Assert.All(buttonXs, x => Assert.True(x >= 0f));
    }

    [Fact]
    public void A_header_that_fits_keeps_the_selected_line_labels()
    {
        var recorder = PaintRecorded(WithTwoSelectedLines(800));

        Assert.Contains("Stage 2 selected lines", recorder.Texts);
        Assert.Contains("Discard 2 selected lines", recorder.Texts);
    }

    // Twice the width for the East Asian Wide and Fullwidth blocks the tests draw from, per code point.
    private static float WideAwareWidth(string text)
    {
        var width = 0f;
        foreach (var rune in text.EnumerateRunes())
            width += IsWide(rune.Value) ? 12f : 6f;
        return width;
    }

    private static bool IsWide(int codePoint) =>
        codePoint
            is >= 0x1100
                and <= 0x115F
                or >= 0x2E80
                and <= 0x303E
                or >= 0x3041
                and <= 0x33FF
                or >= 0x3400
                and <= 0x4DBF
                or >= 0x4E00
                and <= 0x9FFF
                or >= 0xA000
                and <= 0xA4CF
                or >= 0xAC00
                and <= 0xD7A3
                or >= 0xF900
                and <= 0xFAFF
                or >= 0xFE30
                and <= 0xFE4F
                or >= 0xFF00
                and <= 0xFF60
                or >= 0xFFE0
                and <= 0xFFE6
                or >= 0x1F300
                and <= 0x1F64F
                or >= 0x1F900
                and <= 0x1F9FF
                or >= 0x20000
                and <= 0x2FFFD
                or >= 0x30000
                and <= 0x3FFFD;

    private static (IDrawingContext Context, CommitGraphRecorder Recorder) WideRecorder()
    {
        var (context, recorder) = CommitGraphRecorder.Create();
        recorder.TextWidth = WideAwareWidth;
        return (context, recorder);
    }

    [Fact]
    public void Wide_characters_are_not_clipped_to_the_single_width_estimate()
    {
        var wide = Diff(new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Context(1, 1, "界界界界")]));
        var view = Arranged(wide);
        var (context, recorder) = WideRecorder();

        view.PaintForTest(context);

        var call = recorder.Calls.First(call =>
            call.Method == nameof(IDrawingContext.DrawText) && (string)call.Arguments[0]! == "界界界界"
        );
        Assert.True((float)call.Arguments[7]! >= 48f);
    }

    [Fact]
    public void The_horizontal_range_follows_the_measured_width_of_the_widest_line()
    {
        var wide = Diff(new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Context(1, 1, new string('界', 100))]));
        var view = Arranged(wide, width: 400);
        var (context, _) = WideRecorder();
        view.PaintForTest(context);

        view.MouseWheelForTest(-120 * 50, modifiers: KeyModifiers.Shift);

        Assert.Equal(880, view.HorizontalOffset);
    }

    [Fact]
    public void An_intra_line_highlight_starts_after_the_measured_prefix()
    {
        var diff = Diff(new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Deleted(1, "界界a"), Added(1, "界界b")]));
        var view = Arranged(diff);
        var (context, recorder) = WideRecorder();

        view.PaintForTest(context);

        Assert.Contains(recorder.Rectangles, r => r == (104f, 20f, 6f, 20f, Colors.DeletedWord));
        Assert.Contains(recorder.Rectangles, r => r == (104f, 40f, 6f, 20f, Colors.AddedWord));
    }

    [Fact]
    public void An_empty_empty_text_paints_no_visible_text()
    {
        var view = Arranged(null);
        view.EmptyText = "shown";
        var withText = Painted(view);

        view.EmptyText = "";

        Assert.Contains("shown", withText);
        Assert.All(Painted(view), text => Assert.Equal("", text));
    }

    private static IReadOnlyList<string> Painted(DiffView view)
    {
        var (context, recorder) = CommitGraphRecorder.Create();
        view.PaintForTest(context);
        return recorder.Texts;
    }
}
