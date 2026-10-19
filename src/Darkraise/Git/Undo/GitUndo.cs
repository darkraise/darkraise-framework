using System.Text.RegularExpressions;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Reflog;
using Darkraise.Git.Refs;
using Darkraise.Git.State;

namespace Darkraise.Git.Undo;

// BranchDelete, Discard and StashDrop come from the host's own backup log; ReadAsync produces the other five.
public enum UndoKind
{
    Reset,
    Rebase,
    Merge,
    Amend,
    Checkout,
    BranchDelete,
    Discard,
    StashDrop,
}

// Reference is "HEAD" (a checkout, or a change made on a detached HEAD) or the branch the change moved
// ("refs/heads/<name>"). RestoreTarget is the commit that ref held before, or for a checkout the branch name or
// commit HEAD left. ResultSha is where the change left Reference. Description is git's reflog message.
public sealed record UndoEntry(
    UndoKind Kind,
    string Description,
    string Reference,
    string RestoreTarget,
    string ResultSha,
    DateTimeOffset When
);

public static partial class GitUndo
{
    private const string HeadsPrefix = "refs/heads/";

    // Walks the HEAD reflog newest first and keeps track of the branch HEAD was on at each entry: a checkout means
    // the entries before it ran on the branch it left, and a rebase runs on a detached HEAD between its start and its
    // finish. A rebase's restore target is the branch's tip before the rebase, read from the branch's own reflog.
    // Entries that changed nothing (stash's "reset: moving to HEAD") and plain commits are left out. Bisect's steps
    // are listed as ordinary checkouts; UndoAsync refuses them while the session is still in progress.
    public static async Task<IReadOnlyList<UndoEntry>> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int maxCount = 50,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);

        var refs = await RefStore.ReadAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        if (refs.Head.IsUnborn)
            return [];

        var readCount = Math.Max(200, maxCount * 4);
        var log = await GitReflog.ReadAsync(runner, layout, "HEAD", readCount, cancellationToken).ConfigureAwait(false);
        var operation = OperationStateReader.Read(layout);
        string? branch = refs.Head.IsDetached ? null : refs.Head.Branch;
        string? rebasing = operation.Kind == OperationKind.Rebase ? operation.HeadName : null;
        string? rebasedFrom = null;
        var branchLogs = new Dictionary<string, IReadOnlyList<ReflogEntry>>(StringComparer.Ordinal);
        var entries = new List<UndoEntry>();

        foreach (var entry in log)
        {
            if (entries.Count == maxCount)
                break;

            var message = entry.Message;
            var rebase = RebaseStep().Match(message);
            if (rebase.Success)
            {
                // The steps in between (pick, reword, squash, continue...) run on a detached HEAD and move no branch.
                var step = rebase.Groups["step"].Value;
                if (step is not ("start" or "finish" or "abort"))
                    continue;
                if (step == "start")
                {
                    // "git rebase <upstream> <branch>" run from another branch writes no checkout of <branch>, so HEAD
                    // was on the rebased branch only when the start left that branch's pre-rebase tip; otherwise the
                    // branch is unknown and the entries before it name HEAD.
                    branch =
                        rebasing is not null && rebasedFrom is not null && entry.PreviousSha == rebasedFrom ? rebasing : null;
                    rebasing = null;
                    rebasedFrom = null;
                    continue;
                }

                var returning = ReturningTo().Match(rebase.Groups["rest"].Value);
                rebasing = returning.Success ? returning.Groups["branch"].Value : null;
                // An abort returns HEAD to the branch's tip from before the rebase.
                rebasedFrom = step == "abort" ? entry.Sha : null;
                branch = null;
                if (step == "finish" && rebasing is not null)
                {
                    var tip = await PreRebaseTipAsync(
                            runner,
                            layout,
                            refs,
                            rebasing,
                            entry.Sha,
                            readCount,
                            branchLogs,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    rebasedFrom = tip;
                    if (tip is not null && tip != entry.Sha)
                        entries.Add(new UndoEntry(UndoKind.Rebase, message, HeadsPrefix + rebasing, tip, entry.Sha, entry.When));
                }
                continue;
            }

            var checkout = Checkout().Match(message);
            if (checkout.Success)
            {
                var from = checkout.Groups["from"].Value;
                entries.Add(new UndoEntry(UndoKind.Checkout, message, "HEAD", from, entry.Sha, entry.When));
                branch = IsObjectId(from) ? null : from;
                continue;
            }

            if (Classify(message) is { } kind && !IsNone(entry.PreviousSha) && entry.PreviousSha != entry.Sha)
            {
                var reference = branch is null ? "HEAD" : HeadsPrefix + branch;
                entries.Add(new UndoEntry(kind, message, reference, entry.PreviousSha, entry.Sha, entry.When));
            }
        }

        return entries;
    }

    internal static UndoKind? Classify(string message)
    {
        if (message.StartsWith("reset: moving to ", StringComparison.Ordinal))
            return UndoKind.Reset;
        if (message.StartsWith("commit (amend): ", StringComparison.Ordinal))
            return UndoKind.Amend;
        if (message.StartsWith("commit (merge): ", StringComparison.Ordinal) || Merge().IsMatch(message))
            return UndoKind.Merge;
        return null;
    }

    // The branch reflog holds one entry for the whole rebase, "<action> (finish): refs/heads/<branch> onto <sha>",
    // whose old value is the tip before the rebase.
    private static async Task<string?> PreRebaseTipAsync(
        GitRunner runner,
        RepositoryLayout layout,
        RefSnapshot refs,
        string branch,
        string rebasedSha,
        int readCount,
        Dictionary<string, IReadOnlyList<ReflogEntry>> branchLogs,
        CancellationToken cancellationToken
    )
    {
        var reference = HeadsPrefix + branch;
        if (!refs.Refs.Any(r => r.Name == reference))
            return null;
        if (!branchLogs.TryGetValue(branch, out var log))
        {
            log = await GitReflog.ReadAsync(runner, layout, reference, readCount, cancellationToken).ConfigureAwait(false);
            branchLogs[branch] = log;
        }
        foreach (var entry in log)
        {
            if (entry.Sha == rebasedSha && BranchFinish().IsMatch(entry.Message) && !IsNone(entry.PreviousSha))
                return entry.PreviousSha;
        }
        return null;
    }

    private static bool IsObjectId(string value) => value.Length is 40 or 64 && value.All(char.IsAsciiHexDigitLower);

    // A reflog entry that created its ref has no old value: all zeros (or empty, however the reader renders it).
    private static bool IsNone(string sha) => sha.All(c => c == '0');

    // Every entry a rebase writes: "rebase (start): checkout main", "rebase (pick): subject",
    // "rebase -i (finish): returning to refs/heads/topic", "pull --rebase origin main (abort): returning to ...".
    [GeneratedRegex(@"^[^:(]*\brebase\b[^:(]* \((?<step>[^)]+)\): (?<rest>.*)$")]
    private static partial Regex RebaseStep();

    [GeneratedRegex(@"^returning to refs/heads/(?<branch>\S+)$")]
    private static partial Regex ReturningTo();

    [GeneratedRegex(@"^[^:(]*\brebase\b[^:(]* \(finish\): refs/heads/\S+ onto \S+$")]
    private static partial Regex BranchFinish();

    [GeneratedRegex(@"^checkout: moving from (?<from>\S+) to \S")]
    private static partial Regex Checkout();

    // "merge topic: Fast-forward", "merge topic: Merge made by the 'ort' strategy.", "pull: Fast-forward",
    // "pull origin main: Merge made by the 'ort' strategy."
    [GeneratedRegex(@"^(merge|pull)\b[^:]*: ")]
    private static partial Regex Merge();
}
