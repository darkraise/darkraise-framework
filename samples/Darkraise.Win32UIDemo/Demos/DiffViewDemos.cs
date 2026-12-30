namespace Darkraise.Win32UIDemo.Demos;

using System.Collections;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class DiffViewDemos
{
    private const string UnifiedCode = """
        var diffs = await GitDiff.ReadCommitAsync(runner, layout, commit, new DiffOptions());
        var view = new DiffView
        {
            Height = 220,
            Diff = diffs[0],                 // Mode defaults to Unified
            AllowLineSelection = true,       // click, shift-click or drag over added and deleted lines
            ShowHunkActions = true,
            HunkActions = [DiffHunkAction.Stage, DiffHunkAction.Discard],
        };
        view.SelectionChanged += (_, _) => status.Text = $"{view.SelectedLines.Count} line(s) selected";
        view.HunkActionRequested += (_, e) =>
        {
            var mode = e.Action == DiffHunkAction.Discard ? ApplyMode.DiscardWorkTree : ApplyMode.Stage;
            var lines = view.SelectedLines.Where(line => line.Hunk == e.HunkIndex).ToHashSet();
            var patch = lines.Count > 0
                ? PartialPatchBuilder.Build(diffs[0], lines, mode)
                : PartialPatchBuilder.BuildHunk(diffs[0], e.HunkIndex, mode);
        };
        """;

    private const string SideBySideCode = """
        var view = new DiffView { Height = 220, Diff = diff, Mode = DiffViewMode.SideBySide };
        """;

    private const string PlaceholderCode = """
        new DiffView { Diff = null, EmptyText = "Select a file to see its changes." };
        new DiffView { Diff = binaryDiff };                 // IsBinary
        var large = new DiffView { Diff = truncatedDiff };  // IsTruncated: offers "Show anyway"
        large.ShowFullDiffRequested += async (_, _) =>
            large.Diff = await GitDiff.ReadCommitFileAsync(
                runner, layout, commit, path, new DiffOptions { MaxLines = int.MaxValue, MaxBytes = int.MaxValue });
        new DiffView { Diff = modeOnlyDiff };               // no hunks: says what changed instead
        """;

    private const string TooLargeCode = """
        var view = new DiffView
        {
            Diff = truncatedDiff,                                // IsTruncated
            TooLargeText = "This diff is too large to show here.",
            TooLargeAction = DiffTooLargeAction.OpenExternally,  // instead of "Show anyway"
            OpenExternallyText = "Open as patch",
            // The button shows BusyText until the task ends; the token is cancelled when the diff is replaced.
            OpenExternally = async token =>
            {
                await using var patch = File.Create(patchPath);
                await GitDiff.WriteCommitFilePatchAsync(runner, layout, commit, change, new DiffOptions(), patch, token);
                OpenInEditor(patchPath);
            },
        };
        """;

    private const string LongMessageCode = """
        // A long message wraps inside the view, each line centred; a word too long for a line breaks inside it.
        new DiffView { EmptyText = $"Could not read the status: {gitError}" };
        // Taller than the view: it starts at the top and is cut off at the bottom.
        new DiffView { Height = 60, EmptyText = $"Could not read the status: {gitError}" };
        // The too-large button sits below the wrapped text.
        new DiffView { Diff = truncatedDiff, TooLargeText = longExplanation };
        """;

    private const string LargeLayoutCode = """
        // Over 20,000 lines or 1,000,000 characters the layout is built on the thread pool.
        var view = new DiffView { Diff = largeDiff, LayoutFailedText = "This diff could not be shown." };
        view.LayoutChanged += (_, _) => toolbar.Enabled = view.CanGoToNextChange;  // laid out, or failed
        """;

    private const string LongLineCode = """
        new DiffView { Diff = minifiedDiff };  // only the visible part of a long line is measured and drawn
        """;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "DiffView",
            IconKind.FileDiff,
            () =>
                Page(
                    "DiffView",
                    "Virtualized diff of one file: unified or side by side, line numbers, intra-line highlights, "
                        + "hunk action buttons and line selection for partial staging. Wheel or arrow keys scroll; "
                        + "Shift+wheel or the scrollbar along the bottom scrolls long lines sideways. On a diff too large to show, "
                        + "Enter or Space on the focused view presses its Show anyway or Open button.",
                    BuildUnified(),
                    BuildSideBySide(),
                    BuildPlaceholders(),
                    BuildTooLarge(),
                    BuildLongMessages(),
                    BuildLargeLayouts(),
                    BuildLongLine()
                )
        );
    }

    private static DiffLine Context(int oldLine, int newLine, string text) => new(DiffLineKind.Context, oldLine, newLine, text);

    private static DiffLine Deleted(int oldLine, string text) => new(DiffLineKind.Deleted, oldLine, null, text);

    private static DiffLine Added(int newLine, string text) => new(DiffLineKind.Added, null, newLine, text);

    // Three hunks of one C# file: an added using and a changed signature, a rewritten block, and a last line
    // whose comment text changes and which gains its final newline.
    private static FileDiff Sample() =>
        new(
            "src/Engine/GitRunner.cs",
            "src/Engine/GitRunner.cs",
            ChangeKind.Modified,
            false,
            "100644",
            "100644",
            null,
            [
                new DiffHunk(
                    1,
                    8,
                    1,
                    9,
                    "@@ -1,8 +1,9 @@",
                    [
                        Context(1, 1, "using System.Diagnostics;"),
                        Context(2, 2, "using System.Text;"),
                        Added(3, "using System.Threading.Channels;"),
                        Context(3, 4, ""),
                        Context(4, 5, "namespace Darkraise.Git.Execution;"),
                        Context(5, 6, ""),
                        Deleted(6, "public sealed class GitRunner(GitExecutable git)"),
                        Added(7, "public sealed class GitRunner(GitExecutable git, GitRunnerOptions? options = null)"),
                        Context(7, 8, "{"),
                        Context(8, 9, "    private readonly GitExecutable _git = git;"),
                    ]
                ),
                new DiffHunk(
                    40,
                    10,
                    41,
                    12,
                    "@@ -40,10 +41,12 @@ public sealed class GitRunner",
                    [
                        Context(
                            40,
                            41,
                            "    public async Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken ct = default)"
                        ),
                        Context(41, 42, "    {"),
                        Deleted(42, "        var process = Start(invocation, ct);"),
                        Deleted(43, "        var output = await process.ReadAllAsync(ct);"),
                        Added(43, "        using var process = Start(invocation, ct);"),
                        Added(44, "        var output = await process.ReadAllAsync(ct).ConfigureAwait(false);"),
                        Added(45, "        options?.Observer?.OnCompleted(process.Completed);"),
                        Context(44, 46, "        return new GitRunResult("),
                        Context(45, 47, "            invocation.Arguments,"),
                        Context(46, 48, "            process.ExitCode,"),
                        Context(47, 49, "            output,"),
                        Deleted(48, "            process.StandardError);"),
                        Added(50, "            process.StandardError"),
                        Added(51, "        );"),
                        Context(49, 52, "    }"),
                    ]
                ),
                new DiffHunk(
                    88,
                    3,
                    90,
                    3,
                    "@@ -88,3 +90,3 @@",
                    [
                        Context(88, 90, "    }"),
                        Context(89, 91, "}"),
                        Deleted(90, "// end of file"),
                        new DiffLine(DiffLineKind.NoNewlineMarker, null, null, "No newline at end of file"),
                        Added(92, "// end of GitRunner.cs"),
                    ]
                ),
            ],
            false
        );

    private static FileDiff Placeholder(string path, bool binary = false, bool truncated = false, string? newMode = null) =>
        new(path, path, ChangeKind.Modified, binary, "100644", newMode ?? "100644", null, [], truncated);

    private static Control BuildUnified()
    {
        var status = new Label { Text = "Click, shift-click or drag over changed lines.", TextColor = ThemeColor.Muted };
        var view = new DiffView
        {
            Height = 220,
            Diff = Sample(),
            AllowLineSelection = true,
            ShowHunkActions = true,
            HunkActions = [DiffHunkAction.Stage, DiffHunkAction.Discard],
        };
        view.SelectionChanged += (_, _) => status.Text = $"{view.SelectedLines.Count} line(s) selected";
        view.HunkActionRequested += (_, e) =>
        {
            var lines = view.SelectedLines.Count(line => line.Hunk == e.HunkIndex);
            status.Text =
                lines > 0
                    ? $"{e.Action} {lines} selected line(s) of hunk {e.HunkIndex + 1}"
                    : $"{e.Action} hunk {e.HunkIndex + 1}";
        };
        return Section("Unified, with hunk actions and line selection", UnifiedCode, view, status);
    }

    private static Control BuildSideBySide() =>
        Section(
            "Side by side",
            SideBySideCode,
            new DiffView
            {
                Height = 220,
                Diff = Sample(),
                Mode = DiffViewMode.SideBySide,
            }
        );

    private static Control BuildPlaceholders()
    {
        var status = new Label { Text = "", TextColor = ThemeColor.Muted };
        var large = new DiffView { Height = 80, Diff = Placeholder("data/large.json", truncated: true) };
        large.ShowFullDiffRequested += (_, _) => status.Text = "Show anyway: the host reloads the diff without limits.";
        return Section(
            "Placeholders",
            PlaceholderCode,
            new DiffView { Height = 80, EmptyText = "Select a file to see its changes." },
            new DiffView { Height = 80, Diff = Placeholder("assets/logo.png", binary: true) },
            large,
            status,
            new DiffView { Height = 80, Diff = Placeholder("tools/build.sh", newMode: "100755") }
        );
    }

    private static Control BuildTooLarge()
    {
        var status = new Label { Text = "The button stays busy for two seconds.", TextColor = ThemeColor.Muted };
        var view = new DiffView
        {
            Height = 80,
            Diff = Placeholder("data/generated.json", truncated: true),
            TooLargeText = "This diff is too large to show here.",
            TooLargeAction = DiffTooLargeAction.OpenExternally,
            OpenExternallyText = "Open as patch",
            OpenExternally = async token =>
            {
                await Task.Delay(TimeSpan.FromSeconds(2), token);
                status.Text = "The host opened the patch in its editor.";
            },
        };
        return Section("Too large, opened outside the view", TooLargeCode, view, status);
    }

    private const string StatusError =
        "Could not read the status: error: bad signature 0x00000000 fatal: index file corrupt "
        + "C:/Users/someone/source/repos/a-repository-with-a-rather-long-name/.git/index "
        + "fatal: unable to read C:/Users/someone/source/repos/a-repository-with-a-rather-long-name/.git/objects/pack/"
        + "pack-6f1b3c9e2d4a5b7c8e9f0a1b2c3d4e5f6a7b8c9d.idx";

    private static Control BuildLongMessages() =>
        Section(
            "A long placeholder message",
            LongMessageCode,
            new DiffView
            {
                Height = 120,
                Width = 420,
                EmptyText = StatusError,
            },
            new DiffView
            {
                Height = 60,
                Width = 420,
                EmptyText = StatusError,
            },
            new DiffView
            {
                Height = 140,
                Width = 420,
                Diff = Placeholder("data/generated.json", truncated: true),
                TooLargeText =
                    "This diff is too large to show here: its 48,000 changed lines would slow the view down, so it is "
                    + "left out. Show it anyway, or open it in an editor.",
            }
        );

    private static Control BuildLargeLayouts()
    {
        var firstRead = new Lazy<bool>(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(30));
            return true;
        });
        return Section(
            "Large layouts, built off the UI thread",
            LargeLayoutCode,
            new DiffView { Height = 80, Diff = Large(() => _ = firstRead.Value) },
            new DiffView
            {
                Height = 80,
                Diff = Large(() => throw new InvalidOperationException("The demo's diff cannot be read.")),
            }
        );
    }

    private static Control BuildLongLine()
    {
        // 494,000 characters: under the size that moves the layout off the UI thread, so the page opens laid out.
        var text = string.Concat(Enumerable.Range(0, 26_000).Select(i => $"{{\"id\":{i:D5},\"v\":1}},"));
        var diff = Placeholder("dist/bundle.json") with
        {
            Hunks = [new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Deleted(1, text), Added(1, "[" + text[1..])])],
        };
        return Section(
            "A 500 KB line",
            LongLineCode,
            new DiffView { Height = 80, Diff = diff },
            new Label
            {
                Text = "Shift+wheel or the scrollbar along the bottom scrolls the line sideways.",
                TextColor = ThemeColor.Muted,
            }
        );
    }

    private static FileDiff Large(Action beforeRead) =>
        Placeholder("data/rows.csv") with
        {
            Hunks =
            [
                new DiffHunk(
                    1,
                    GeneratedLines.LineCount,
                    1,
                    GeneratedLines.LineCount,
                    $"@@ -1,{GeneratedLines.LineCount} +1,{GeneratedLines.LineCount} @@",
                    new GeneratedLines(beforeRead)
                ),
            ],
        };

    // Enough lines that only the view's background build reads them, each read running the given action first: it makes
    // that build slow or makes it fail.
    private sealed class GeneratedLines(Action beforeRead) : IReadOnlyList<DiffLine>
    {
        public const int LineCount = 200_000;

        public int Count => LineCount;

        public DiffLine this[int index]
        {
            get
            {
                beforeRead();
                return Context(index + 1, index + 1, $"row {index + 1}");
            }
        }

        public IEnumerator<DiffLine> GetEnumerator()
        {
            for (var i = 0; i < Count; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
