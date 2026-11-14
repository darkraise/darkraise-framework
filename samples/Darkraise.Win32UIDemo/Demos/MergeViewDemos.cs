namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class MergeViewDemos
{
    private const string ResolverCode = """
        var document = await GitConflicts.BuildDocumentAsync(runner, layout, path);
        var view = new MergeView { Height = 280, Document = document };   // the first conflict is current
        view.ChoicesChanged += (_, _) => status.Text = $"{view.UnresolvedCount} of {view.ConflictCount} unresolved";
        view.Choose(view.CurrentRegion, ConflictChoice.Theirs);           // what the Theirs button does
        view.SetCustom(view.CurrentRegion, editedLines);                  // the only way to Custom
        if (view.UnresolvedCount == 0)
            await GitConflicts.ResolveAsync(runner, layout, path, Encoding.UTF8.GetBytes(view.BuildResult()));
        """;

    private const string NoBaseCode = """
        // Both sides added lines where the common ancestor had none: no Base button.
        var view = new MergeView { Height = 120, Document = bothAdded };
        """;

    private const string EmptyCode = """
        new MergeView { Document = null, EmptyText = "Select a conflicted file to resolve it." };
        """;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "MergeView",
            IconKind.GitMerge,
            () =>
                Page(
                    "MergeView",
                    "Three-way conflict resolution for one file: common text full width, each conflict with its "
                        + "ours, base and theirs lines side by side and a button per resolution, and the chosen lines "
                        + "under it. N and P move between conflicts; wheel and arrow keys scroll.",
                    BuildResolver(),
                    BuildNoBase(),
                    BuildEmpty()
                )
        );
    }

    private static ConflictRegion Common(params string[] lines) => new(ConflictRegionKind.Common, lines, lines, lines);

    private static ConflictRegion Conflict(string[] ours, string[] @base, string[] theirs) =>
        new(ConflictRegionKind.Conflict, ours, @base, theirs);

    // Two conflicts in one settings file: a changed limit (theirs also added a line) and a changed carrier.
    private static ConflictDocument Sample() =>
        new(
            "config/shop.ini",
            [
                Common("[orders]", "currency = EUR"),
                Conflict(["max_items = 50"], ["max_items = 20"], ["max_items = 25", "max_notes = 5"]),
                Common("", "[shipping]"),
                Conflict(["carrier = dhl", "express = true"], ["carrier = ups"], ["carrier = fedex"]),
                Common("timeout = 30"),
            ],
            "\n"
        );

    // Both sides added a line where the common ancestor had none.
    private static ConflictDocument BothAdded() =>
        new(
            "config/features.ini",
            [Common("[features]"), Conflict(["dark_mode = on"], [], ["dark_mode = auto", "beta = off"])],
            "\n"
        );

    private static Control BuildResolver()
    {
        var status = new Label { TextColor = ThemeColor.Muted };
        var view = new MergeView { Height = 280, Document = Sample() };
        view.Choose(view.CurrentRegion, ConflictChoice.Theirs);
        void Report() =>
            status.Text =
                view.UnresolvedCount == 0
                    ? $"All {view.ConflictCount} conflicts resolved: {view.BuildResult().Count(c => c == '\n')} lines to write."
                    : $"Conflict {view.CurrentConflict + 1} of {view.ConflictCount} is current; {view.UnresolvedCount} unresolved.";
        view.ChoicesChanged += (_, _) => Report();
        view.CurrentConflictChanged += (_, _) => Report();
        Report();
        return Section("Resolving a file", ResolverCode, view, status);
    }

    private static Control BuildNoBase() =>
        Section("Lines both sides added", NoBaseCode, new MergeView { Height = 120, Document = BothAdded() });

    private static Control BuildEmpty() =>
        Section("No document", EmptyCode, new MergeView { Height = 80, EmptyText = "Select a conflicted file to resolve it." });
}
