using Darkraise.Git.Refs;

namespace Darkraise.Git.Log;

public sealed record GitSignature(string Name, string Email, DateTimeOffset When);

public sealed record CommitInfo(
    string Sha,
    IReadOnlyList<string> Parents,
    GitSignature Author,
    GitSignature Committer,
    string Subject,
    bool HasBody = false
);

public sealed record LogQuery(IReadOnlyList<string> Revisions, int? MaxCount = null)
{
    public IReadOnlyList<string> Paths { get; init; } = [];

    public bool Follow { get; init; }

    public string? MessagePattern { get; init; }

    public string? AuthorPattern { get; init; }

    public bool FirstParent { get; init; }

    public static LogQuery AllRefs(RefSnapshot refs)
    {
        ArgumentNullException.ThrowIfNull(refs);

        if (refs.Refs.Count == 0 && refs.Head.IsUnborn)
            return new LogQuery([]);

        var revisions = new List<string> { "--branches", "--remotes", "--tags" };
        if (!refs.Head.IsUnborn)
            revisions.Add("HEAD");
        return new LogQuery(revisions);
    }
}
