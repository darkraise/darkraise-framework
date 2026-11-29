using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.MergeResolutionTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class MergeViewTests
{
    internal static readonly MergeViewColors Colors = new(
        new Color(0, 0, 90),
        new Color(40, 40, 40),
        new Color(90, 60, 0),
        new Color(0, 90, 0)
    );

    public MergeViewTests() => ThemeManager.Initialize();

    // Arranged first, so setting the document scrolls against the real height.
    internal static MergeView Arranged(ConflictDocument? document, int width = 600, int height = 300)
    {
        var view = new MergeView { Palette = () => Colors };
        view.ArrangeOverride(new Rectangle(0, 0, width, height));
        view.Document = document;
        return view;
    }

    // 30 common lines, a conflict, 30 more, another conflict: 64 rows, far taller than a 200 px view.
    internal static ConflictDocument Long() =>
        new(
            "long.txt",
            [
                Common(Enumerable.Range(0, 30).Select(i => $"c{i}").ToArray()),
                Conflict(["o1"], ["b1"], ["t1"]),
                Common(Enumerable.Range(30, 30).Select(i => $"c{i}").ToArray()),
                Conflict(["o2"], ["b2"], ["t2"]),
            ],
            "\n"
        );

    [Fact]
    public void The_contract_defaults_apply()
    {
        var view = new MergeView();

        Assert.Null(view.Document);
        Assert.Empty(view.Choices);
        Assert.Equal(0, view.ConflictCount);
        Assert.Equal(0, view.UnresolvedCount);
        Assert.Equal(-1, view.CurrentConflict);
        Assert.Equal(-1, view.CurrentRegion);
        Assert.Equal(20, view.RowHeight);
        Assert.Equal(80, view.ContentHeight);
        Assert.Null(view.EmptyText);
        Assert.True(view.Focusable);
        Assert.Throws<InvalidOperationException>(view.BuildResult);
    }

    [Fact]
    public void A_new_document_makes_its_first_conflict_current()
    {
        var view = Arranged(null);
        var choices = 0;
        var currents = 0;
        view.ChoicesChanged += (_, _) => choices++;
        view.CurrentConflictChanged += (_, _) => currents++;

        view.Document = Sample();

        Assert.Equal((1, 1), (choices, currents));
        Assert.Equal(0, view.CurrentConflict);
        Assert.Equal(1, view.CurrentRegion);
        Assert.Equal(2, view.ConflictCount);
        Assert.Equal(2, view.UnresolvedCount);
        Assert.Equal([null, null, null, null, null], view.Choices);
        Assert.Equal(8, view.Rows.Count);
        Assert.Equal(180, view.ContentHeight);
    }

    [Fact]
    public void The_captions_sides_and_buttons_are_painted()
    {
        var view = Arranged(Sample());
        var (context, recorder) = CommitGraphRecorder.Create();

        view.PaintForTest(context);

        Assert.Equal(["Ours", "Base", "Theirs", "a", "Conflict 1 of 2 · unresolved"], recorder.Texts.Take(5));
        Assert.Contains("b2", recorder.Texts);
        Assert.Contains("b3", recorder.Texts);
        Assert.Contains("Ours + theirs", recorder.Texts);
        Assert.Contains("Conflict 2 of 2 · unresolved", recorder.Texts);
        Assert.Contains(recorder.Rectangles, r => r == (0f, 60f, 200f, 20f, Colors.Ours));
        Assert.Contains(recorder.Rectangles, r => r == (200f, 60f, 200f, 20f, Colors.Base));
        Assert.Contains(recorder.Rectangles, r => r == (400f, 80f, 200f, 20f, Colors.Theirs));
        Assert.Contains(recorder.Rectangles, r => r == (0f, 80f, 200f, 20f, ThemeManager.Current.SurfaceSunken));
        Assert.Contains(recorder.Rectangles, r => r == (0f, 40f, 3f, 20f, ThemeManager.Current.Primary.Base));
        Assert.Contains((200f, 60f, 200f, 80f), recorder.Lines);
    }

    [Fact]
    public void A_choice_adds_the_result_rows_and_the_result_follows_every_choice()
    {
        var view = Arranged(Sample());
        var raised = 0;
        view.ChoicesChanged += (_, _) => raised++;

        view.Choose(1, ConflictChoice.Theirs);
        view.Choose(1, ConflictChoice.Theirs);
        var (context, recorder) = CommitGraphRecorder.Create();
        view.PaintForTest(context);
        view.SetCustom(3, ["d3"]);

        Assert.Equal(2, raised);
        Assert.Contains("Conflict 1 of 2 · Theirs", recorder.Texts);
        Assert.Contains(recorder.Rectangles, r => r == (0f, 100f, 600f, 20f, Colors.Resolved));
        Assert.Contains(recorder.Rectangles, r => r == (0f, 120f, 600f, 20f, Colors.Resolved));
        Assert.Equal(ConflictChoice.Custom, view.Choices[3]);
        Assert.Equal(["d3"], view.ResolutionAt(3));
        Assert.Equal(0, view.UnresolvedCount);
        Assert.Equal("a\nb2\nb3\nc\nd3\ne\n", view.BuildResult());
        view.ClearChoice(3);
        Assert.Equal(1, view.UnresolvedCount);
        Assert.Throws<InvalidOperationException>(view.BuildResult);
    }

    [Fact]
    public void The_current_conflict_scrolls_its_header_to_the_top()
    {
        var view = Arranged(Long(), height: 200);
        var raised = 0;
        view.CurrentConflictChanged += (_, _) => raised++;
        var first = view.ScrollOffset;

        view.CurrentConflict = 1;
        var second = view.ScrollOffset;
        view.CurrentConflict = 5;

        Assert.Equal(600, first);
        Assert.Equal(1100, second);
        Assert.Equal(1, view.CurrentConflict);
        Assert.Equal(3, view.CurrentRegion);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Only_the_rows_on_screen_are_painted()
    {
        var view = Arranged(Long(), height: 200);
        var (context, recorder) = CommitGraphRecorder.Create();

        view.PaintForTest(context);

        Assert.Contains("Conflict 1 of 2 · unresolved", recorder.Texts);
        Assert.Contains("c36", recorder.Texts);
        Assert.DoesNotContain("c29", recorder.Texts);
        Assert.DoesNotContain("c37", recorder.Texts);
    }

    [Fact]
    public void Without_a_document_the_empty_text_is_shown()
    {
        var view = Arranged(null);
        view.EmptyText = "Select a conflicted file.";
        var (context, recorder) = CommitGraphRecorder.Create();

        view.PaintForTest(context);

        Assert.Equal(["Select a conflicted file."], recorder.Texts);
    }

    [Fact]
    public void Documents_without_conflicts_report_no_current_conflict_change()
    {
        var view = Arranged(null);
        var raised = 0;
        view.CurrentConflictChanged += (_, _) => raised++;

        view.Document = new ConflictDocument("plain.txt", [Common("a")], "\n");
        view.Document = null;

        Assert.Equal(0, raised);
    }

    [Fact]
    public void Without_a_document_or_an_empty_text_nothing_is_drawn()
    {
        var view = Arranged(null);
        var (context, recorder) = CommitGraphRecorder.Create();

        view.PaintForTest(context);

        Assert.Empty(recorder.Texts);
    }

    [Fact]
    public void Clearing_a_choice_reports_once()
    {
        var view = Arranged(Sample());
        view.Choose(1, ConflictChoice.Theirs);
        var raised = 0;
        view.ChoicesChanged += (_, _) => raised++;

        view.ClearChoice(1);
        view.ClearChoice(1);

        Assert.Equal(1, raised);
    }

    [Fact]
    public void Clearing_the_document_reports_the_current_conflict_change()
    {
        var view = Arranged(Sample());
        var raised = 0;
        view.CurrentConflictChanged += (_, _) => raised++;

        view.Document = null;

        Assert.Equal(1, raised);
        Assert.Equal(-1, view.CurrentConflict);
    }

    [Fact]
    public void An_empty_empty_text_paints_no_text()
    {
        var view = Arranged(null);
        view.EmptyText = "";
        var (context, recorder) = CommitGraphRecorder.Create();

        view.PaintForTest(context);

        Assert.Empty(recorder.Texts);
    }
}
