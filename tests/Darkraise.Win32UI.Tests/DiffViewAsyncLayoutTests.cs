using Darkraise.Git.Diff;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.DiffLayoutTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class DiffViewAsyncLayoutTests
{
    private const string Preparing = "Preparing diff…";
    private const int VkEnd = 0x23;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly List<Action> _pending = [];
    private int _changes;

    public DiffViewAsyncLayoutTests() => ThemeManager.Initialize();

    // The marshalled swaps wait here, so a test decides when the UI thread sees them.
    private DiffView View(Func<FileDiff, DiffViewMode, DiffLayoutResult>? build = null)
    {
        var view = new DiffView
        {
            MarshalForTest = action =>
            {
                lock (_pending)
                    _pending.Add(action);
            },
            BuildForTest = build,
        };
        view.LayoutChanged += (_, _) => _changes++;
        view.ArrangeOverride(new Rectangle(0, 0, 800, 200));
        return view;
    }

    private void Drain(bool newestFirst = false)
    {
        Action[] batch;
        lock (_pending)
        {
            batch = [.. _pending];
            _pending.Clear();
        }
        if (newestFirst)
            Array.Reverse(batch);
        foreach (var action in batch)
            action();
    }

    private async Task SettleAsync(DiffView view)
    {
        await view.LayoutBuildForTest.WaitAsync(Limit);
        Drain();
    }

    private static FileDiff Lines(int count, string prefix = "line") =>
        Diff(
            new DiffHunk(
                1,
                count,
                1,
                count,
                $"@@ {prefix} @@",
                [.. Enumerable.Range(1, count).Select(i => Context(i, i, $"{prefix} {i}"))]
            )
        );

    private static FileDiff WideLines(int lines, int characters) =>
        Diff(
            new DiffHunk(
                1,
                lines,
                1,
                lines,
                "@@ line @@",
                [.. Enumerable.Range(1, lines).Select(i => Context(i, i, new string('x', characters)))]
            )
        );

    private static FileDiff Large(string prefix = "line") => Lines(DiffView.AsyncLayoutLines + 1, prefix);

    private static IReadOnlyList<string> Painted(DiffView view)
    {
        var (context, recorder) = CommitGraphRecorder.Create();
        view.PaintForTest(context);
        return recorder.Texts;
    }

    [Theory]
    [InlineData(200_000, 0)]
    [InlineData(2, 1_000_000)]
    public async Task Large_diffs_build_off_the_calling_thread(int lines, int characters)
    {
        var diff = characters == 0 ? Lines(lines) : WideLines(lines, characters);
        using var started = new ManualResetEventSlim();
        var view = View(
            (built, mode) =>
            {
                started.Set();
                return DiffLayout.Build(built, mode);
            }
        );
        view.Diff = Lines(3, "old");
        Assert.True(view.HoldsLayoutForTest);
        Painted(view);
        Assert.True(view.CanGoToNextChange is false);
        started.Reset();
        _changes = 0;

        view.Diff = diff;

        Assert.Equal(new[] { Preparing }, Painted(view));
        Assert.False(view.HoldsLayoutForTest);
        Assert.Empty(view.Rows);
        Assert.Equal(80, view.ContentHeight);
        Assert.Equal(0, _changes);
        var caller = Environment.CurrentManagedThreadId;
        // Waited for before the first await, so the pool cannot run the build on this thread.
        Assert.True(started.Wait(Limit, TestContext.Current.CancellationToken));

        await view.LayoutBuildForTest.WaitAsync(Limit, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { Preparing }, Painted(view));
        Drain();

        Assert.NotNull(view.LayoutBuildThreadIdForTest);
        Assert.NotEqual(caller, view.LayoutBuildThreadIdForTest);
        Assert.Equal(1, _changes);
        Assert.True(view.HoldsLayoutForTest);
        Assert.Equal(lines + 1, view.Rows.Count);
        // A wide line adds the horizontal scrollbar under the rows.
        Assert.Equal((lines + 1) * 20 + (characters == 0 ? 0 : ScrollbarPainter.StripWidth), view.ContentHeight);
        var texts = Painted(view);
        Assert.Contains("@@ line @@", texts);
        Assert.Contains("1", texts);
        Assert.DoesNotContain(Preparing, texts);
    }

    [Theory]
    [InlineData(20_000, 10)]
    [InlineData(2, 500_000)]
    public void Small_diffs_build_on_the_calling_thread(int lines, int characters)
    {
        Assert.Equal((20_000, 1_000_000), (DiffView.AsyncLayoutLines, DiffView.AsyncLayoutCharacters));
        var diff = WideLines(lines, characters);
        var view = View();

        view.Diff = diff;

        Assert.Equal(1, _changes);
        Assert.Equal(Environment.CurrentManagedThreadId, view.LayoutBuildThreadIdForTest);
        Assert.True(view.LayoutBuildForTest.IsCompletedSuccessfully);
        Assert.Empty(_pending);
        Assert.Equal(lines + 1, view.Rows.Count);
        Assert.DoesNotContain(Preparing, Painted(view));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stale_or_late_build_is_never_shown(bool newestFirst)
    {
        var view = View();

        view.Diff = Large("first");
        var first = view.LayoutBuildForTest;
        view.Diff = Large("second");
        await Task.WhenAll(first, view.LayoutBuildForTest).WaitAsync(Limit, TestContext.Current.CancellationToken);
        Assert.Equal(2, _pending.Count);
        Drain(newestFirst);
        Assert.Equal("@@ second @@", view.Rows[0].Header);
        Assert.Equal(1, _changes);

        _changes = 0;
        view.Diff = Large("unified");
        first = view.LayoutBuildForTest;
        view.Mode = DiffViewMode.SideBySide;
        await Task.WhenAll(first, view.LayoutBuildForTest).WaitAsync(Limit, TestContext.Current.CancellationToken);
        Assert.Equal(2, _pending.Count);
        Drain(newestFirst);
        Assert.Equal(DiffRowKind.Pair, view.Rows[1].Kind);
        Assert.Equal(1, _changes);

        _changes = 0;
        view.Diff = Large("superseded");
        first = view.LayoutBuildForTest;
        view.Diff = Lines(3, "small");
        Assert.Equal(1, _changes);
        await first.WaitAsync(Limit, TestContext.Current.CancellationToken);
        Drain();
        Assert.Equal("@@ small @@", view.Rows[0].Header);
        Assert.Equal(1, _changes);

        _changes = 0;
        view.Diff = Large("superseded");
        first = view.LayoutBuildForTest;
        view.Diff = null;
        await first.WaitAsync(Limit, TestContext.Current.CancellationToken);
        Drain();
        Assert.Empty(view.Rows);
        Assert.Equal(1, _changes);
    }

    [Fact]
    public async Task A_build_that_ends_after_dispose_is_dropped()
    {
        var view = View();
        view.Diff = Large();

        view.Dispose();
        await SettleAsync(view);

        Assert.Equal(0, _changes);
        Assert.False(view.HoldsLayoutForTest);
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(OutOfMemoryException))]
    public async Task A_failed_build_shows_the_failed_text(Type failure)
    {
        Exception? thrown = (Exception)Activator.CreateInstance(failure)!;
        var view = View((diff, mode) => thrown is null ? DiffLayout.Build(diff, mode) : throw thrown);
        var diff = Large();

        view.Diff = diff;
        await SettleAsync(view);

        Assert.Equal(new[] { "This diff could not be shown." }, Painted(view));
        Assert.Equal(80, view.ContentHeight);
        Assert.Equal(1, _changes);
        view.LayoutFailedText = "No layout.";
        Assert.Equal(new[] { "No layout." }, Painted(view));

        thrown = null;
        view.Diff = diff;
        Assert.Equal(new[] { Preparing }, Painted(view));
        await SettleAsync(view);

        Assert.Equal(diff.Hunks[0].Lines.Count + 1, view.Rows.Count);
        Assert.Contains("line 1", Painted(view));
        Assert.Equal(2, _changes);
    }

    [Fact]
    public void A_failed_synchronous_build_throws_and_leaves_the_failed_text()
    {
        var fail = true;
        var view = View((diff, mode) => fail ? throw new InvalidOperationException() : DiffLayout.Build(diff, mode));

        Assert.Throws<InvalidOperationException>(() => view.Diff = Sample());
        Assert.Equal(new[] { "This diff could not be shown." }, Painted(view));
        Assert.Equal(1, _changes);

        fail = false;
        view.Mode = DiffViewMode.SideBySide;
        Assert.Equal(5, view.Rows.Count);
        Assert.Equal(2, _changes);
    }

    // The rows are gone while a mode switch prepares, so nothing may clamp or index what the new layout will use.
    [Fact]
    public async Task A_mode_switch_keeps_the_scroll_position_and_the_current_change()
    {
        var lines = Enumerable
            .Range(1, DiffView.AsyncLayoutLines + 1)
            .Select(i => i % 1000 == 0 ? Added(i, $"added {i}") : Context(i, i, $"line {i}"))
            .ToArray();
        var view = View();
        view.Diff = Diff(new DiffHunk(1, lines.Length, 1, lines.Length, "@@ line @@", lines));
        await SettleAsync(view);
        view.GoToNextChange();
        view.GoToNextChange();
        var offset = view.ScrollOffset;
        Assert.Equal(1999 * 20, offset);

        view.Mode = DiffViewMode.SideBySide;
        Painted(view);
        Assert.False(view.CanGoToNextChange);
        Assert.False(view.CanGoToPreviousChange);
        Assert.False(view.KeyDownForTest(VkEnd));
        Assert.False(view.MouseWheelForTest(-120));
        Assert.False(view.MouseWheelForTest(120, horizontal: true));
        await SettleAsync(view);

        Assert.Equal(offset, view.ScrollOffset);
        Assert.True(view.CanGoToPreviousChange);
        view.GoToNextChange();
        Assert.Equal(2999 * 20, view.ScrollOffset);
    }

    [Fact]
    public async Task A_line_selection_drag_ends_when_a_mode_switch_prepares()
    {
        var view = View();
        view.AllowLineSelection = true;
        view.ShiftDown = () => false;
        view.Diff = Diff(
            new DiffHunk(
                0,
                0,
                1,
                DiffView.AsyncLayoutLines + 1,
                "@@ line @@",
                [.. Enumerable.Range(1, DiffView.AsyncLayoutLines + 1).Select(i => Added(i, $"line {i}"))]
            )
        );
        await SettleAsync(view);
        view.MouseDownForTest(MouseButton.Left, 50, 50);
        var selected = view.SelectedLines;
        Assert.Single(selected);

        view.Mode = DiffViewMode.SideBySide;
        view.MouseMoveForTest(50, 90);

        Assert.Equal(selected, view.SelectedLines);
    }

    // A drag left running would scroll the new layout from wherever the mouse moves next.
    [Fact]
    public async Task A_scrollbar_drag_ends_when_a_mode_switch_prepares()
    {
        var view = View();
        view.Diff = Lines(DiffView.AsyncLayoutLines + 1);
        await SettleAsync(view);
        view.MouseDownForTest(MouseButton.Left, 795, 20); // the thumb, below the 14-pixel step button
        view.MouseMoveForTest(795, 60);
        var offset = view.ScrollOffset;
        Assert.True(offset > 0);

        view.Mode = DiffViewMode.SideBySide;
        view.MouseMoveForTest(795, 100);
        await SettleAsync(view);
        Assert.Equal(offset, view.ScrollOffset);
        view.MouseMoveForTest(795, 150);

        Assert.Equal(offset, view.ScrollOffset);
    }

    // A placeholder needs no layout, so it must not keep the one it replaced.
    [Fact]
    public void A_placeholder_releases_the_layout_it_replaces()
    {
        var view = View();
        view.Diff = Lines(3);
        Painted(view);
        Assert.False(view.CanGoToPreviousChange);
        Assert.True(view.HoldsLayoutForTest);

        view.Diff = null;

        Assert.False(view.HoldsLayoutForTest);
    }

    [Theory]
    [InlineData(DiffViewMode.Unified)]
    [InlineData(DiffViewMode.SideBySide)]
    public void Tabs_expand_once_per_line(DiffViewMode mode)
    {
        var diff = Diff(
            new DiffHunk(
                1,
                3,
                1,
                3,
                "@@ -1,3 +1,3 @@",
                [Context(1, 1, "\tcontext"), Deleted(2, "a\told\r"), Deleted(3, "gone\t"), NoNewline(), Added(2, "a\tnew\r")]
            )
        );
        var before = DiffLayout.ExpandTabsCallsForTest;

        var layout = DiffLayout.Build(diff, mode);

        Assert.Equal(4, DiffLayout.ExpandTabsCallsForTest - before);
        var context = new DiffCell(DiffLineKind.Context, 1, 1, "    context", DiffSpan.None, 0);
        var old = new DiffCell(DiffLineKind.Deleted, 2, null, "a   old", new DiffSpan(4, 3), 1);
        var gone = new DiffCell(DiffLineKind.Deleted, 3, null, "gone    ", DiffSpan.None, 2);
        var marker = new DiffCell(DiffLineKind.NoNewlineMarker, null, null, "\\ No newline at end of file", DiffSpan.None, 3);
        var added = new DiffCell(DiffLineKind.Added, null, 2, "a   new", new DiffSpan(4, 3), 4);
        (DiffCell?, DiffCell?)[] expected =
            mode == DiffViewMode.Unified
                ? [(null, null), (context, null), (old, null), (gone, null), (marker, null), (added, null)]
                : [(null, null), (context, context), (old, added), (gone, null), (marker, null)];
        static DiffCell? WithCells(DiffCell? cell) => cell is null ? null : cell with { Cells = cell.Text.Length };
        Assert.Equal(
            expected.Select(row => (WithCells(row.Item1), WithCells(row.Item2))),
            layout.Rows.Select(row => (row.Left, row.Right))
        );
    }
}
