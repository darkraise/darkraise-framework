namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class CommitGraphDemos
{
    private const string DefaultCode = """
        var layout = LaneLayoutBuilder.Compute(commits);   // (sha, parents) in topological order
        var graph = new CommitGraph
        {
            Height = 320,
            Rows = commits.Select((c, i) => new CommitGraphRow(
                c.Sha, c.Sha[..8], c.Subject, c.Author, c.When, layout[i], c.Badges, IsHead: i == 0)).ToArray(),
        };
        graph.SelectionChanged += (_, _) => status.Text = graph.Rows[graph.SelectedIndex].Subject;
        """;

    private const string PaletteCode = """
        // Lane and badge colors default to the theme's chart palette; LaneColor maps them yourself.
        // Negative colors are free for badge kinds (here: tags).
        graph.LaneColor = color =>
        {
            var tokens = ThemeManager.Current;
            if (color < 0)
                return tokens.ForegroundMuted;
            Color[] lanes = [tokens.Primary.Base, tokens.Success.Base, tokens.Warning.Base, tokens.Info.Base, tokens.Destructive.Base];
            return lanes[color % lanes.Length];
        };
        """;

    private sealed record SampleCommit(string Sha, string Subject, string Author, string[] Parents, RefBadge[] Badges);

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "CommitGraph",
            IconKind.GitCommitVertical,
            () =>
                Page(
                    "CommitGraph",
                    "Virtualized commit list with graph lanes, ref badges, author, SHA and date columns. "
                        + "Click to select, double-click or Enter to activate, right-click or the Menu key for a context menu.",
                    BuildDefault(),
                    BuildPalette()
                )
        );
    }

    // Two feature branches and a hotfix merged back into main, then twenty linear commits so the list scrolls.
    private static SampleCommit[] Commits()
    {
        var commits = new List<SampleCommit>
        {
            new(
                "c9",
                "Merge branch 'feature/graph'",
                "Ada Lovelace",
                ["c8", "f3"],
                [
                    new RefBadge("HEAD", RefBadgeKind.Head, 0),
                    new RefBadge("main", RefBadgeKind.CurrentBranch, 0),
                    new RefBadge("origin/main", RefBadgeKind.RemoteBranch, 0),
                ]
            ),
            new(
                "f3",
                "feat(graph): paint hollow merge dots",
                "Grace Hopper",
                ["f2"],
                [new RefBadge("feature/graph", RefBadgeKind.LocalBranch, 1)]
            ),
            new("c8", "fix(log): keep the real parents", "Alan Turing", ["c7"], []),
            new(
                "f2",
                "feat(graph): colour lanes from the palette",
                "Grace Hopper",
                ["f1"],
                [new RefBadge("wip", RefBadgeKind.Stash, -1)]
            ),
            new("c7", "Merge branch 'hotfix'", "Ada Lovelace", ["c6", "h1"], []),
            new("h1", "fix: guard against empty rows", "Linus Torvalds", ["c6"], [new RefBadge("v0.9.1", RefBadgeKind.Tag, -1)]),
            new("f1", "feat(graph): lay out the first lanes", "Grace Hopper", ["c6"], []),
            new(
                "c6",
                "docs: describe the lane layout",
                "Margaret Hamilton",
                ["c5"],
                [new RefBadge("v0.9", RefBadgeKind.Tag, -1)]
            ),
        };
        for (var i = 5; i >= 1; i--)
            commits.Add(
                new(
                    $"c{i}",
                    $"refactor(engine): step {i} of the runner rewrite",
                    i % 2 == 0 ? "Alan Turing" : "Barbara Liskov",
                    i > 1 ? [$"c{i - 1}"] : ["r15"],
                    []
                )
            );
        for (var i = 15; i >= 1; i--)
            commits.Add(new($"r{i}", $"chore: housekeeping {i}", "Dennis Ritchie", i > 1 ? [$"r{i - 1}"] : [], []));
        return commits.ToArray();
    }

    private static CommitGraphRow[] Rows()
    {
        var commits = Commits();
        var layout = LaneLayoutBuilder.Compute(commits.Select(commit => (commit.Sha, (IReadOnlyList<string>)commit.Parents)));
        var start = new DateTimeOffset(2026, 10, 5, 18, 0, 0, TimeSpan.FromHours(7));
        return commits
            .Select(
                (commit, i) =>
                {
                    var sha = string.Concat(Enumerable.Repeat(commit.Sha.PadLeft(4, '0'), 10));
                    return new CommitGraphRow(
                        sha,
                        sha[..8],
                        commit.Subject,
                        commit.Author,
                        start.AddHours(-3 * i),
                        layout[i],
                        commit.Badges,
                        i == 0
                    );
                }
            )
            .ToArray();
    }

    private static Control BuildDefault()
    {
        var status = new Label { Text = "Selected: none", TextColor = ThemeColor.Muted };
        var graph = new CommitGraph { Height = 320, Rows = Rows() };
        graph.SelectionChanged += (_, _) =>
            status.Text = graph.SelectedIndex < 0 ? "Selected: none" : $"Selected: {graph.Rows[graph.SelectedIndex].Subject}";
        graph.RowActivated += (_, e) => status.Text = $"Activated: {graph.Rows[e.Index].ShortSha}";
        graph.ContextMenuRequested += (_, e) => status.Text = $"Context menu for {graph.Rows[e.Index].ShortSha}";
        graph.SelectedIndex = 0;
        return Section("Lanes, merges and ref badges", DefaultCode, graph, status);
    }

    private static Control BuildPalette()
    {
        var graph = new CommitGraph
        {
            Height = 220,
            Rows = Rows(),
            LaneColor = color =>
            {
                var tokens = ThemeManager.Current;
                if (color < 0)
                    return tokens.ForegroundMuted;
                Color[] lanes =
                [
                    tokens.Primary.Base,
                    tokens.Success.Base,
                    tokens.Warning.Base,
                    tokens.Info.Base,
                    tokens.Destructive.Base,
                ];
                return lanes[color % lanes.Length];
            },
        };
        return Section("Custom lane palette (LaneColor)", PaletteCode, graph);
    }
}
