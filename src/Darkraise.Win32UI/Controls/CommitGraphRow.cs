using Darkraise.Git.Graph;

namespace Darkraise.Win32UI.Controls;

public enum RefBadgeKind
{
    LocalBranch,
    CurrentBranch,
    RemoteBranch,
    Tag,
    Stash,
    Worktree,
    Head,
}

public sealed record RefBadge(string Text, RefBadgeKind Kind, int Color);

/// <summary>One row of a <see cref="CommitGraph"/>. A stash row (<see cref="IsStash"/>) has a hollow square node and a
/// muted subject.</summary>
public sealed record CommitGraphRow(
    string Sha,
    string ShortSha,
    string Subject,
    string Author,
    DateTimeOffset When,
    GraphRow Graph,
    IReadOnlyList<RefBadge> Refs,
    bool IsHead,
    bool HasBody = false,
    bool IsStash = false
);

public sealed class CommitGraphRowEventArgs(int index) : EventArgs
{
    public int Index { get; } = index;
}
