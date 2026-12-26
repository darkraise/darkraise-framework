using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Git.Conflicts;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Acceptance tests of the EP-08 diff, blame and detail design (the framework half, EP-08a), written from the spec's
// acceptance text. A statement that also describes Sourced (EP-08b) is tested only as far as the framework's DiffView,
// CodeDisplay, MergePanes and ContainerControl must go for it to hold.

internal static class Ep08Diffs
{
    internal static FileDiff AddedLines(int lines, Func<int, string> text)
    {
        var added = new DiffLine[lines];
        for (var i = 0; i < lines; i++)
            added[i] = new DiffLine(DiffLineKind.Added, null, i + 1, text(i));
        return new FileDiff(
            null,
            "f.txt",
            ChangeKind.Added,
            false,
            null,
            null,
            null,
            [new DiffHunk(0, 0, 1, lines, $"@@ -0,0 +1,{lines} @@", added)],
            false
        );
    }

    internal static FileDiff OneLine(string text) => AddedLines(1, _ => text);

    internal static FileDiff TooLarge() =>
        new(null, "huge.txt", ChangeKind.Added, false, null, null, null, [], IsTruncated: true);

    // Half deleted, half added: side by side they pair into half the rows unified has.
    internal static FileDiff Paired(int pairs, string marker)
    {
        var lines = new DiffLine[pairs * 2];
        for (var i = 0; i < pairs; i++)
        {
            lines[i] = new DiffLine(DiffLineKind.Deleted, i + 1, null, $"{marker} old {i}");
            lines[pairs + i] = new DiffLine(DiffLineKind.Added, null, i + 1, $"{marker} new {i}");
        }
        return new FileDiff(
            "f.txt",
            "f.txt",
            ChangeKind.Modified,
            false,
            null,
            null,
            null,
            [new DiffHunk(1, pairs, 1, pairs, $"@@ -1,{pairs} +1,{pairs} @@", lines)],
            false
        );
    }

    internal static FileDiff Marked(string marker) => AddedLines(3, i => $"{marker} {i}");

    internal static RecordingDrawingContext Paint(DiffView view)
    {
        var ctx = new RecordingDrawingContext();
        view.PaintForTest(ctx);
        return ctx;
    }

    internal static IReadOnlyList<string> Texts(RecordingDrawingContext ctx) => [.. ctx.Texts.Select(text => text.Text)];

    internal static void Arrange(DiffView view, int width = 800, int height = 300) =>
        view.ArrangeOverride(new Rectangle(0, 0, width, height));

    internal static async Task<bool> UntilAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(5))
                return false;
            await Task.Delay(5);
        }
        return true;
    }
}

// A13: the memory of a diff at the ceiling.
[Collection("ThemeManager")]
public sealed class Ep08CeilingAcceptanceTests(ITestOutputHelper output)
{
    private static long PrivateBytes()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        using var process = Process.GetCurrentProcess();
        return process.PrivateMemorySize64;
    }

    // 1,000,000 lines of 52 bytes each: 50 MiB of text, a third of it unchanged, the rest changed in pairs.
    private static FileDiff AtTheCeiling()
    {
        const int Lines = 1_000_000;
        const int Width = 52;
        var lines = new DiffLine[Lines];
        for (var i = 0; i < Lines; i++)
        {
            var kind =
                i < 400_000 ? DiffLineKind.Context
                : i < 700_000 ? DiffLineKind.Deleted
                : DiffLineKind.Added;
            var text = $"line {i:D7} of the generated file {(kind == DiffLineKind.Added ? "after" : "before")} ".PadRight(
                Width,
                '.'
            );
            lines[i] = kind switch
            {
                DiffLineKind.Context => new DiffLine(kind, i + 1, i + 1, text),
                DiffLineKind.Deleted => new DiffLine(kind, i + 1, null, text),
                _ => new DiffLine(kind, null, i - 299_999, text),
            };
        }
        return new FileDiff(
            "gen.txt",
            "gen.txt",
            ChangeKind.Modified,
            false,
            null,
            null,
            null,
            [new DiffHunk(1, 700_000, 1, 700_000, "@@ -1,700000 +1,700000 @@", lines)],
            false
        );
    }

    [Fact]
    [Trait("Category", "Timing")]
    public async Task a13_a_diff_of_1000000_lines_and_50_MiB_shown_side_by_side_raises_private_memory_by_at_most_400_MB()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("DARKRAISE_MEASURE") == "1", "Set DARKRAISE_MEASURE=1 to measure.");
        ThemeManager.Initialize();
        var before = PrivateBytes();
        var diff = AtTheCeiling();
        Assert.Equal(1_000_000, diff.Hunks.Sum(hunk => hunk.Lines.Count));
        Assert.InRange(
            diff.Hunks.Sum(hunk => hunk.Lines.Sum(line => (long)Encoding.UTF8.GetByteCount(line.Text))),
            50L * 1024 * 1024 - 1_048_576,
            50L * 1024 * 1024 + 1_048_576
        );
        var withDiff = PrivateBytes();

        var view = new DiffView { Mode = DiffViewMode.SideBySide, MarshalForTest = action => action() };
        var changed = new TaskCompletionSource();
        view.LayoutChanged += (_, _) => changed.TrySetResult();
        view.Diff = diff;
        await view.LayoutBuildForTest;
        await changed.Task.WaitAsync(TimeSpan.FromMinutes(5));
        Ep08Diffs.Arrange(view, 1200, 700);
        Ep08Diffs.Paint(view);
        var shown = PrivateBytes();

        output.WriteLine(
            $"the diff alone: {(withDiff - before) / 1048576.0:F0} MB; shown side by side: {(shown - withDiff) / 1048576.0:F0} MB on top; both: {(shown - before) / 1048576.0:F0} MB"
        );
        Assert.True(view.Rows.Count >= 700_000, $"{view.Rows.Count} rows");
        Assert.True(
            shown - before <= 400L * 1_000_000,
            $"the diff and its view raise private memory by {(shown - before) / 1e6:F0} MB"
        );
        GC.KeepAlive(diff);
        GC.KeepAlive(view);
    }
}

// A16, A18, A19: DiffView's external open and its off-thread layout.
[Collection("ThemeManager")]
public sealed class Ep08DiffViewAcceptanceTests
{
    public Ep08DiffViewAcceptanceTests() => ThemeManager.Initialize();

    private static DiffView ExternalView(Func<CancellationToken, Task> open)
    {
        var view = new DiffView
        {
            TooLargeAction = DiffTooLargeAction.OpenExternally,
            OpenExternallyText = "Open as patch",
            OpenExternally = open,
        };
        view.Diff = Ep08Diffs.TooLarge();
        Ep08Diffs.Arrange(view);
        return view;
    }

