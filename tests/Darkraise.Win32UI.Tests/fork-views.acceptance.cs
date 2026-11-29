using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.MergeResolutionTests;

namespace Darkraise.Win32UI.Tests;

// Acceptance tests for the Fork views design (F13 half), written from the spec's acceptance statements A5 and A6.
// Sample(): a | conflict 0 (ours b1; base b0; theirs b2,b3) | c | conflict 1 (ours none; base d0; theirs d2) | e
[Collection("ThemeManager")]
public class ForkViewsMergePanesAcceptanceTests
{
    private const string Marker = "--- Merge Conflict ---";

    public ForkViewsMergePanesAcceptanceTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static MergePanes Panes(ConflictDocument document)
    {
        var panes = new MergePanes { Document = document };
        panes.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(panes);
        panes.Measure(new Size(1200, 700));
        panes.ArrangeOverride(new Rectangle(0, 0, 1200, 700));
        return panes;
    }

    [Fact]
    public async Task A5_ticking_one_side_gives_Ours_or_Theirs()
    {
        var panes = Panes(Sample());

        await panes.ToggleTickAsync(0, theirs: false);
        await panes.ToggleTickAsync(1, theirs: true);

        Assert.Equal([ConflictChoice.Ours, ConflictChoice.Theirs], panes.Choices);
    }

    [Fact]
    public async Task A5_ticking_ours_then_theirs_gives_OursThenTheirs()
    {
        var panes = Panes(Sample());

        await panes.ToggleTickAsync(0, theirs: false);
        await panes.ToggleTickAsync(0, theirs: true);

        Assert.Equal(ConflictChoice.OursThenTheirs, panes.Choices[0]);
        Assert.Equal(
            "a\nb1\nb2\nb3\nc\n",
            panes.ResultPane.Code[..panes.ResultPane.Code.IndexOf(Marker, StringComparison.Ordinal)]
        );
    }

    [Fact]
    public async Task A5_ticking_theirs_then_ours_gives_TheirsThenOurs()
    {
        var panes = Panes(Sample());

        await panes.ToggleTickAsync(0, theirs: true);
        await panes.ToggleTickAsync(0, theirs: false);

        Assert.Equal(ConflictChoice.TheirsThenOurs, panes.Choices[0]);
        Assert.StartsWith("a\nb2\nb3\nb1\nc\n", panes.ResultPane.Code);
    }

    [Fact]
    public void A5_the_context_menu_sets_Base()
    {
        var panes = Panes(Sample());

        var item = Assert.Single(
            panes.ConflictMenu(0),
            i => i.Text?.Contains("base", StringComparison.OrdinalIgnoreCase) == true
        );
        item.Command!.Execute(null);

        Assert.Equal(ConflictChoice.Base, panes.Choices[0]);
        Assert.StartsWith("a\nb0\nc\n", panes.ResultPane.Code);
    }

    [Fact]
    public void A5_typing_inside_a_region_makes_it_Custom()
    {
        var panes = Panes(Sample());
        panes.Choose(0, ConflictChoice.Ours);
        panes.Choose(1, ConflictChoice.Theirs);

        panes.ResultPane.GoToPosition(1, 1);
        panes.ResultPane.OnChar('x');

        Assert.Equal(ConflictChoice.Custom, panes.Choices[0]);
        Assert.Equal(ConflictChoice.Theirs, panes.Choices[1]);
        Assert.Contains("bx1", panes.ResultPane.Code);
    }

    [Fact]
    public void A5_typing_across_a_region_edge_makes_it_Custom()
    {
        var panes = Panes(Sample());
        panes.Choose(0, ConflictChoice.Ours);
        panes.Choose(1, ConflictChoice.Theirs);

        // From the end of "a" (outside) into "b1" (inside region 0).
        panes.ResultPane.Select(0, 1, 1, 1);
        panes.ResultPane.OnChar('z');

        Assert.Equal(ConflictChoice.Custom, panes.Choices[0]);
        Assert.Equal(ConflictChoice.Theirs, panes.Choices[1]);
    }

