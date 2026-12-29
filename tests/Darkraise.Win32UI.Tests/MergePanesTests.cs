using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.MergeResolutionTests;

namespace Darkraise.Win32UI.Tests;

// Sample(): a | conflict 0 (ours b1; base b0; theirs b2,b3) | c | conflict 1 (ours none; base d0; theirs d2) | e
[Collection("ThemeManager")]
public class MergePanesTests
{
    private const string Marker = "--- Merge Conflict ---";

    public MergePanesTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    internal static MergePanes Panes(ConflictDocument? document = null)
    {
        var panes = new MergePanes { Palette = () => MergeViewTests.Colors, Document = document ?? Sample() };
        panes.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(panes);
        panes.Measure(new Size(1200, 700));
        panes.ArrangeOverride(new Rectangle(0, 0, 1200, 700));
        return panes;
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }

    private static (int X, int Y) Absolute(Control control)
    {
        var (x, y) = (0, 0);
        for (var c = control; c is not null; c = c.Parent)
            (x, y) = (x + c.X, y + c.Y);
        return (x, y);
    }

    [Fact]
    public void TheirsLeft_OursRight_ReadOnly_OverAnEditableResult()
    {
        var panes = Panes();

        Assert.Equal("a\nb2\nb3\nc\nd2\ne", panes.TheirsPane.Code);
        Assert.Equal("a\nb1\nc\ne", panes.OursPane.Code);
        Assert.Equal($"a\n{Marker}\nc\n{Marker}\ne", panes.ResultPane.Code);
        Assert.True(panes.TheirsPane.ReadOnly && panes.OursPane.ReadOnly);
        Assert.False(panes.ResultPane.ReadOnly);
        Assert.True(Absolute(panes.TheirsPane).X < Absolute(panes.OursPane).X);
        Assert.True(Absolute(panes.ResultPane).Y > Absolute(panes.TheirsPane).Y);
        Assert.Equal([(1, 2), (4, 1)], panes.TheirsLines);
        Assert.Equal([(1, 1), (3, 0)], panes.OursLines);
        Assert.Equal((2, 2), (panes.ConflictCount, panes.UnresolvedCount));
    }

