using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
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
}