    [Fact]
    public void A5_an_edit_outside_the_regions_leaves_every_choice()
    {
        var panes = Panes(Sample());
        panes.Choose(0, ConflictChoice.Ours);
        panes.Choose(1, ConflictChoice.Base);
        var before = panes.Choices.ToArray();

        panes.ResultPane.GoToPosition(0, 1);
        panes.ResultPane.OnChar('q');
        panes.ResultPane.GoToPosition(2, 1);
        panes.ResultPane.OnChar('w');

        Assert.Equal(before, panes.Choices);
        Assert.Contains("aq", panes.ResultPane.Code);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A5_without_typing_ResultText_equals_MergeView_BuildResult(string lineEnding)
    {
        ConflictChoice[] choices =
        [
            ConflictChoice.Ours,
            ConflictChoice.Theirs,
            ConflictChoice.OursThenTheirs,
            ConflictChoice.TheirsThenOurs,
            ConflictChoice.Base,
        ];
        foreach (var first in choices)
        foreach (var second in choices)
        {
            var panes = Panes(Sample(lineEnding));
            var view = new MergeView { Document = Sample(lineEnding) };
            panes.Choose(0, first);
            panes.Choose(1, second);
            // MergeView counts every region, MergePanes only the conflicts.
            view.Choose(1, first);
            view.Choose(3, second);

            Assert.Equal(view.BuildResult(), panes.ResultText);
        }
    }
}

[Collection("ThemeManager")]
public class ForkViewsTimelineStripAcceptanceTests
{
    private const int VkLeft = 0x25,
        VkRight = 0x27;

    public ForkViewsTimelineStripAcceptanceTests() => ThemeManager.Initialize();

    private static DateTimeOffset Day(int year, int month, int day) => new(year, month, day, 12, 0, 0, TimeSpan.Zero);

    private static TimelineStrip Strip(params DateTimeOffset[] items)
    {
        var strip = new TimelineStrip { Items = items };
        strip.IsVisualNode = true;
        strip.Measure(new Size(600, 100));
        strip.ArrangeOverride(new Rectangle(0, 0, 600, strip.Height));
        return strip;
    }

    [Fact]
    public void A6_a_click_selects_the_nearest_item_and_raises_SelectionChanged()
    {
        var strip = Strip(Day(2026, 1, 10), Day(2026, 3, 1), Day(2026, 6, 20));
        strip.SelectedIndex = 0;
        var raised = 0;
        strip.SelectionChanged += (_, _) => raised++;

        // A few pixels off the second item's tick, much nearer to it than to any other.
        int x = strip.TickLayout[1].X + 3;
        strip.OnMouseDown(MouseButton.Left, x, strip.Height / 2);
        strip.OnMouseUp(MouseButton.Left, x, strip.Height / 2);

        Assert.Equal(1, strip.SelectedIndex);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void A6_Left_and_Right_move_the_selection_and_raise_SelectionChanged()
    {
        var strip = Strip(Day(2026, 1, 10), Day(2026, 3, 1), Day(2026, 6, 20));
        strip.SelectedIndex = 1;
        var raised = 0;
        strip.SelectionChanged += (_, _) => raised++;

        strip.OnKeyDown(VkRight);
        var afterRight = strip.SelectedIndex;
        strip.OnKeyDown(VkLeft);
        strip.OnKeyDown(VkLeft);

        Assert.Equal(2, afterRight);
        Assert.Equal(0, strip.SelectedIndex);
        Assert.Equal(3, raised);
    }

    [Fact]
    public void A6_ticks_closer_than_two_pixels_merge_into_one()
    {
        // Two years across 600 px: 30 minutes apart is far under 2 px.
        var strip = Strip(Day(2024, 6, 1), Day(2026, 6, 1), Day(2026, 6, 1).AddMinutes(30));

        Assert.Equal(2, strip.TickLayout.Count);
        Assert.True(strip.TickLayout[1].Height > strip.TickLayout[0].Height);
    }

    [Fact]
    public void A6_ticks_well_over_two_pixels_apart_stay_separate()
    {
        var strip = Strip(Day(2024, 6, 1), Day(2024, 8, 1), Day(2026, 6, 1));

        Assert.Equal(3, strip.TickLayout.Count);
    }

    [Fact]
    public void A6_a_single_item_spans_at_least_one_month()
    {
        // With a zero-width axis both would sit at one edge and merge; a month axis keeps them apart in the middle.
        var strip = Strip(Day(2026, 5, 1), Day(2026, 5, 29));

        Assert.Equal(2, strip.TickLayout.Count);
        Assert.True(strip.TickLayout[1].X - strip.TickLayout[0].X > 400);

        var single = Strip(Day(2026, 5, 16));
        var tick = Assert.Single(single.TickLayout);
        Assert.InRange(tick.X, 200, 400);
    }
}