    [Theory]
    [InlineData(true, ConflictChoice.Theirs, "a\nb2\nb3\nc\n")]
    [InlineData(false, ConflictChoice.Ours, "a\nb1\nc\n")]
    public async Task OneTick_ChoosesThatSide_AndRewritesTheRegion(bool theirs, ConflictChoice expected, string head)
    {
        var panes = Panes();
        var raised = 0;
        panes.ChoicesChanged += (_, _) => raised++;

        await panes.ToggleTickAsync(0, theirs);

        Assert.Equal(expected, panes.Choices[0]);
        Assert.StartsWith(head, panes.ResultPane.Code);
        Assert.Equal(1, panes.UnresolvedCount);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task BothTicks_InTickOrder_GiveTheMatchingThenChoice()
    {
        var oursFirst = Panes();
        await oursFirst.ToggleTickAsync(0, theirs: false);
        await oursFirst.ToggleTickAsync(0, theirs: true);
        var theirsFirst = Panes();
        await theirsFirst.ToggleTickAsync(0, theirs: true);
        await theirsFirst.ToggleTickAsync(0, theirs: false);

        Assert.Equal(ConflictChoice.OursThenTheirs, oursFirst.Choices[0]);
        Assert.StartsWith("a\nb1\nb2\nb3\nc\n", oursFirst.ResultPane.Code);
        Assert.Equal(ConflictChoice.TheirsThenOurs, theirsFirst.Choices[0]);
    }

    [Fact]
    public async Task UntickingOneOfTwo_LeavesTheOther_AndUntickingTheLastClears()
    {
        var panes = Panes();
        await panes.ToggleTickAsync(0, theirs: false);
        await panes.ToggleTickAsync(0, theirs: true);

        await panes.ToggleTickAsync(0, theirs: false);
        var left = panes.Choices[0];
        await panes.ToggleTickAsync(0, theirs: true);

        Assert.Equal(ConflictChoice.Theirs, left);
        Assert.Null(panes.Choices[0]);
        Assert.StartsWith($"a\n{Marker}\nc\n", panes.ResultPane.Code);
    }

    [Fact]
    public void TheGutterTicks_FollowTheChoice_AndBaseShowsNone()
    {
        var panes = Panes();

        panes.Choose(0, ConflictChoice.OursThenTheirs);
        panes.Choose(1, ConflictChoice.Base);

        Assert.Equal(GutterMarker.Ticked, panes.TheirsPane.GutterMarkers!(panes.TheirsLines[0].Start));
        Assert.Equal(GutterMarker.Ticked, panes.OursPane.GutterMarkers!(panes.OursLines[0].Start));
        Assert.Equal(GutterMarker.Unticked, panes.TheirsPane.GutterMarkers!(panes.TheirsLines[1].Start));
        Assert.Equal(GutterMarker.Unticked, panes.OursPane.GutterMarkers!(panes.OursLines[1].Start));
        Assert.Equal(GutterMarker.None, panes.TheirsPane.GutterMarkers!(0));
        Assert.Contains("d0", panes.ResultPane.Code.Split('\n'));
    }

    [Fact]
    public void ClickingATheirsGutterTick_TicksTheirs()
    {
        var panes = Panes();
        var rect = panes.TheirsPane.GutterMarkerRect(panes.TheirsLines[0].Start)!.Value;

        panes.TheirsPane.OnMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        panes.TheirsPane.OnMouseUp(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal(ConflictChoice.Theirs, panes.Choices[0]);
    }

    [Fact]
    public async Task TheHeaderTick_IsTriState_AndTicksOrUnticksThatSideEverywhere()
    {
        var panes = Panes();
        var none = (panes.TheirsHeaderTick.IsChecked, panes.TheirsHeaderTick.IsIndeterminate);
        await panes.ToggleTickAsync(0, theirs: true);
        var some = panes.TheirsHeaderTick.IsIndeterminate;

        await panes.ToggleAllAsync(theirs: true);
        var all = (panes.TheirsHeaderTick.IsChecked, panes.TheirsHeaderTick.IsIndeterminate, panes.Choices.ToArray());
        await panes.ToggleAllAsync(theirs: true);

        Assert.Equal((false, false), none);
        Assert.True(some);
        Assert.Equal((true, false), (all.IsChecked, all.IsIndeterminate));
        Assert.Equal([ConflictChoice.Theirs, ConflictChoice.Theirs], all.Item3);
        Assert.Equal([null, null], panes.Choices);
    }

    [Fact]
    public async Task ATickOnACustomRegion_AsksFirst_AndKeepsTheTypedTextOnNo()
    {
        var panes = Panes();
        panes.Choose(0, ConflictChoice.Ours);
        panes.ResultPane.ReplaceLines(1, 1, ["typed"]);
        var answers = new Queue<bool>([false, true]);
        var asked = 0;
        panes.ConfirmReplace = _ =>
        {
            asked++;
            return Task.FromResult(answers.Dequeue());
        };

        await panes.ToggleTickAsync(0, theirs: true);
        var afterNo = (panes.Choices[0], panes.ResultPane.Code);
        await panes.ToggleTickAsync(0, theirs: true);

        Assert.Equal((ConflictChoice.Custom, $"a\ntyped\nc\n{Marker}\ne"), afterNo);
        Assert.Equal(ConflictChoice.Theirs, panes.Choices[0]);
        Assert.Equal(2, asked);
    }

    [Fact]
    public async Task AHeaderTick_IsTheTickTask_PendingWhileTheReplaceIsAsked_AndCompleteWithTheChoiceApplied()
    {
        var panes = Panes();
        panes.Choose(0, ConflictChoice.Ours);
        panes.ResultPane.ReplaceLines(1, 1, ["typed"]);
        var answer = new TaskCompletionSource<bool>();
        panes.ConfirmReplace = _ => answer.Task;
        var before = panes.TickTask;

        panes.TheirsHeaderTick.IsChecked = true;
        var tick = panes.TickTask;
        var pendingWhileAsked = !tick.IsCompleted;
        answer.SetResult(true);
        await tick.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(before.IsCompleted);
        Assert.True(pendingWhileAsked);
        Assert.Equal([ConflictChoice.Theirs, ConflictChoice.Theirs], panes.Choices);
    }

    [Fact]
    public void Typing_InsideARegionMakesItCustom_OutsideKeepsEveryChoice()
    {
        var panes = Panes();
        panes.Choose(0, ConflictChoice.Ours);
        panes.Choose(1, ConflictChoice.Theirs);

        panes.ResultPane.ReplaceLines(0, 1, ["A"]);
        var outside = panes.Choices.ToArray();
        panes.ResultPane.ReplaceLines(1, 1, ["B"]);

        Assert.Equal([ConflictChoice.Ours, ConflictChoice.Theirs], outside);
        Assert.Equal(ConflictChoice.Custom, panes.Choices[0]);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void WithoutTyping_ResultTextEqualsMergeViewsResult(string lineEnding)
    {
        var panes = Panes(Sample(lineEnding));
        var view = new MergeView { Document = Sample(lineEnding) };

        panes.Choose(0, ConflictChoice.TheirsThenOurs);
        panes.Choose(1, ConflictChoice.Base);
        view.Choose(1, ConflictChoice.TheirsThenOurs);
        view.Choose(3, ConflictChoice.Base);

        Assert.Equal(view.BuildResult(), panes.ResultText);
    }

    [Fact]
    public void ResultChanged_RaisesForTypingOutsideEveryConflict_AndForAChoice_ButNotForADocument()
    {
        var panes = Panes();
        var raised = 0;
        panes.ResultChanged += (_, _) => raised++;

        panes.Document = Sample();
        var afterDocument = raised;
        panes.ResultPane.ReplaceLines(0, 1, ["A"]);
        var afterTyping = raised;
        ConflictChoice?[] choicesAfterTyping = [.. panes.Choices];
        panes.Choose(0, ConflictChoice.Ours);

        Assert.Equal(0, afterDocument);
        Assert.Equal(1, afterTyping);
        Assert.Equal([null, null], choicesAfterTyping);
        Assert.True(raised > afterTyping);
    }

    [Fact]
    public void HasEdits_FollowsTheResultText_ThroughUndo()
    {
        var panes = Panes();
        var before = panes.HasEdits;

        panes.Choose(0, ConflictChoice.Theirs);
        var after = panes.HasEdits;
        panes.ResultPane.Undo();

        Assert.False(before);
        Assert.True(after);
        Assert.False(panes.HasEdits);
        Assert.Null(panes.Choices[0]);
    }

    [Fact]
    public void ConflictLines_AreTintedWithTheirSidesColour()
    {
        var panes = Panes();
        panes.Choose(1, ConflictChoice.Theirs);

        Assert.Equal(MergeViewTests.Colors.Theirs, panes.TheirsPane.LineBackground!(panes.TheirsLines[0].Start));
        Assert.Equal(MergeViewTests.Colors.Ours, panes.OursPane.LineBackground!(panes.OursLines[0].Start));
        Assert.Null(panes.TheirsPane.LineBackground!(0));
        Assert.Equal(MergeViewTests.Colors.Base, panes.ResultPane.LineBackground!(1));
        Assert.Equal(MergeViewTests.Colors.Resolved, panes.ResultPane.LineBackground!(3));
    }

    [Fact]
    public void TheSideHeaders_ShowTheCaptionsAndOptionalDetail()
    {
        var panes = Panes();
        var defaults = Descendants(panes).OfType<Label>().Select(l => l.Text).ToList();

        panes.TheirsCaption = "feature/login";
        panes.TheirsDetail = "a1b2c3d Fix the login form";
        panes.OursCaption = "main";
        var texts = Descendants(panes).OfType<Label>().Select(l => l.Text).ToList();

        Assert.Contains("Theirs", defaults);
        Assert.Contains("Ours", defaults);
        Assert.Contains("feature/login", texts);
        Assert.Contains("a1b2c3d Fix the login form", texts);
        Assert.Contains("main", texts);
        Assert.DoesNotContain("Ours", texts);
    }

    [Fact]
    public void LongSideHeaders_StayInsideTheirOwnColumn()
    {
        var panes = Panes();
        panes.TheirsCaption = "other";
        panes.TheirsDetail = "b67665c Change the shared lines, the logo and drop gone.txt on other, then some more words";
        panes.OursCaption = "feature/a-very-long-branch-name-that-keeps-going-to-show-trimming-xxxxxxxxxxxxxx";
        panes.OursDetail = "76ac96a Change the shared lines, the logo and gone.txt on the long branch";
        panes.Measure(new Size(1000, 700));
        panes.ArrangeOverride(new Rectangle(0, 0, 1000, 700));
        foreach (var container in Descendants(panes).OfType<ContainerControl>().ToList())
            container.PerformLayout();

        var labels = Descendants(panes).OfType<Label>().Where(l => l.Visible && l.Text.Length > 20).ToList();
        Assert.Equal(3, labels.Count);
        Assert.All(
            labels,
            label =>
            {
                var pane = Absolute(label).X < Absolute(panes.OursPane).X ? panes.TheirsPane : panes.OursPane;
                var right = Absolute(label).X + label.Width;
                Assert.True(
                    right <= Absolute(pane).X + pane.Width,
                    $"'{label.Text}' ends at {right}, its pane at {Absolute(pane).X + pane.Width}"
                );
            }
        );
    }
}