    [Fact]
    public async Task a16_while_the_open_task_runs_the_button_reads_opening_and_is_disabled()
    {
        var calls = 0;
        var gate = new TaskCompletionSource();
        var view = ExternalView(_ =>
        {
            calls++;
            return gate.Task;
        });
        Assert.Contains("Open as patch", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
        Assert.DoesNotContain("Opening…", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));

        view.ClickTooLargeButtonForTest();

        Assert.Equal(1, calls);
        var busy = Ep08Diffs.Texts(Ep08Diffs.Paint(view));
        Assert.Contains("Opening…", busy);
        Assert.DoesNotContain("Open as patch", busy);
        view.ClickTooLargeButtonForTest();
        view.ClickTooLargeButtonForTest();
        Assert.Equal(1, calls);

        gate.SetResult();
        Assert.True(await Ep08Diffs.UntilAsync(() => Ep08Diffs.Texts(Ep08Diffs.Paint(view)).Contains("Open as patch")));
        Assert.DoesNotContain("Opening…", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
        view.ClickTooLargeButtonForTest();
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task a16_the_button_is_enabled_again_when_the_task_faults()
    {
        var calls = 0;
        var gate = new TaskCompletionSource();
        var view = ExternalView(_ =>
        {
            calls++;
            return gate.Task;
        });
        Ep08Diffs.Paint(view);
        view.ClickTooLargeButtonForTest();
        Assert.Contains("Opening…", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));

        gate.SetException(new InvalidOperationException("no tool"));

        Assert.True(await Ep08Diffs.UntilAsync(() => Ep08Diffs.Texts(Ep08Diffs.Paint(view)).Contains("Open as patch")));
        view.ClickTooLargeButtonForTest();
        Assert.Equal(2, calls);
    }

    [Fact]
    public void a16_the_caption_while_the_task_runs_is_busy_text()
    {
        var view = ExternalView(_ => new TaskCompletionSource().Task);
        view.BusyText = "Working…";
        Ep08Diffs.Paint(view);

        view.ClickTooLargeButtonForTest();

        var texts = Ep08Diffs.Texts(Ep08Diffs.Paint(view));
        Assert.Contains("Working…", texts);
        Assert.DoesNotContain("Opening…", texts);
    }

    [Fact]
    public void a16_replacing_the_diff_cancels_the_open_tasks_token()
    {
        var token = CancellationToken.None;
        var view = ExternalView(ct =>
        {
            token = ct;
            return new TaskCompletionSource().Task;
        });
        Ep08Diffs.Paint(view);
        view.ClickTooLargeButtonForTest();
        Assert.False(token.IsCancellationRequested);
        Assert.True(token.CanBeCanceled);

        view.Diff = Ep08Diffs.TooLarge();

        Assert.True(token.IsCancellationRequested);
        Ep08Diffs.Arrange(view);
        var texts = Ep08Diffs.Texts(Ep08Diffs.Paint(view));
        Assert.Contains("Open as patch", texts);
        Assert.DoesNotContain("Opening…", texts);
    }

    [Fact]
    public void a16_disposing_the_view_cancels_the_open_tasks_token()
    {
        var token = CancellationToken.None;
        var view = ExternalView(ct =>
        {
            token = ct;
            return new TaskCompletionSource().Task;
        });
        Ep08Diffs.Paint(view);
        view.ClickTooLargeButtonForTest();
        Assert.False(token.IsCancellationRequested);

        view.Dispose();

        Assert.True(token.IsCancellationRequested);
    }

    private sealed class Probe : IDisposable
    {
        internal readonly ConcurrentQueue<Action> Marshalled = new();
        internal readonly ManualResetEventSlim Gate = new(false);
        internal readonly ManualResetEventSlim Started = new(false);
        internal int BuildThread = -1;
        internal int Changes;
        internal int CallerThread = Environment.CurrentManagedThreadId;

        internal DiffView View(bool gated)
        {
            var view = new DiffView { MarshalForTest = Marshalled.Enqueue };
            view.BuildForTest = (diff, mode) =>
            {
                BuildThread = Environment.CurrentManagedThreadId;
                Started.Set();
                if (gated)
                    Gate.Wait();
                return DiffLayout.Build(diff, mode);
            };
            view.LayoutChanged += (_, _) => Changes++;
            return view;
        }

        public void Dispose()
        {
            Gate.Dispose();
            Started.Dispose();
        }

        internal void RunMarshalled()
        {
            while (Marshalled.TryDequeue(out var action))
                action();
        }
    }

    private static async Task BuildsOffThreadAsync(FileDiff diff)
    {
        using var probe = new Probe();
        var view = probe.View(gated: true);

        view.Diff = diff;

        Ep08Diffs.Arrange(view);
        Assert.Contains("Preparing diff…", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
        Assert.Equal(0, probe.Changes);
        Assert.Empty(view.Rows);
        // Waited for before the first await, so the pool cannot run the build on this thread.
        Assert.True(probe.Started.Wait(TimeSpan.FromSeconds(30)), "the build did not start while its caller was busy");
        probe.Gate.Set();
        await view.LayoutBuildForTest;
        Assert.NotEqual(probe.CallerThread, probe.BuildThread);
        Assert.Equal(0, probe.Changes);
        probe.RunMarshalled();
        Assert.Equal(1, probe.Changes);
        Assert.NotEmpty(view.Rows);
        Assert.DoesNotContain("Preparing diff…", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
    }

    private static void BuildsOnTheCallingThread(FileDiff diff)
    {
        using var probe = new Probe();
        var view = probe.View(gated: false);

        view.Diff = diff;

        Assert.Equal(probe.CallerThread, probe.BuildThread);
        Assert.Equal(1, probe.Changes);
        Assert.Empty(probe.Marshalled);
        Assert.NotEmpty(view.Rows);
        Ep08Diffs.Arrange(view);
        Assert.DoesNotContain("Preparing diff…", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
    }

    [Fact]
    public Task a18_a_diff_of_200000_lines_builds_off_the_ui_thread() =>
        BuildsOffThreadAsync(Ep08Diffs.AddedLines(200_000, i => $"row {i}"));

    [Fact]
    public Task a18_a_diff_of_2_lines_and_2000000_characters_builds_off_the_ui_thread() =>
        BuildsOffThreadAsync(Ep08Diffs.AddedLines(2, i => new string((char)('a' + i), 1_000_000)));

    [Fact]
    public Task a18_a_diff_of_more_than_20000_lines_builds_off_the_ui_thread() =>
        BuildsOffThreadAsync(Ep08Diffs.AddedLines(20_001, i => $"r{i}"));

    [Fact]
    public Task a18_a_diff_of_more_than_1000000_characters_builds_off_the_ui_thread() =>
        BuildsOffThreadAsync(Ep08Diffs.AddedLines(2, i => new string((char)('a' + i), 500_001)));

    [Fact]
    public void a18_a_diff_of_20000_lines_and_1000000_characters_builds_on_the_calling_thread() =>
        BuildsOnTheCallingThread(Ep08Diffs.AddedLines(20_000, i => i == 0 ? new string('x', 50) : new string('y', 50)));

    [Fact]
    public void a18_a_diff_of_2_lines_and_1000000_characters_builds_on_the_calling_thread() =>
        BuildsOnTheCallingThread(Ep08Diffs.AddedLines(2, i => new string((char)('a' + i), 500_000)));

    [Fact]
    public void a18_a_small_diff_builds_on_the_calling_thread_and_never_shows_the_placeholder()
    {
        using var probe = new Probe();
        var view = probe.View(gated: false);

        view.Diff = Ep08Diffs.Marked("small");

        Assert.Equal(probe.CallerThread, probe.BuildThread);
        Assert.Equal(1, probe.Changes);
        Ep08Diffs.Arrange(view);
        Assert.DoesNotContain("Preparing diff…", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
    }

    private static FileDiff Large(string marker) => Ep08Diffs.AddedLines(25_000, i => $"{marker} {i}");

    [Fact]
    public async Task a19_a_build_superseded_by_a_newer_diff_is_never_shown()
    {
        var queue = new ConcurrentQueue<Action>();
        var gates = new ConcurrentDictionary<string, ManualResetEventSlim>();
        var view = new DiffView { MarshalForTest = queue.Enqueue };
        view.BuildForTest = (diff, mode) =>
        {
            gates[diff.Hunks[0].Lines[0].Text[..5]].Wait();
            return DiffLayout.Build(diff, mode);
        };
        var changes = 0;
        view.LayoutChanged += (_, _) => changes++;
        gates["first"] = new ManualResetEventSlim(false);
        gates["newer"] = new ManualResetEventSlim(false);
        Ep08Diffs.Arrange(view);

        view.Diff = Large("first");
        var firstBuild = view.LayoutBuildForTest;
        view.Diff = Large("newer");
        var newerBuild = view.LayoutBuildForTest;
        gates["first"].Set();
        await firstBuild;
        while (queue.TryDequeue(out var action))
            action();

        Assert.Equal(0, changes);
        Assert.Empty(view.Rows);
        Assert.Contains("Preparing diff…", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
        gates["newer"].Set();
        await newerBuild;
        while (queue.TryDequeue(out var action))
            action();
        Assert.Equal(1, changes);
        Assert.NotEmpty(view.Rows);
        Assert.Contains(view.Rows, row => (row.Left?.Text ?? "").StartsWith("newer", StringComparison.Ordinal));
        Assert.DoesNotContain(view.Rows, row => (row.Left?.Text ?? "").StartsWith("first", StringComparison.Ordinal));
    }

    [Fact]
    public async Task a19_a_build_superseded_by_a_newer_mode_is_never_shown()
    {
        var queue = new ConcurrentQueue<Action>();
        var gates = new ConcurrentDictionary<DiffViewMode, ManualResetEventSlim>
        {
            [DiffViewMode.Unified] = new ManualResetEventSlim(false),
            [DiffViewMode.SideBySide] = new ManualResetEventSlim(false),
        };
        var view = new DiffView { MarshalForTest = queue.Enqueue };
        var diff = Ep08Diffs.Paired(12_500, "mode");
        var unifiedRows = DiffLayout.Build(diff, DiffViewMode.Unified).Rows.Count;
        var sideRows = DiffLayout.Build(diff, DiffViewMode.SideBySide).Rows.Count;
        Assert.NotEqual(unifiedRows, sideRows);
        view.BuildForTest = (d, mode) =>
        {
            gates[mode].Wait();
            return DiffLayout.Build(d, mode);
        };
        var changes = 0;
        view.LayoutChanged += (_, _) => changes++;
        Ep08Diffs.Arrange(view);

        view.Diff = diff;
        var unifiedBuild = view.LayoutBuildForTest;
        view.Mode = DiffViewMode.SideBySide;
        var sideBuild = view.LayoutBuildForTest;
        gates[DiffViewMode.Unified].Set();
        await unifiedBuild;
        while (queue.TryDequeue(out var action))
            action();

        Assert.Equal(0, changes);
        Assert.Empty(view.Rows);
        gates[DiffViewMode.SideBySide].Set();
        await sideBuild;
        while (queue.TryDequeue(out var action))
            action();
        Assert.Equal(1, changes);
        Assert.Equal(sideRows, view.Rows.Count);
    }

    [Fact]
    public async Task a19_a_build_that_finishes_after_dispose_is_never_shown()
    {
        using var probe = new Probe();
        var view = probe.View(gated: true);
        view.Diff = Large("late");
        var build = view.LayoutBuildForTest;

        view.Dispose();
        probe.Gate.Set();
        await build;
        probe.RunMarshalled();

        Assert.Equal(0, probe.Changes);
        Assert.False(view.HoldsLayoutForTest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a19_a_build_that_throws_shows_the_layout_failed_text(bool outOfMemory)
    {
        var queue = new ConcurrentQueue<Action>();
        var view = new DiffView { MarshalForTest = queue.Enqueue };
        view.BuildForTest = (_, _) =>
#pragma warning disable CA2201 // the spec names OutOfMemoryException as a build failure the view must survive
            throw (outOfMemory ? new OutOfMemoryException() : new InvalidOperationException("the layout failed"));
#pragma warning restore CA2201
        Ep08Diffs.Arrange(view);

        view.Diff = Large("boom");
        await view.LayoutBuildForTest;
        while (queue.TryDequeue(out var action))
            action();

        var texts = Ep08Diffs.Texts(Ep08Diffs.Paint(view));
        Assert.Contains("This diff could not be shown.", texts);
        Assert.DoesNotContain("Preparing diff…", texts);
        view.LayoutFailedText = "Not shown.";
        Assert.Contains("Not shown.", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
        Assert.Empty(view.Rows);

        view.BuildForTest = null;
        view.Diff = Large("retry");
        await view.LayoutBuildForTest;
        while (queue.TryDequeue(out var action))
            action();
        Assert.NotEmpty(view.Rows);
        Assert.DoesNotContain("Not shown.", Ep08Diffs.Texts(Ep08Diffs.Paint(view)));
    }

    [Fact]
    public async Task a19_while_a_build_runs_the_old_layout_is_no_longer_held()
    {
        using var probe = new Probe();
        var view = probe.View(gated: false);
        view.Diff = Ep08Diffs.Marked("small");
        Assert.True(view.HoldsLayoutForTest);
        var gate = new ManualResetEventSlim(false);
        view.BuildForTest = (diff, mode) =>
        {
            gate.Wait();
            return DiffLayout.Build(diff, mode);
        };

        view.Diff = Large("large");

        Assert.False(view.HoldsLayoutForTest);
        gate.Set();
        await view.LayoutBuildForTest;
        probe.RunMarshalled();
        Assert.True(view.HoldsLayoutForTest);

        var second = new ManualResetEventSlim(false);
        view.BuildForTest = (diff, mode) =>
        {
            second.Wait();
            return DiffLayout.Build(diff, mode);
        };
        view.Mode = DiffViewMode.SideBySide;

        Assert.False(view.HoldsLayoutForTest);
        second.Set();
        await view.LayoutBuildForTest;
        probe.RunMarshalled();
        Assert.True(view.HoldsLayoutForTest);
    }
}

// A20: long lines.
[Collection("ThemeManager")]
public sealed class Ep08LongLineAcceptanceTests
{
    private const int RowHeight = 20;

    public Ep08LongLineAcceptanceTests() => ThemeManager.Initialize();

    private static DiffView Arranged(string line, int width = 800)
    {
        var view = new DiffView { RowHeight = RowHeight };
        view.Diff = Ep08Diffs.OneLine(line);
        Ep08Diffs.Arrange(view, width, 120);
        Ep08Diffs.Paint(view);
        return view;
    }

    // Scrolls to an absolute pixel offset, which the view clamps to its range.
    private static void ScrollTo(DiffView view, double pixels)
    {
        view.MouseWheelForTest(-2_000_000_000, horizontal: true);
        Assert.Equal(0, view.HorizontalOffset);
        if (pixels <= 0)
            return;
        var delta = (int)Math.Min(2_000_000_000d, Math.Round(pixels / 48d * 120d));
        view.MouseWheelForTest(delta, horizontal: true);
    }

    private sealed record Row(RecordingDrawingContext.RecordedText Text, float ClipLeft, float ClipRight, float CharWidth);

    // The text drawn for the one line, with the clip it was drawn in.
    private static Row Drawn(DiffView view, string line, out RecordingDrawingContext ctx, int minimumLength = 8)
    {
        ctx = Ep08Diffs.Paint(view);
        var text = Assert.Single(
            ctx.Texts,
            t => t.Text.Length >= minimumLength && t.HAlign == 0 && line.Contains(t.Text, StringComparison.Ordinal)
        );
        var clip = ctx
            .ClipsF.Where(c => Math.Abs(c.Y - text.Y) < 0.01f && Math.Abs(c.H - RowHeight) < 0.01f)
            .Select(c => (c.X, c.W))
            .Concat(
                ctx.Clips.Where(c => Math.Abs(c.Y - text.Y) < 0.01f && Math.Abs(c.H - RowHeight) < 0.01f).Select(c => (c.X, c.W))
            )
            .OrderBy(c => c.W)
            .First();
        return new Row(text, clip.X, clip.X + clip.W, text.FontSize * 0.6f);
    }

    private static string Numbered(int length)
    {
        var text = new StringBuilder(length + 8);
        for (var i = 0; text.Length < length; i++)
            text.Append(i.ToString("D6", CultureInfo.InvariantCulture)).Append('-');
        return text.ToString(0, length);
    }

    [Fact]
    public void a20_a_500_KB_line_scrolled_to_its_middle_draws_a_window_and_measures_no_whole_line()
    {
        var line = Numbered(500_000);
        var view = Arranged(line);
        var probe = Drawn(view, line, out _);
        var visibleCells = (probe.ClipRight - probe.ClipLeft) / probe.CharWidth;
        ScrollTo(view, 250_000 * (double)probe.CharWidth);
        Assert.InRange(view.HorizontalOffset, 1_000_000, int.MaxValue);

        var row = Drawn(view, line, out var ctx);

        var limit = 2 * ((int)Math.Ceiling(visibleCells) + 128);
        Assert.True(row.Text.Text.Length <= limit, $"{row.Text.Text.Length} characters drawn, limit {limit}");
        Assert.True(row.Text.Text.Length > visibleCells, "the window is shorter than the visible cells");
        Assert.All(ctx.MeasuredTexts, measured => Assert.True(measured.Length < line.Length));
        var start = line.IndexOf(row.Text.Text, StringComparison.Ordinal);
        Assert.True(start >= 0, "the drawn text is part of the line");
        var firstVisible = view.HorizontalOffset / row.CharWidth;
        Assert.True(start <= firstVisible, $"the window starts at {start}, the first visible cell is {firstVisible}");
        Assert.True(start + row.Text.Text.Length >= firstVisible + visibleCells, "the window reaches the right edge");
        Assert.InRange(
            row.Text.X,
            row.ClipLeft - view.HorizontalOffset + (start * (double)row.CharWidth) - 1.0,
            row.ClipLeft - view.HorizontalOffset + (start * (double)row.CharWidth) + 1.0
        );
        Assert.True(
            row.Text.X + (row.Text.Text.Length * (double)row.CharWidth) >= row.ClipRight - 1.5,
            "the text covers the clip"
        );
        Assert.True(row.Text.X <= row.ClipLeft + 0.5, "the text covers the clip's left edge");
    }

    [Fact]
    public void a20_scrolled_to_the_end_the_last_display_cell_is_drawn()
    {
        var line = Numbered(500_000);
        var view = Arranged(line);

        ScrollTo(view, 2_000_000_000d);
        var row = Drawn(view, line, out var ctx);

        Assert.EndsWith(line[^40..], row.Text.Text, StringComparison.Ordinal);
        Assert.True(
            row.Text.X + (row.Text.Text.Length * (double)row.CharWidth) >= row.ClipRight - 1.5,
            "the text covers the clip"
        );
        Assert.True(
            row.Text.X + (row.Text.Text.Length * (double)row.CharWidth) <= row.ClipRight + 2.5 * row.CharWidth,
            "the range does not run past the line"
        );
        Assert.All(ctx.MeasuredTexts, measured => Assert.True(measured.Length < line.Length));
    }

    private static string Mixed(int length)
    {
        var text = new StringBuilder(length + 16);
        for (var i = 0; text.Length < length; i++)
            text.Append("漢字").Append(i.ToString("D5", CultureInfo.InvariantCulture)).Append("🙂mix ");
        return text.ToString(0, length - (char.IsHighSurrogate(text[length - 1]) ? 1 : 0));
    }

    private static void AssertNoSplitSurrogate(string drawn)
    {
        for (var i = 0; i < drawn.Length; i++)
        {
            if (char.IsHighSurrogate(drawn[i]))
            {
                Assert.True(
                    i + 1 < drawn.Length && char.IsLowSurrogate(drawn[i + 1]),
                    $"a high surrogate ends the drawn text or is lone at {i}"
                );
                i++;
            }
            else
            {
                Assert.False(char.IsLowSurrogate(drawn[i]), $"a low surrogate without its high one at {i}");
            }
        }
    }

    [Fact]
    public void a20_a_500_KB_line_of_CJK_and_emoji_never_draws_a_split_surrogate_pair_wherever_it_is_scrolled()
    {
        var line = Mixed(500_000);
        var view = Arranged(line);
        var probe = Drawn(view, line, out _);
        var cells = DiffLayout.DisplayCells(line);
        var total = cells * (double)probe.CharWidth;
        var random = new Random(8);
        var offsets = Enumerable
            .Range(0, 60)
            .Select(i => i < 40 ? total * i / 40d : random.NextDouble() * total)
            .Append(total)
            .ToList();

        foreach (var offset in offsets)
        {
            ScrollTo(view, offset);
            var row = Drawn(view, line, out var ctx);

            AssertNoSplitSurrogate(row.Text.Text);
            Assert.True(line.Contains(row.Text.Text, StringComparison.Ordinal));
            Assert.All(ctx.MeasuredTexts, measured => Assert.True(measured.Length < line.Length));
            var drawnWidth = DiffLayout.DisplayCells(row.Text.Text) * (double)row.CharWidth;
            Assert.True(
                row.Text.X + drawnWidth >= row.ClipRight - 1.5,
                $"offset {offset}: the text stops at {row.Text.X + drawnWidth}, the clip at {row.ClipRight}"
            );
            Assert.True(
                row.Text.X <= row.ClipLeft + 0.5,
                $"offset {offset}: the text starts at {row.Text.X}, the clip at {row.ClipLeft}"
            );
        }
    }

    [Fact]
    public void a20_scrolled_to_the_end_a_mixed_line_draws_its_last_cell()
    {
        var line = Mixed(500_000);
        var view = Arranged(line);

        ScrollTo(view, 2_000_000_000d);
        var row = Drawn(view, line, out _);

        Assert.EndsWith(line[^20..], row.Text.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1000, false)]
    [InlineData(500, true)]
    public void a20_a_line_of_1000_cells_or_fewer_is_drawn_whole(int characters, bool wide)
    {
        var line = wide ? string.Concat(Enumerable.Repeat("漢", characters)) : Numbered(characters);
        Assert.Equal(1000, DiffLayout.DisplayCells(line));
        var view = Arranged(line, width: 400);
        var probe = Drawn(view, line, out _);
        var span = (1000 * (double)probe.CharWidth) - (probe.ClipRight - probe.ClipLeft);
        Assert.True(span > 0, "the line scrolls");

        foreach (var offset in new[] { 0d, span / 2, span })
        {
            ScrollTo(view, offset);
            var row = Drawn(view, line, out var ctx, minimumLength: 100);

            Assert.Equal(line, row.Text.Text);
            Assert.InRange(row.Text.X, row.ClipLeft - view.HorizontalOffset - 0.5, row.ClipLeft - view.HorizontalOffset + 0.5);
            Assert.DoesNotContain(
                ctx.Texts,
                t =>
                    t.Text.Length > 0
                    && t.Text.Length < line.Length
                    && line.StartsWith(t.Text, StringComparison.Ordinal)
                    && t.Text.Length > 100
            );
        }
    }

    [Fact]
    public void a20_a_line_of_1001_cells_is_drawn_as_a_window()
    {
        var line = Numbered(1001);
        var view = Arranged(line, width: 400);
        ScrollTo(view, 2_000_000_000d);

        var row = Drawn(view, line, out _, minimumLength: 20);

        Assert.True(row.Text.Text.Length < line.Length);
        Assert.EndsWith(line[^20..], row.Text.Text, StringComparison.Ordinal);
    }
}

// A merge document of plain, unindented lines, so that typed text never meets auto-indent or auto-close. Conflict i has
// i % 3 lines of ours (none for every third), 1 + i % 2 of base and 1 + i % 3 of theirs, and common lines between.
internal static class Ep08MergeDocuments
{
    internal static ConflictDocument Plain(int conflicts, string lineEnding)
    {
        var regions = new List<ConflictRegion>();
        for (var i = 0; i < conflicts; i++)
        {
            regions.Add(Common([.. Enumerable.Range(0, 1 + (i % 3)).Select(line => $"common {i} {line}")]));
            regions.Add(
                new ConflictRegion(
                    ConflictRegionKind.Conflict,
                    [.. Enumerable.Range(0, i % 3).Select(line => $"ours {i} {line}")],
                    [.. Enumerable.Range(0, 1 + (i % 2)).Select(line => $"base {i} {line}")],
                    [.. Enumerable.Range(0, 1 + (i % 3)).Select(line => $"theirs {i} {line}")]
                )
            );
        }
        regions.Add(Common(["tail 0", "tail 1"]));
        return new ConflictDocument("plain.txt", regions, lineEnding);
    }

    // A package-lock.json-shaped merge: nested JSON common text between evenly spaced conflicts. Every conflict's three
    // sides are non-empty and share no line, so every tick changes the text.
    internal static ConflictDocument Lock(int lines, int conflicts)
    {
        var common = CommonLines(lines - conflicts);
        var regions = new List<ConflictRegion>((conflicts * 2) + 1);
        var taken = 0;
        for (var i = 0; i < conflicts; i++)
        {
            var end = (int)((long)common.Count * (i + 1) / (conflicts + 1));
            regions.Add(Common(common.GetRange(taken, end - taken)));
            taken = end;
            regions.Add(
                new ConflictRegion(ConflictRegionKind.Conflict, Side("ours", i, 0), Side("base", i, 1), Side("theirs", i, 2))
            );
        }
        regions.Add(Common(common.GetRange(taken, common.Count - taken)));
        return new ConflictDocument("package-lock.json", regions, "\n");
    }

    private static ConflictRegion Common(List<string> lines) => new(ConflictRegionKind.Common, lines, lines, lines);

    private static List<string> Side(string side, int conflict, int offset) =>
        [.. Enumerable.Range(0, 2 + ((conflict + offset) % 3)).Select(line => $"      \"{side}-{conflict}-{line}\": {line},")];

    private static List<string> CommonLines(int count)
    {
        List<string> lines = ["{", "  \"name\": \"fixture\",", "  \"packages\": {"];
        var package = 0;
        for (; lines.Count + 8 + 2 <= count; package++)
            lines.AddRange([
                $"    \"node_modules/{package}\": {{",
                $"      \"version\": \"1.{package}.0\",",
                $"      \"resolved\": \"https://registry.example/{package}.tgz\",",
                $"      \"integrity\": \"sha512-{package:D12}\",",
                "      \"requires\": {",
                "        \"version\": \"^1.2.3\"",
                "      }",
                "    },",
            ]);
        while (lines.Count + 2 < count)
            lines.Add($"    \"{lines.Count}\": {{}},");
        lines.AddRange(["  }", "}"]);
        return lines;
    }

    internal static readonly Rectangle Viewport = new(0, 0, 1200, 700);

    // Lays its child out on every request, as a window does for the tree it hosts.
    private sealed class Host : Panel
    {
        public override void PerformLayout()
        {
            foreach (var child in Children)
            {
                child.Measure(new Size(Viewport.Width, Viewport.Height));
                child.ArrangeOverride(Viewport);
            }
        }
    }

    internal static readonly MergeViewColors Colors = new(
        new Color(0, 0, 90),
        new Color(40, 40, 40),
        new Color(90, 60, 0),
        new Color(0, 90, 0)
    );

    internal static MergePanes Panes(ConflictDocument document, bool json = false)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var panes = new MergePanes { IsVisualNode = true, Palette = () => Colors };
        if (json)
            panes.Language = Darkraise.Win32UI.Controls.CodeHighlighting.CodeLanguage.Json;
        ContainerControl.PropagateVisualMode(panes);
        new Host().Add(panes);
        panes.Document = document;
        panes.ResultPane.IsFocused = true;
        return panes;
    }

    internal static void Paint(CodeDisplay pane) => pane.OnPaintContent(new RecordingDrawingContext(), Viewport);
}

// What the merge result's model was before EP-08a: the result text a string, split whole on every change, and a tracker
// that derives each conflict's choice from its lines (the tracker of 4ef5ea23a, rewritten here).
internal sealed class Ep08LegacyTracker
{
    private readonly ConflictDocument _document;
    private readonly IReadOnlyList<int> _regions;
    private readonly List<string> _shadow = [];
    private readonly (int Start, int Count)[] _lines;
    private readonly ConflictChoice?[] _choices;

    internal Ep08LegacyTracker(ConflictDocument document)
    {
        _document = document;
        _regions = new MergeResolution(document).ConflictRegions;
        _lines = new (int, int)[_regions.Count];
        _choices = new ConflictChoice?[_regions.Count];
        var conflict = 0;
        foreach (var region in document.Regions)
        {
            if (region.Kind == ConflictRegionKind.Common)
            {
                _shadow.AddRange(region.Ours);
                continue;
            }
            _lines[conflict++] = (_shadow.Count, 1);
            _shadow.Add(MergeRegionTracker.Marker);
        }
    }

    internal IReadOnlyList<string> InitialLines => [.. _shadow];

    internal IReadOnlyList<ConflictChoice?> Choices => _choices;

    internal IReadOnlyList<(int Start, int Count)> ConflictLines => _lines;

    internal IReadOnlyList<string> LinesFor(int conflict, ConflictChoice? choice)
    {
        if (choice is null)
            return [MergeRegionTracker.Marker];
        if (choice == ConflictChoice.Custom)
            return _shadow.GetRange(_lines[conflict].Start, _lines[conflict].Count);
        var scratch = new MergeResolution(_document);
        scratch.Choose(_regions[conflict], choice.Value);
        return scratch.ResolutionAt(_regions[conflict])!;
    }

    internal void SetChoice(int conflict, ConflictChoice? choice) => _choices[conflict] = choice;

    // rewriting: the conflict the host's tick rewrites with this change, or null; such a change goes to it alone.
    internal void Apply(TextChange change, Func<int, string> lineAt, int? rewriting = null)
    {
        if (change.IsReset)
            return;
        var start = Math.Clamp(change.StartLine, 0, _shadow.Count);
        var oldCount = Math.Clamp(change.OldLineCount, 0, _shadow.Count - start);
        var added = new string[Math.Max(0, change.NewLineCount)];
        for (var i = 0; i < added.Length; i++)
            added[i] = lineAt(start + i);
        var prefix = 0;
        while (prefix < oldCount && prefix < added.Length && _shadow[start + prefix] == added[prefix])
            prefix++;
        var suffix = 0;
        while (
            suffix < oldCount - prefix
            && suffix < added.Length - prefix
            && _shadow[start + oldCount - 1 - suffix] == added[added.Length - 1 - suffix]
        )
            suffix++;
        var s = start + prefix;
        var old = oldCount - prefix - suffix;
        var fresh = added.Length - prefix - suffix;
        _shadow.RemoveRange(s, old);
        _shadow.InsertRange(s, added.Skip(prefix).Take(fresh));
        if (old == 0 && fresh == 0)
            return;
        var delta = fresh - old;
        if (rewriting is { } target)
        {
            _lines[target] = (_lines[target].Start, _lines[target].Count + delta);
            for (var c = target + 1; c < _lines.Length; c++)
                _lines[c] = (_lines[c].Start + delta, _lines[c].Count);
            _choices[target] = Derive(target);
            return;
        }
        var touched = new List<int>();
        var filledStartsAtS = _lines.Any(l => l.Count > 0 && l.Start == s);
        for (var c = 0; c < _lines.Length; c++)
        {
            var (rs, rc) = _lines[c];
            var re = rs + rc;
            var reportedOverlap = rc > 0 && rs < start + oldCount && start < re;
            var touches =
                old > 0 ? (rs < s + old && s < re) || (rc == 0 && rs >= s && rs <= s + old && !(rs == s && filledStartsAtS))
                : rc == 0 ? rs == s
                : (rs < s && s < re) || ((s == re || s == rs) && reportedOverlap);
            if (touches)
            {
                var newStart = Math.Min(rs, s);
                var newEnd = re > s + old ? re + delta : s + fresh;
                _lines[c] = (newStart, newEnd - newStart);
                touched.Add(c);
            }
            else if (rs >= s + old)
            {
                _lines[c] = (rs + delta, rc);
            }
        }
        for (var c = 1; c < _lines.Length; c++)
        {
            var previousEnd = _lines[c - 1].Start + _lines[c - 1].Count;
            if (_lines[c].Start < previousEnd)
            {
                var end = Math.Max(previousEnd, _lines[c].Start + _lines[c].Count);
                _lines[c] = (previousEnd, end - previousEnd);
            }
        }
        foreach (var c in touched)
            _choices[c] = Derive(c);
    }

    private ConflictChoice? Derive(int conflict)
    {
        var lines = _shadow.GetRange(_lines[conflict].Start, _lines[conflict].Count);
        if (lines.Count == 1 && lines[0] == MergeRegionTracker.Marker)
            return null;
        if (_choices[conflict] is { } current and not ConflictChoice.Custom && lines.SequenceEqual(LinesFor(conflict, current)))
            return current;
        foreach (var choice in MergeLayout.ChoicesFor(_document.Regions[_regions[conflict]]))
        {
            if (lines.SequenceEqual(LinesFor(conflict, choice)))
                return choice;
        }
        return ConflictChoice.Custom;
    }

    internal static bool Includes(ConflictChoice? choice, bool theirs) =>
        choice is ConflictChoice.OursThenTheirs or ConflictChoice.TheirsThenOurs
        || choice == (theirs ? ConflictChoice.Theirs : ConflictChoice.Ours);

    internal static ConflictChoice? Toggled(ConflictChoice? choice, bool theirs)
    {
        var side = theirs ? ConflictChoice.Theirs : ConflictChoice.Ours;
        var other = theirs ? ConflictChoice.Ours : ConflictChoice.Theirs;
        if (Includes(choice, theirs))
            return Includes(choice, !theirs) ? other : null;
        if (choice == other)
            return theirs ? ConflictChoice.OursThenTheirs : ConflictChoice.TheirsThenOurs;
        return side;
    }
}

// A21: random sequences against the string model.
[Collection("ThemeManager")]
public sealed class Ep08MergeModelAcceptanceTests
{
    private const int Enter = 0x0D;
    private const int Backspace = 0x08;

    // The reference: the plain text lines, with the undo history as whole states, and the legacy tracker fed by the
    // result pane's own change events.
    private sealed class Run
    {
        private readonly MergePanes _panes;
        private readonly Ep08LegacyTracker _legacy;
        private readonly List<List<string>> _history = [];
        private readonly string _ending;
        private int _at;
        private int _lastLine = -1;
        private readonly Random _random;

        internal Run(ConflictDocument document, int seed)
        {
            _random = new Random(seed);
            _ending = document.LineEnding;
            _panes = Ep08MergeDocuments.Panes(document);
            _legacy = new Ep08LegacyTracker(document);
            _history.Add([.. _legacy.InitialLines]);
            Pane.UndoLimitForTest = 100_000;
            Pane.TextChanged += change =>
            {
                var lines = Pane.Code.Split('\n');
                _legacy.Apply(change, line => line < lines.Length ? lines[line] : "", _panes.TrackerForTest!.Rewriting);
            };
        }

        private CodeDisplay Pane => _panes.ResultPane;

        private List<string> Lines => _history[_at];

        private void Commit(List<string> lines)
        {
            if (lines.SequenceEqual(Lines))
                return;
            _history.RemoveRange(_at + 1, _history.Count - _at - 1);
            _history.Add(lines);
            _at++;
        }

        private (int Line, int Col) Position()
        {
            var line = _random.Next(Lines.Count);
            if (line == _lastLine)
                line = (line + 1) % Lines.Count;
            _lastLine = line;
            return (line, _random.Next(Lines[line].Length + 1));
        }

        private char Letter() => "abcxyz0189"[_random.Next(10)];

        internal string LastOperation { get; private set; } = "";

        internal void Step()
        {
            var roll = _random.Next(100);
            LastOperation = roll switch
            {
                < 30 => "type",
                < 38 => "enter",
                < 46 => "backspace",
                < 54 => "paste",
                < 62 => "multi-caret",
                < 74 => "tick",
                < 80 => "tick all",
                < 90 => "undo",
                _ => "redo",
            };
            if (roll < 30)
            {
                var (line, col) = Position();
                var c = Letter();
                Pane.SetCaretForTest(line, col);
                Pane.OnChar(c);
                var next = new List<string>(Lines);
                next[line] = next[line].Insert(col, c.ToString());
                Commit(next);
            }
            else if (roll < 38)
            {
                var (line, col) = Position();
                Pane.SetCaretForTest(line, col);
                Pane.TypeText("\n");
                var next = new List<string>(Lines);
                var text = next[line];
                var indent = text[..col].Length - text[..col].TrimStart(' ', '\t').Length;
                next[line] = text[..col];
                next.Insert(line + 1, text[..indent] + text[col..]);
                Commit(next);
            }
            else if (roll < 46)
            {
                var (line, col) = Position();
                if (col == 0 && line == 0)
                    col = 1 <= Lines[0].Length ? 1 : 0;
                Pane.SetCaretForTest(line, col);
                Pane.HandleKey(Backspace, false, false);
                var next = new List<string>(Lines);
                if (col > 0)
                {
                    next[line] = next[line].Remove(col - 1, 1);
                }
                else if (line > 0)
                {
                    next[line - 1] += next[line];
                    next.RemoveAt(line);
                }
                Commit(next);
            }
            else if (roll < 54)
            {
                var (line, col) = Position();
                var paste =
                    $"p{_random.Next(100)} {Letter()}\nq{_random.Next(100)}"
                    + (_random.Next(2) == 0 ? "" : $"\nr{_random.Next(100)} z");
                Pane.ClipboardGet = () => paste;
                Pane.SetCaretForTest(line, col);
                Pane.Paste();
                var next = new List<string>(Lines);
                var pasted = paste.Split('\n');
                var head = next[line][..col];
                var tail = next[line][col..];
                next[line] = head + pasted[0];
                next.InsertRange(line + 1, pasted.Skip(1));
                next[line + pasted.Length - 1] += tail;
                Commit(next);
            }
            else if (roll < 62)
            {
                var carets = 1 + _random.Next(3);
                var line = _random.Next(Math.Max(1, Lines.Count - carets));
                _lastLine = -1;
                Pane.SetCaretForTest(line, 0);
                for (var i = 0; i < carets; i++)
                    Pane.AddCaretBelow();
                var c = Letter();
                if (Pane.CaretCount != carets + 1)
                    return;
                Pane.OnChar(c);
                var next = new List<string>(Lines);
                for (var i = 0; i <= carets; i++)
                    next[line + i] = c + next[line + i];
                Commit(next);
            }
            else if (roll < 74)
            {
                var conflict = _random.Next(_legacy.ConflictLines.Count);
                var theirs = _random.Next(2) == 0;
                var choice = Ep08LegacyTracker.Toggled(_legacy.Choices[conflict], theirs);
                var (start, count) = _legacy.ConflictLines[conflict];
                var lines = _legacy.LinesFor(conflict, choice);
                var next = new List<string>(Lines);
                next.RemoveRange(start, count);
                next.InsertRange(start, lines);
                if (next.SequenceEqual(Lines))
                    return;
                _legacy.SetChoice(conflict, choice);
                _panes.ToggleTickAsync(conflict, theirs).GetAwaiter().GetResult();
                Commit(next);
                _lastLine = -1;
            }
            else if (roll < 80)
            {
                var theirs = _random.Next(2) == 0;
                var count = _legacy.ConflictLines.Count;
                var everywhere = Enumerable.Range(0, count).All(c => Ep08LegacyTracker.Includes(_legacy.Choices[c], theirs));
                var affected = Enumerable
                    .Range(0, count)
                    .Where(c => everywhere || !Ep08LegacyTracker.Includes(_legacy.Choices[c], theirs))
                    .ToList();
                var choices = affected.Select(c => Ep08LegacyTracker.Toggled(_legacy.Choices[c], theirs)).ToList();
                var ranges = affected.Select(c => _legacy.ConflictLines[c]).ToList();
                var replacements = affected.Select((c, i) => _legacy.LinesFor(c, choices[i])).ToList();
                var next = new List<string>(Lines);
                for (var i = affected.Count - 1; i >= 0; i--)
                {
                    next.RemoveRange(ranges[i].Start, ranges[i].Count);
                    next.InsertRange(ranges[i].Start, replacements[i]);
                }
                if (next.SequenceEqual(Lines))
                    return;
                for (var i = 0; i < affected.Count; i++)
                    _legacy.SetChoice(affected[i], choices[i]);
                _panes.ToggleAllAsync(theirs).GetAwaiter().GetResult();
                Commit(next);
                _lastLine = -1;
            }
            else if (roll < 90)
            {
                Pane.SetCaretForTest(0, 0);
                Pane.Undo();
                if (_at > 0)
                    _at--;
                _lastLine = -1;
            }
            else
            {
                Pane.SetCaretForTest(0, 0);
                Pane.Redo();
                if (_at < _history.Count - 1)
                    _at++;
                _lastLine = -1;
            }
        }

        internal void Check()
        {
            var expected = string.Concat(
                (Lines.Count > 0 && Lines[^1].Length == 0 ? Lines.Take(Lines.Count - 1) : Lines).Select(line => line + _ending)
            );
            Assert.Equal(expected, _panes.ResultText);
            Assert.Equal(Lines, Enumerable.Range(0, Pane.TextDocument.LineCount).Select(Pane.TextDocument.GetLine));
            Assert.Equal(_legacy.Choices, _panes.Choices);
            var tracker = _panes.TrackerForTest!;
            Assert.Equal(_legacy.ConflictLines, tracker.ConflictLines);
            Assert.Equal(Lines, tracker.ShadowForTest);
            Assert.Equal(Lines, Pane.Code.Split('\n'));
            var displayed = Pane.Code.Split('\n');
            var shown = string.Concat((displayed[^1].Length == 0 ? displayed[..^1] : displayed).Select(line => line + _ending));
            Assert.Equal(shown, _panes.ResultText);

            var ticked = new[] { 0, 0 };
            for (var c = 0; c < _legacy.Choices.Count; c++)
            {
                var choice = _legacy.Choices[c];
                foreach (var theirs in new[] { true, false })
                {
                    var included = Ep08LegacyTracker.Includes(choice, theirs);
                    ticked[theirs ? 0 : 1] += included ? 1 : 0;
                    var pane = theirs ? _panes.TheirsPane : _panes.OursPane;
                    var start = (theirs ? _panes.TheirsLines : _panes.OursLines)[c].Start;
                    Assert.Equal(included ? GutterMarker.Ticked : GutterMarker.Unticked, pane.GutterMarkers!(start));
                }
                var (rs, rc) = _legacy.ConflictLines[c];
                for (var line = rs; line < rs + rc; line++)
                    Assert.Equal(
                        choice is null ? Ep08MergeDocuments.Colors.Base : Ep08MergeDocuments.Colors.Resolved,
                        Pane.LineBackground!(line)
                    );
            }
            var count = _legacy.Choices.Count;
            foreach (var (tick, theirs) in new[] { (_panes.TheirsHeaderTick, true), (_panes.OursHeaderTick, false) })
            {
                var n = ticked[theirs ? 0 : 1];
                Assert.Equal(n > 0 && n < count, tick.IsIndeterminate);
                if (!tick.IsIndeterminate)
                    Assert.Equal(count > 0 && n == count, tick.IsChecked);
            }
        }
    }

    private static void Play(int conflicts, string lineEnding, int seed)
    {
        var run = new Run(Ep08MergeDocuments.Plain(conflicts, lineEnding), seed);
        run.Check();
        for (var step = 1; step <= 500; step++)
        {
            try
            {
                run.Step();
                run.Check();
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"seed {seed}, step {step}, {run.LastOperation}: {exception.Message}",
                    exception
                );
            }
        }
    }

    [Theory]
    [InlineData(1, "\r\n")]
    [InlineData(2, "\n")]
    [InlineData(3, "\n")]
    public void a21_a_3_conflict_document_follows_the_string_model_through_500_steps(int seed, string lineEnding) =>
        Play(3, lineEnding, seed);

    [Theory]
    [InlineData(1, "\n")]
    [InlineData(2, "\r\n")]
    public void a21_a_300_conflict_document_follows_the_string_model_through_500_steps(int seed, string lineEnding) =>
        Play(300, lineEnding, seed);
}

// A22, A23, A38: what a keystroke and a tick all cost in the merge result.
[Collection("ThemeManager")]
public sealed class Ep08MergeCostAcceptanceTests(ITestOutputHelper output)
{
    private const string Word = "version";

    // The passes EP-08a reworked to visit only edited and painted lines, and those it left scanning the whole document
    // (program register row 266).
    private static readonly string[] ReworkedPasses = ["BracketDepths", "SearchMatches"];

    private static readonly string[] KeptPasses =
    [
        "MaxCols",
        "FoldTest",
        "VisibleRows",
        "HostLayout",
        "BracketMatch",
        "Occurrences",
    ];

    private static readonly string[] PassNames = [.. ReworkedPasses, .. KeptPasses];

    private static MergePanes Panes(int lines, int conflicts = 300) =>
        Ep08MergeDocuments.Panes(Ep08MergeDocuments.Lock(lines, conflicts), json: true);

    private sealed record Measured(
        double BytesPerKeystroke,
        int Painted,
        int Joins,
        int ResolutionBuilds,
        IReadOnlyDictionary<string, (double Visited, double Milliseconds)> Passes
    );

    // 100 keystrokes in the most frequent word, each followed by a paint, in the conditions of A22.
    private static Measured Measure(int lines)
    {
        const int WarmUp = 20;
        const int Keystrokes = 100;
        var panes = Panes(lines);
        var pane = panes.ResultPane;
        var text = pane.Code.Split('\n');
        Assert.Equal(lines, text.Length);
        var line = Array.FindIndex(text, l => l.Contains(Word, StringComparison.Ordinal));
        pane.SetCaretForTest(0, 0);
        pane.SetCaretForTest(line, text[line].IndexOf(Word, StringComparison.Ordinal) + 3);
        for (var i = 0; i < WarmUp; i++)
        {
            pane.TypeText("x");
            Ep08MergeDocuments.Paint(pane);
        }
        Assert.Equal(0, pane.ScrollYForTest);
        var frame = new RecordingDrawingContext();
        pane.OnPaintContent(frame, Ep08MergeDocuments.Viewport);
        var painted = frame.Texts.Where(t => t.HAlign == 2 && int.TryParse(t.Text, out _)).Select(t => t.Text).Distinct().Count();
        Assert.InRange(painted, 20, 100);
        CodeDisplay[] all = [panes.TheirsPane, pane, panes.OursPane];
        var joinsBefore = all.Sum(code => code.TextDocument.WholeTextJoinsForTest);
        var buildsBefore = panes.TrackerForTest!.ResolutionBuildsForTest;
        var timings = new CodePassTimings();
        pane.PassTimingsForTest = timings;
        var ticks = PassNames.ToDictionary(pass => pass, _ => new List<long>());
        var visited = PassNames.ToDictionary(pass => pass, _ => 0L);

        long allocated = 0;
        for (var i = 0; i < Keystrokes; i++)
        {
            timings.Reset();
            var before = GC.GetAllocatedBytesForCurrentThread();
            pane.TypeText("x");
            Ep08MergeDocuments.Paint(pane);
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            foreach (var pass in PassNames)
            {
                var stats = timings.Passes.GetValueOrDefault(pass);
                ticks[pass].Add(stats.Ticks);
                visited[pass] += stats.LinesVisited;
            }
        }

        return new Measured(
            allocated / (double)Keystrokes,
            painted,
            all.Sum(code => code.TextDocument.WholeTextJoinsForTest) - joinsBefore,
            panes.TrackerForTest.ResolutionBuildsForTest - buildsBefore,
            PassNames.ToDictionary(
                pass => pass,
                pass =>
                    (
                        visited[pass] / (double)Keystrokes,
                        ticks[pass].Order().ElementAt(Keystrokes / 2) * 1000.0 / Stopwatch.Frequency
                    )
            )
        );
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void a22_typing_in_a_30000_line_result_joins_nothing_and_allocates_no_more_than_in_a_3000_line_one()
    {
        var small = Measure(3_000);
        var large = Measure(30_000);
        output.WriteLine(
            $"bytes per keystroke: {small.BytesPerKeystroke:F0} at 3,000 lines, {large.BytesPerKeystroke:F0} at 30,000"
        );

        Assert.True(
            large.BytesPerKeystroke <= small.BytesPerKeystroke * 1.1,
            $"{large.BytesPerKeystroke:F0} bytes a keystroke at 30,000 lines, {small.BytesPerKeystroke:F0} at 3,000"
        );
        Assert.Equal(0, small.Joins);
        Assert.Equal(0, large.Joins);
        Assert.Equal(0, large.ResolutionBuilds);
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void a22_each_whole_document_pass_left_in_place_takes_at_most_1_ms_and_a_reworked_one_visits_only_edited_and_painted_lines()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("DARKRAISE_MEASURE") == "1", "Set DARKRAISE_MEASURE=1 to measure.");

        var large = Measure(30_000);

        foreach (var pass in PassNames)
        {
            var (visited, milliseconds) = large.Passes[pass];
            output.WriteLine($"{pass}: {visited:F1} lines visited, {milliseconds:F3} ms per keystroke");
        }
        foreach (var pass in KeptPasses)
        {
            double milliseconds = large.Passes[pass].Milliseconds;
            Assert.True(milliseconds <= 1.0, $"{pass}, left in place, takes {milliseconds:F3} ms a keystroke at 30,000 lines");
        }
        foreach (var pass in ReworkedPasses)
        {
            double visited = large.Passes[pass].Visited;
            Assert.True(
                visited <= large.Painted + 2,
                $"{pass}, reworked, visits {visited:F1} lines a keystroke at 30,000 lines, {large.Painted} painted"
            );
        }
    }

    [Fact]
    public async Task a23_tick_all_is_one_batch_one_result_change_and_one_undo_step()
    {
        var panes = Panes(3_000);
        var pane = panes.ResultPane;
        var text = pane.Code.Split('\n');
        var line = Array.FindIndex(text, l => l.Contains(Word, StringComparison.Ordinal));
        pane.SetCaretForTest(line, 3);
        pane.TypeText("x");
        var typed = panes.ResultText;
        var applied = new List<int>();
        var resultChanges = 0;
        pane.EditApplied += changes => applied.Add(changes.Count);
        panes.ResultChanged += (_, _) => resultChanges++;

        await panes.ToggleAllAsync(theirs: true);

        Assert.Equal([300], applied);
        Assert.Equal(1, resultChanges);
        Assert.All(panes.Choices, choice => Assert.Equal(ConflictChoice.Theirs, choice));
        var ticked = panes.ResultText;
        Assert.NotEqual(typed, ticked);

        pane.Undo();

        Assert.Equal(typed, panes.ResultText);
        Assert.Equal(2, resultChanges);
        Assert.All(panes.Choices, choice => Assert.Null(choice));

        pane.Redo();

        Assert.Equal(ticked, panes.ResultText);
        Assert.Equal(3, resultChanges);
        Assert.All(panes.Choices, choice => Assert.Equal(ConflictChoice.Theirs, choice));
        pane.Undo();
        pane.Undo();
        Assert.NotEqual(typed, panes.ResultText);
        Assert.Equal(5, resultChanges);
    }

    // The lines every pass visited while one tick all ran and the next paint followed, and how often three passes ran.
    private static async Task<(long Visited, int MaxColumns, int HostLayouts, int Matches)> TickAllAsync(
        int conflicts,
        bool search
    )
    {
        var panes = Panes(conflicts * 10, conflicts);
        var pane = panes.ResultPane;
        if (search)
            pane.Find(Word);
        Ep08MergeDocuments.Paint(pane);
        var timings = new CodePassTimings();
        pane.PassTimingsForTest = timings;

        await panes.ToggleAllAsync(theirs: true);
        Ep08MergeDocuments.Paint(pane);

        Assert.All(panes.Choices, choice => Assert.Equal(ConflictChoice.Theirs, choice));
        return (
            timings.Passes.Values.Sum(stats => stats.LinesVisited),
            timings.Passes.GetValueOrDefault("MaxCols").Calls,
            timings.Passes.GetValueOrDefault("HostLayout").Calls,
            timings.Passes.GetValueOrDefault("SearchMatches").Calls
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a38_tick_all_visits_lines_in_proportion_to_the_conflicts_and_runs_whole_passes_once(bool search)
    {
        var small = await TickAllAsync(300, search);
        var large = await TickAllAsync(3_000, search);
        output.WriteLine($"lines visited: {small.Visited} at 300 conflicts, {large.Visited} at 3,000");

        Assert.True(
            large.Visited <= small.Visited * 12.5 + 1000,
            $"{large.Visited} lines visited at 3,000 conflicts, {small.Visited} at 300"
        );
        foreach (var run in new[] { small, large })
        {
            Assert.True(run.MaxColumns <= 1, $"max columns ran {run.MaxColumns} times");
            Assert.True(run.HostLayouts <= 1, $"host layout ran {run.HostLayouts} times");
            Assert.True(run.Matches <= 1, $"match recompute ran {run.Matches} times");
        }
    }
}

// A24: ContainerControl.ReplaceChildren.
public sealed class Ep08ContainerAcceptanceTests
{
    private sealed class CountingHost : Panel
    {
        internal int LayoutCount { get; set; }

        public override void PerformLayout() => LayoutCount++;
    }

    private sealed class CountingPane : Panel
    {
        internal int LayoutCount { get; set; }

        public override void PerformLayout()
        {
            LayoutCount++;
            base.PerformLayout();
        }
    }

    private static Panel Child() =>
        new()
        {
            IsVisualNode = true,
            Width = 100,
            Height = 10,
        };

    [Fact]
    public void a24_replacing_with_300_children_lays_out_once_and_requests_the_host_once()
    {
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        var pane = new CountingPane { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        host.Add(pane);
        var old = Enumerable.Range(0, 20).Select(_ => Child()).ToList();
        foreach (var child in old)
            pane.Add(child);
        var kept = new[] { old[3], old[7] };
        Control[] next =
        [
            .. Enumerable.Range(0, 5).Select(_ => Child()),
            kept[0],
            .. Enumerable.Range(0, 100).Select(_ => Child()),
            kept[1],
            .. Enumerable.Range(0, 193).Select(_ => Child()),
        ];
        Assert.Equal(300, next.Length);
        pane.LayoutCount = 0;
        host.LayoutCount = 0;

        pane.ReplaceChildren(next);

        Assert.Equal(1, pane.LayoutCount);
        Assert.Equal(1, host.LayoutCount);
        Assert.Equal(next, pane.Children);
        Assert.All(next, child => Assert.Same(pane, child.Parent));
        Assert.All(kept, child => Assert.False(child.IsDisposed));
        Assert.All(old.Except(kept), child => Assert.True(child.IsDisposed));
        Assert.All(next, child => Assert.False(child.IsDisposed));
    }

    [Fact]
    public void a24_a_child_in_both_sets_is_neither_disposed_nor_replaced()
    {
        var pane = new CountingPane { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        var a = Child();
        var b = Child();
        pane.Add(a);
        pane.Add(b);
        var c = Child();

        pane.ReplaceChildren([b, c, a]);

        Assert.Equal([b, c, a], pane.Children);
        Assert.False(a.IsDisposed);
        Assert.False(b.IsDisposed);
        Assert.Same(pane, a.Parent);
    }

    [Fact]
    public void a24_replacing_with_nothing_disposes_every_old_child_with_one_layout()
    {
        var host = new CountingHost { Layout = new StackLayout(Orientation.Vertical) };
        var pane = new CountingPane { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        host.Add(pane);
        var old = Enumerable.Range(0, 10).Select(_ => Child()).ToList();
        foreach (var child in old)
            pane.Add(child);
        pane.LayoutCount = 0;

        pane.ReplaceChildren([]);

        Assert.Empty(pane.Children);
        Assert.Equal(1, pane.LayoutCount);
        Assert.All(old, child => Assert.True(child.IsDisposed));
    }
}
