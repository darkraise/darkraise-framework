using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.MergeResolutionTests;
using static Darkraise.Win32UI.Tests.MergeViewTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class MergeViewInputTests
{
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkUp = 0x26;
    private const int VkNext = 0x22;
    private const int VkPrior = 0x21;
    private const int VkN = 0x4E;
    private const int VkP = 0x50;

    public MergeViewInputTests() => ThemeManager.Initialize();

    [Fact]
    public void A_button_under_the_caption_row_does_not_resolve_its_conflict()
    {
        var view = Arranged(Long(), height: 200);
        view.MouseWheelForTest(-16);
        var (context, recorder) = CommitGraphRecorder.Create();
        view.PaintForTest(context);
        var button = recorder.Calls.First(call =>
            call.Method == nameof(IDrawingContext.DrawText) && (string)call.Arguments[0]! == "Ours + theirs"
        );
        var x = (int)(float)button.Arguments[5]! + 2;
        var offset = view.ScrollOffset;

        view.MouseDownForTest(MouseButton.Left, x, 16);
        var underCaption = view.Choices[1];
        view.MouseDownForTest(MouseButton.Left, x, 25);

        Assert.Equal(608, offset);
        Assert.Null(underCaption);
        Assert.Equal(ConflictChoice.OursThenTheirs, view.Choices[1]);
    }

    // Buttons are hit-tested where the last paint put them.
    private static void Paint(MergeView view)
    {
        var (context, _) = CommitGraphRecorder.Create();
        view.PaintForTest(context);
    }

    [Fact]
    public void A_choice_button_resolves_its_conflict_and_makes_it_current()
    {
        var view = Arranged(Sample());
        Paint(view);

        // Conflict 1's header is row 1 (y 40); its Theirs button spans x 304-356 (6 px per character, 600 px wide).
        view.MouseDownForTest(MouseButton.Left, 310, 45);
        Paint(view);
        // With conflict 1's two result rows added, conflict 2's header is row 7 (y 160); Ours spans x 260-300.
        view.MouseDownForTest(MouseButton.Left, 265, 165);

        Assert.Equal(ConflictChoice.Theirs, view.Choices[1]);
        Assert.Equal(ConflictChoice.Ours, view.Choices[3]);
        Assert.Equal(1, view.CurrentConflict);
        Assert.Equal(0, view.UnresolvedCount);
    }

    [Fact]
    public void A_click_on_a_conflict_row_makes_it_current()
    {
        var view = Arranged(Sample());
        Paint(view);

        view.MouseDownForTest(MouseButton.Left, 100, 145);
        var afterSides = view.CurrentConflict;
        view.MouseDownForTest(MouseButton.Left, 100, 25);
        view.MouseDownForTest(MouseButton.Right, 100, 45);

        Assert.Equal(1, afterSides);
        Assert.Equal(1, view.CurrentConflict);
        Assert.Equal([null, null, null, null, null], view.Choices);
    }

    [Fact]
    public void N_and_p_move_between_conflicts_and_other_keys_scroll()
    {
        var view = Arranged(Long(), height: 200);

        Assert.True(view.KeyDownForTest(VkN));
        var next = (view.CurrentConflict, view.ScrollOffset);
        Assert.True(view.KeyDownForTest(VkP));
        var previous = (view.CurrentConflict, view.ScrollOffset);
        Assert.True(view.KeyDownForTest(VkUp));
        var up = view.ScrollOffset;
        Assert.True(view.KeyDownForTest(VkHome));
        var home = view.ScrollOffset;
        Assert.True(view.KeyDownForTest(VkNext));
        var page = view.ScrollOffset;
        Assert.True(view.KeyDownForTest(VkEnd));

        Assert.Equal((1, 1100), next);
        Assert.Equal((0, 600), previous);
        Assert.Equal(580, up);
        Assert.Equal(0, home);
        Assert.Equal(160, page);
        Assert.Equal(1100, view.ScrollOffset);
        Assert.False(view.KeyDownForTest(0x41));
        Assert.False(Arranged(null).KeyDownForTest(VkN));
    }

    [Fact]
    public void The_wheel_scrolls_three_rows_a_notch_only_when_rows_overflow()
    {
        var view = Arranged(Long(), height: 200);

        Assert.True(view.MouseWheelForTest(-120));
        var down = view.ScrollOffset;
        Assert.True(view.MouseWheelForTest(120 * 100));

        Assert.Equal(660, down);
        Assert.Equal(0, view.ScrollOffset);
        Assert.False(Arranged(Sample()).MouseWheelForTest(-120));
    }

    [Fact]
    public void Page_keys_move_by_a_page_of_rows()
    {
        var view = Arranged(Long(), height: 200);

        Assert.True(view.KeyDownForTest(VkNext));
        var down = view.ScrollOffset;
        Assert.True(view.KeyDownForTest(VkPrior));

        Assert.Equal(760, down);
        Assert.Equal(600, view.ScrollOffset);
    }

    [Fact]
    public void A_horizontal_wheel_is_left_to_an_outer_scroller()
    {
        var view = Arranged(Long(), height: 200);

        Assert.False(view.MouseWheelForTest(-120, horizontal: true));
        Assert.Equal(600, view.ScrollOffset);
    }

    [Fact]
    public void The_scrollbar_drags_until_the_capture_is_lost()
    {
        // A 600 x 200 view: the track is x 586-600 below the caption row, and at offset 0 its thumb sits at the top.
        var view = Arranged(Long(), height: 200);
        view.KeyDownForTest(VkHome);

        view.MouseDownForTest(MouseButton.Left, 593, 150);
        var pressed = view.ScrollOffset;
        view.MouseMoveForTest(593, 170);
        var dragged = view.ScrollOffset;
        view.OnMouseCaptureLost();
        view.MouseMoveForTest(593, 60);

        Assert.True(pressed > 0);
        Assert.True(dragged > pressed);
        Assert.Equal(dragged, view.ScrollOffset);
    }

    // Padding 10 on a 600 x 200 view: the content box is 580 x 180 at (10, 10), so the caption row spans y 10-30, the
    // rows start at y 30, the rows' viewport is 160 tall and the track is x 576-590.
    private static MergeView Padded(ConflictDocument document)
    {
        var view = Arranged(document, height: 200);
        view.Padding = new Padding(10);
        view.KeyDownForTest(VkHome);
        return view;
    }

    [Fact]
    public void Padding_shrinks_the_scrollable_viewport()
    {
        var view = Padded(Long());

        view.KeyDownForTest(VkEnd);

        // 65 rows of 20 px (the caption row included) in a 180 px content box.
        Assert.Equal(1300 - 180, view.ScrollOffset);
    }

    [Fact]
    public void Padding_moves_the_scrollbar_track_with_the_content()
    {
        var inside = Padded(Long());
        var beside = Padded(Long());

        inside.MouseDownForTest(MouseButton.Left, 583, 150);
        inside.MouseUpForTest(MouseButton.Left, 583, 150);
        beside.MouseDownForTest(MouseButton.Left, 595, 150);
        beside.MouseUpForTest(MouseButton.Left, 595, 150);

        Assert.True(inside.ScrollOffset > 0);
        Assert.Equal(0, beside.ScrollOffset);
    }

    [Fact]
    public void Padding_moves_row_clicks_onto_the_painted_rows()
    {
        var view = Arranged(Sample());
        view.Padding = new Padding(10);

        // Row 6, a row of conflict 1, is painted at y 150-170; measured from the outer edge, y 165 would be row 7 ("e").
        view.MouseDownForTest(MouseButton.Left, 100, 165);

        Assert.Equal(1, view.CurrentConflict);
    }

    [Fact]
    public void With_padding_a_button_under_the_caption_row_does_not_resolve_its_conflict()
    {
        var view = Arranged(Long(), height: 200);
        view.Padding = new Padding(10);
        view.MouseWheelForTest(-16);
        var (context, recorder) = CommitGraphRecorder.Create();
        view.PaintForTest(context);
        var button = recorder.Calls.First(call =>
            call.Method == nameof(IDrawingContext.DrawText) && (string)call.Arguments[0]! == "Ours + theirs"
        );
        var x = (int)(float)button.Arguments[5]! + 2;

        // The padded caption row spans y 10-30; the header's buttons sit just below it, around y 24-40.
        view.MouseDownForTest(MouseButton.Left, x, 26);
        var underCaption = view.Choices[1];
        view.MouseDownForTest(MouseButton.Left, x, 33);

        Assert.Null(underCaption);
        Assert.Equal(ConflictChoice.OursThenTheirs, view.Choices[1]);
    }

    [Fact]
    public void With_padding_a_press_beside_the_rows_selects_nothing()
    {
        var view = Arranged(Sample());
        view.Padding = new Padding(10);
        var before = view.CurrentConflict;
        Assert.NotEqual(1, before);

        // Row 6, a row of conflict 1, is painted at y 150-170; x 5 is in the left Padding band.
        view.MouseDownForTest(MouseButton.Left, 5, 160);

        Assert.Equal(before, view.CurrentConflict);
    }

    [Fact]
    public void With_padding_a_press_in_the_right_band_selects_nothing()
    {
        var view = Arranged(Sample());
        view.Padding = new Padding(10);
        var before = view.CurrentConflict;
        Assert.NotEqual(1, before);

        // Row 6, a row of conflict 1, is painted at y 150-170; the content box ends at x 590, so x 595 is in the right Padding band.
        view.MouseDownForTest(MouseButton.Left, 595, 160);

        Assert.Equal(before, view.CurrentConflict);
    }

    [Fact]
    public void With_padding_a_press_in_the_bottom_band_selects_nothing()
    {
        var view = Padded(Long());
        view.MouseWheelForTest(-120 * 18);
        var before = view.CurrentConflict;

        // Scrolled to 1080, the rows' viewport ends at y 190 and the next row is conflict 1's header; y 195 is in the bottom Padding band.
        view.MouseDownForTest(MouseButton.Left, 100, 195);

        Assert.Equal(1080, view.ScrollOffset);
        Assert.Equal(0, before);
        Assert.Equal(before, view.CurrentConflict);
    }

    [Fact]
    public void An_unbounded_measure_with_padding_leaves_room_for_every_row()
    {
        var view = Arranged(Long());
        view.Padding = new Padding(10);

        var desired = view.MeasureOverride(new Size(600, int.MaxValue));
        view.ArrangeOverride(new Rectangle(0, 0, 600, desired.Height));
        view.KeyDownForTest(VkEnd);

        Assert.True(desired.Height >= view.ContentHeight + 20);
        Assert.Equal(0, view.ScrollOffset);
    }

    [Fact]
    public void A_right_button_release_does_not_end_a_left_scrollbar_drag()
    {
        var view = Arranged(Long(), height: 200);
        view.KeyDownForTest(VkHome);

        view.MouseDownForTest(MouseButton.Left, 593, 150);
        var pressed = view.ScrollOffset;
        view.MouseUpForTest(MouseButton.Right, 593, 150);
        view.MouseMoveForTest(593, 170);

        Assert.True(view.ScrollOffset > pressed);
    }
}
