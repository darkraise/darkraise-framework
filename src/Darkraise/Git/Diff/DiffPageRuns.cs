using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

// One git run of a page: its changes in the page's order, and the pathspecs that name them.
internal sealed record DiffRun(bool NoRenames, IReadOnlyList<FileChange> Changes, IReadOnlyList<string> Pathspecs);

// Splits a page's changes into git runs that print each as the caller lists it. Limited to a run's pathspecs, git could
// pair a plain add with a plain delete as a rename, so those run without rename detection and the renames run with it.
internal static class DiffPageRuns
{
    internal const int MaxRuns = 8;

    // Windows allows 32,767 characters for a whole command line.
    internal const int MaxArgumentCharacters = 24_000;

    // AllPlanned is false when the changes need more than MaxRuns kind switches; the rest belongs to the next page. A run
    // split only for its length does not count.
    internal static (IReadOnlyList<DiffRun> Runs, bool AllPlanned) Plan(
        IReadOnlyList<FileChange> changes,
        IReadOnlyList<string> fixedArguments
    )
    {
        var fixedCharacters = fixedArguments.Sum(Characters) + Characters("--");
        var runs = new List<DiffRun>();
        var runChanges = new List<FileChange>();
        var pathspecs = new List<string>();
        var characters = fixedCharacters;
        bool? noRenames = null;
        var kindRuns = 0;

        foreach (var change in changes)
        {
            var need = Need(change) ?? noRenames ?? false;
            string[] specs = change.OldPath is null ? [Literal(change.Path)] : [Literal(change.OldPath), Literal(change.Path)];
            var added = specs.Sum(Characters);
            var switches = need != noRenames;
            if (switches && kindRuns == MaxRuns)
            {
                CloseRun();
                return (runs, false);
            }
            if (switches || characters + added >= MaxArgumentCharacters)
                CloseRun();
            if (switches)
                kindRuns++;
            noRenames = need;
            runChanges.Add(change);
            pathspecs.AddRange(specs);
            characters += added;
        }
        CloseRun();
        return (runs, true);

        void CloseRun()
        {
            if (runChanges.Count == 0)
                return;
            runs.Add(new DiffRun(noRenames == true, [.. runChanges], [.. pathspecs]));
            runChanges.Clear();
            pathspecs.Clear();
            characters = fixedCharacters;
        }
    }

    // Null for a change that reads the same with rename detection on or off.
    private static bool? Need(FileChange change) =>
        change switch
        {
            { OldPath: not null } => false,
            { Kind: ChangeKind.Added or ChangeKind.Deleted } => true,
            _ => null,
        };

    private static string Literal(string path) => ":(literal)" + path;

    // An upper bound on the argument once quoted for a Windows command line: every character escaped, two quotes, a space.
    private static int Characters(string argument) => (2 * argument.Length) + 3;
}
