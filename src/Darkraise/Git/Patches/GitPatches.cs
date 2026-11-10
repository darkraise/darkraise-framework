using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Patches;

// Patches are applied with "git apply", not "git am": apply has the --check and --3way the host offers, never
// commits behind the user's back, and leaves a 3-way conflict as unmerged index entries that GitConflicts resolves.
// An am session would be invisible to OperationStateReader, which reports am sessions as None.
public static class GitPatches
{
    // One file per commit, numbered in the order given (0001 is shas[0]); merge commits produce no patch, so Files
    // can be shorter than shas. Files are full paths; outputDirectory is created when missing and resolves against
    // layout.CommandDirectory when relative; a patch file of the same name already there is overwritten. Files is
    // empty when git fails.
    public static async Task<(GitOperationResult Result, IReadOnlyList<string> Files)> FormatAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> shas,
        string outputDirectory,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(shas);
        ArgumentException.ThrowIfNullOrEmpty(outputDirectory);
        if (shas.Count == 0)
            throw new ArgumentException("At least one commit is required.", nameof(shas));
        foreach (var sha in shas)
        {
            // Full object ids only: --stdin reads a line starting with '-' as an option, "^x" or "a..b" would change
            // which commits are written, and a shorter hex string that is also a ref name means the ref.
            if (sha is null || sha.Length != layout.ObjectIdHexLength || !sha.All(char.IsAsciiHexDigit))
                throw new ArgumentException($"'{sha}' is not a full commit id.", nameof(shas));
        }

        // With one revision format-patch means "everything since it", hence --max-count; --no-walk=unsorted writes
        // the revisions in the reverse of the order they were read, hence the reversed input.
        var commits = shas.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var input = new StringBuilder();
        for (var i = commits.Length - 1; i >= 0; i--)
            input.Append(commits[i]).Append('\n');
        var directory = Path.GetFullPath(outputDirectory, layout.CommandDirectory);
        var run = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    [
                        "format-patch",
                        "-o",
                        directory,
                        "--max-count=" + commits.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        "--stdin",
                        "--no-walk=unsorted",
                    ]
                )
                {
                    StandardInput = Encoding.UTF8.GetBytes(input.ToString()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        IReadOnlyList<string> files = run.Success
            ? run
                .OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => Path.GetFullPath(line, layout.CommandDirectory))
                .ToArray()
            : [];
        return (GitOperationResult.From(run), files);
    }

    // check: report whether the patch applies, changing nothing. threeWay: fall back to a three-way merge, which
    // updates the index too and leaves conflicts as unmerged entries. Otherwise the patch changes the work tree only.
    // A three-way check that would conflict exits 0, so it is reported as Conflict here.
    public static async Task<GitOperationResult> ApplyAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string patchPath,
        bool check,
        bool threeWay,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(patchPath);

        var arguments = new List<string> { "apply" };
        if (check)
            arguments.Add("--check");
        if (threeWay)
            arguments.Add("--3way");
        arguments.AddRange(["--end-of-options", Path.GetFullPath(patchPath, layout.CommandDirectory)]);
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments) { IsRead = check }, cancellationToken)
            .ConfigureAwait(false);

        if (run.Success && threeWay && run.StandardError.Contains("' with conflicts.", StringComparison.Ordinal))
            return new GitOperationResult(run, GitErrorKind.Conflict);
        return GitOperationResult.From(run);
    }
}
