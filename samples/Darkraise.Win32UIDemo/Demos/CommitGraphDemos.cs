namespace Darkraise.Win32UIDemo.Demos;

using System.Globalization;
using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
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

    private const string DecorationsCode = """
        // Both hooks run at paint time for the visible rows only.
        graph.AvatarSource = row => avatars.GetValueOrDefault(row.Author);   // null paints the initial
        graph.Badge = row => signatures.TryGetValue(row.Sha, out var signer)
            ? new CommitGraphBadge("Verified", tokens.Success.Base, $"Good signature from {signer}")
            : null;

        // Avatars that arrive later (downloaded, decoded): store them, then repaint.
        avatars[author] = ImageSource.FromBytes(png);
        graph.InvalidateDecorations();
        """;

    private const string PeopleAndDatesCode = """
        // One person looks the same here and in an Avatar with UseIdentityColor and the same IdentityKey.
        graph.AvatarLookFor = row => new AvatarLook(InitialsOf(row.Author), row.Author.ToLowerInvariant());

        // Ages instead of dates, the exact time in a tool tip over the date's text.
        graph.DateFormatter = when => Age(now - when);
        graph.DateTooltipFor = row => row.When.ToString("dddd, d MMMM yyyy HH:mm zzz", CultureInfo.InvariantCulture);

        // The ages move with the clock: take every one from the same "now", then repaint.
        now = DateTimeOffset.Now;
        graph.InvalidateDecorations();
        """;

    private const string BadgeIconsCode = """
        // One icon per kind of ref badge; null draws none. Without the hook the graph uses its own icons.
        graph.BadgeIconFor = kind => kind switch
        {
            RefBadgeKind.LocalBranch or RefBadgeKind.CurrentBranch => IconKind.GitBranch,
            RefBadgeKind.Tag => IconKind.Bookmark,
            _ => null,
        };
        """;

    private const string FlatCode = """
        var graph = new CommitGraph
        {
            ChipFill = ChipFill.Solid,        // opaque chips blended from the lane colour
            MeasureColumns = true,            // author, SHA and date columns fit their text
            Rows = rows,                      // rows with HasBody show a return arrow after a whole subject
            Badge = row => signed.Contains(row.Sha)
                ? new CommitGraphBadge("Verified", tokens.Success.Base, "Good signature", IconKind.ShieldCheck)
                : null,
        };
        """;

    private const string StashCode = """
        // A stash row goes above its base; its lane parent is the next stash on that base, so they share one lane.
        var rows = LaneLayoutBuilder.Compute([("s0", ["s1"]), ("s1", ["c9"]), .. commits]);
        new CommitGraphRow(stash.Sha, ..., [new RefBadge("stash@{0}", RefBadgeKind.Stash, -1)], IsHead: false, IsStash: true);

        graph.RevealMargin = 2;   // a row selected by code or the keyboard keeps two rows beyond it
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
                    BuildPalette(),
                    BuildDecorations(),
                    BuildPeopleAndDates(),
                    BuildBadgeIcons(),
                    BuildStashes(),
                    BuildFlat()
                )
        );
    }

    // A feature branch and a hotfix merged back into main, then twenty linear commits so the list scrolls.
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

    private static Control BuildStashes()
    {
        SampleCommit[] stashes =
        [
            new("s0", "half-done rename", "Ada Lovelace", ["s1"], [new RefBadge("stash@{0}", RefBadgeKind.Stash, -1)]),
            new("s1", "fix: sidebar width", "Ada Lovelace", ["c9"], [new RefBadge("stash@{1}", RefBadgeKind.Stash, -1)]),
        ];
        var rows = Rows([.. stashes, .. Commits()]);
        for (var i = 0; i < stashes.Length; i++)
            rows[i] = rows[i] with { IsStash = true, IsHead = false };
        var graph = new CommitGraph
        {
            Height = 220,
            RevealMargin = 2,
            Rows = rows,
        };
        return Section("Stash rows (IsStash) and RevealMargin", StashCode, graph);
    }

    private static CommitGraphRow[] Rows() => Rows(Commits());

    private static CommitGraphRow[] Rows(SampleCommit[] commits)
    {
        var layout = LaneLayoutBuilder.Compute(commits.Select(commit => (commit.Sha, (IReadOnlyList<string>)commit.Parents)));
        var start = new DateTimeOffset(2026, 10, 5, 18, 0, 0, TimeSpan.FromHours(7));
        return commits
            .Select(
                (commit, i) =>
                {
                    var sha = string.Concat(Enumerable.Repeat(unchecked((uint)(i + 1) * 0x9E3779B1u).ToString("x8"), 5));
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

    private static Control BuildFlat()
    {
        var graph = new CommitGraph
        {
            Height = 220,
            ChipFill = ChipFill.Solid,
            MeasureColumns = true,
            Rows = Rows().Select((row, i) => row with { HasBody = i % 2 == 0 }).ToArray(),
            Badge = row =>
                row.Author == "Grace Hopper"
                    ? new CommitGraphBadge(
                        "Verified",
                        ThemeManager.Current.Success.Base,
                        $"Good signature from {row.Author}",
                        IconKind.ShieldCheck
                    )
                    : null,
        };
        return Section("Solid chips, measured columns, body and signature icons", FlatCode, graph);
    }

    // A diagonal two-colour gradient per author, so a painted avatar is easy to tell from the initial it replaces.
    private static ImageSource Picture(byte red, byte green, byte blue)
    {
        const int size = 32;
        var rgb = new byte[size * size * 3];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var shade = (x + y) / (2f * size);
                var i = (y * size + x) * 3;
                rgb[i] = (byte)(red * (1f - shade) + 255 * shade * 0.4f);
                rgb[i + 1] = (byte)(green * (1f - shade) + 255 * shade * 0.4f);
                rgb[i + 2] = (byte)(blue * (1f - shade) + 255 * shade * 0.4f);
            }
        }
        return ImageSource.FromBytes(PngEncoder.EncodeRgb(rgb, size, size))!;
    }

    private static Control BuildPeopleAndDates()
    {
        var rows = Rows();
        // A fixed clock, so two captures of the page are the same.
        var now = rows[0].When.AddMinutes(20);
        var graph = new CommitGraph
        {
            Height = 220,
            MeasureColumns = true,
            Rows = rows,
            AvatarLookFor = row => new AvatarLook(InitialsOf(row.Author), row.Author.ToLowerInvariant()),
            DateFormatter = when => Age(now - when),
            DateTooltipFor = row => row.When.ToString("dddd, d MMMM yyyy HH:mm zzz", CultureInfo.InvariantCulture),
        };
        var people = new Inline { Gap = StackGap.Sm };
        foreach (var author in rows.Select(row => row.Author).Distinct())
            people.Add(
                new Avatar
                {
                    Initials = InitialsOf(author),
                    IdentityKey = author.ToLowerInvariant(),
                    UseIdentityColor = true,
                    Size = Avatar.AvatarSize.Sm,
                }
            );
        var later = new Button { Text = "One hour later", Variant = ButtonVariant.Secondary };
        later.Click += () =>
        {
            now = now.AddHours(1);
            graph.InvalidateDecorations();
        };
        var note = new Label { Text = "Rest the pointer on a date for the exact time.", TextColor = ThemeColor.Muted };
        return Section(
            "Identity avatars, ages and date tool tips (AvatarLookFor, DateFormatter, DateTooltipFor)",
            PeopleAndDatesCode,
            graph,
            people,
            later,
            note
        );
    }

    private static Control BuildBadgeIcons()
    {
        var graph = new CommitGraph
        {
            Height = 220,
            Rows = Rows(),
            BadgeIconFor = kind =>
                kind switch
                {
                    RefBadgeKind.LocalBranch or RefBadgeKind.CurrentBranch => IconKind.GitBranch,
                    RefBadgeKind.Tag => IconKind.Bookmark,
                    _ => null,
                },
        };
        return Section("Ref badge icons (BadgeIconFor)", BadgeIconsCode, graph);
    }

    private static string InitialsOf(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word => word[0]));

    private static string Age(TimeSpan age) =>
        age.TotalHours < 1 ? $"{(int)age.TotalMinutes} minutes ago"
        : age.TotalHours < 2 ? "1 hour ago"
        : age.TotalDays < 1 ? $"{(int)age.TotalHours} hours ago"
        : age.TotalDays < 2 ? "1 day ago"
        : $"{(int)age.TotalDays} days ago";

    private static Control BuildDecorations()
    {
        var rows = Rows();
        var avatars = new Dictionary<string, ImageSource> { ["Ada Lovelace"] = Picture(214, 92, 120) };
        var later = new Dictionary<string, ImageSource>
        {
            ["Grace Hopper"] = Picture(70, 130, 220),
            ["Alan Turing"] = Picture(60, 170, 110),
            ["Linus Torvalds"] = Picture(230, 170, 50),
        };
        var graph = new CommitGraph
        {
            Height = 220,
            Rows = rows,
            AvatarSource = row => avatars.GetValueOrDefault(row.Author),
            Badge = row =>
            {
                var tokens = ThemeManager.Current;
                return row.Author switch
                {
                    "Grace Hopper" => new CommitGraphBadge("Verified", tokens.Success.Base, $"Good signature from {row.Author}"),
                    "Alan Turing" => new CommitGraphBadge(
                        "Unknown key",
                        tokens.Warning.Base,
                        "Signed with a key that is not trusted"
                    ),
                    _ => null,
                };
            },
        };
        var status = new Label { Text = "One avatar loaded; the others show initials.", TextColor = ThemeColor.Muted };
        var load = new Button { Text = "Load the other avatars", Variant = ButtonVariant.Secondary };
        load.Click += () =>
        {
            foreach (var (author, image) in later)
                avatars[author] = image;
            graph.InvalidateDecorations();
            status.Text = "Every avatar loaded.";
        };
        return Section("Avatars and signature badges (AvatarSource, Badge)", DecorationsCode, graph, load, status);
    }
}
