using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Git.Layout;

public enum ObjectFormat
{
    Sha1,
    Sha256,
}

public enum RefStorage
{
    Files,
    Reftable,
}

public sealed record RepositoryLayout(
    string? WorkTree,
    string GitDir,
    string CommonDir,
    bool IsBare,
    bool IsLinkedWorktree,
    bool IsSubmodule,
    ObjectFormat ObjectFormat,
    RefStorage RefStorage
)
{
    public string CommandDirectory => WorkTree ?? GitDir;

    internal int ObjectIdHexLength => ObjectFormat == ObjectFormat.Sha256 ? 64 : 40;
}

public enum RepositoryOpenError
{
    None,
    NotFound,
    NotARepository,
    DubiousOwnership,
    GitFailed,
}

public sealed record RepositoryOpenResult(RepositoryLayout? Layout, RepositoryOpenError Error, string? Message)
{
    [MemberNotNullWhen(true, nameof(Layout))]
    public bool Success => Layout is not null;
}
