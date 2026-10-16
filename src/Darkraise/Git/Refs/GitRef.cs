namespace Darkraise.Git.Refs;

public enum RefKind
{
    LocalBranch,
    RemoteBranch,
    Tag,
    Other,
}

public sealed record GitRef(
    string Name,
    RefKind Kind,
    string ShortName,
    string Target,
    string? PeeledTarget,
    string? SymbolicTarget
)
{
    public string CommitTarget => PeeledTarget ?? Target;
}

public sealed record HeadState(string? Sha, string? Branch, bool IsDetached)
{
    public bool IsUnborn => Sha is null;
}

public sealed record RefSnapshot(HeadState Head, IReadOnlyList<GitRef> Refs);
