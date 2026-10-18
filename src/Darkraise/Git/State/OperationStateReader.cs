using System.Globalization;
using Darkraise.Git.Layout;

namespace Darkraise.Git.State;

public enum OperationKind
{
    None,
    Merge,
    Rebase,
    CherryPick,
    Revert,
    Bisect,
}

public sealed record OperationState(OperationKind Kind, int? Step, int? Total, string? StoppedAt, string? Onto, string? HeadName);

// Reads the marker files git leaves in the per-worktree git dir; no git process is started.
public static class OperationStateReader
{
    private static readonly OperationState Idle = new(OperationKind.None, null, null, null, null, null);

    public static OperationState Read(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var gitDir = layout.GitDir;
        var merge = Path.Combine(gitDir, "rebase-merge");
        if (Directory.Exists(merge))
        {
            return new OperationState(
                OperationKind.Rebase,
                ReadNumber(Path.Combine(merge, "msgnum")),
                ReadNumber(Path.Combine(merge, "end")),
                ReadLine(Path.Combine(merge, "stopped-sha")),
                ReadLine(Path.Combine(merge, "onto")),
                BranchName(ReadLine(Path.Combine(merge, "head-name")))
            );
        }

        // rebase-apply also holds "git am" sessions, which mark themselves with an "applying" file.
        var apply = Path.Combine(gitDir, "rebase-apply");
        if (Directory.Exists(apply) && !File.Exists(Path.Combine(apply, "applying")))
        {
            return new OperationState(
                OperationKind.Rebase,
                ReadNumber(Path.Combine(apply, "next")),
                ReadNumber(Path.Combine(apply, "last")),
                ReadLine(Path.Combine(apply, "original-commit")),
                ReadLine(Path.Combine(apply, "onto")),
                BranchName(ReadLine(Path.Combine(apply, "head-name")))
            );
        }

        if (ReadLine(Path.Combine(gitDir, "MERGE_HEAD")) is { } mergeHead)
            return Idle with { Kind = OperationKind.Merge, StoppedAt = mergeHead };
        if (ReadLine(Path.Combine(gitDir, "CHERRY_PICK_HEAD")) is { } pick)
            return Idle with { Kind = OperationKind.CherryPick, StoppedAt = pick };
        if (ReadLine(Path.Combine(gitDir, "REVERT_HEAD")) is { } revert)
            return Idle with { Kind = OperationKind.Revert, StoppedAt = revert };

        // A multi-commit cherry-pick or revert keeps its to-do list after a stop that left no *_HEAD file.
        var todo = ReadLine(Path.Combine(gitDir, "sequencer", "todo"));
        if (todo is not null && todo.StartsWith("pick ", StringComparison.Ordinal))
            return Idle with { Kind = OperationKind.CherryPick };
        if (todo is not null && todo.StartsWith("revert ", StringComparison.Ordinal))
            return Idle with { Kind = OperationKind.Revert };

        if (File.Exists(Path.Combine(gitDir, "BISECT_LOG")) || File.Exists(Path.Combine(gitDir, "BISECT_START")))
            return Idle with
            {
                Kind = OperationKind.Bisect,
                HeadName = BisectBranch(ReadLine(Path.Combine(gitDir, "BISECT_START"))),
            };

        return Idle;
    }

    // "refs/heads/topic" becomes "topic"; "detached HEAD" means no branch.
    private static string? BranchName(string? headName) =>
        headName switch
        {
            null or "detached HEAD" => null,
            _ when headName.StartsWith("refs/heads/", StringComparison.Ordinal) => headName["refs/heads/".Length..],
            _ => headName,
        };

    // BISECT_START holds the branch bisect started from, or the commit id when HEAD was detached.
    private static string? BisectBranch(string? start) =>
        start is { Length: 40 or 64 } && start.All(char.IsAsciiHexDigitLower) ? null : start;

    private static int? ReadNumber(string path) =>
        int.TryParse(ReadLine(path), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    // The first non-empty line, or null when the file is missing or empty. git may be rewriting the file.
    private static string? ReadLine(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                var trimmed = line.Trim();
                if (trimmed.Length > 0)
                    return trimmed;
            }
            return null;
        }
        catch (Exception exception)
            when (exception is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
