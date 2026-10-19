namespace Darkraise.Git.Editing;

public enum EditorRequestKind
{
    RebaseTodo,
    CommitMessage,
    Other,
}

public sealed record EditorRequest(string OperationId, string FilePath, EditorRequestKind Kind);

// The host's editor UI. Edit the file at FilePath in place, then return true to let git go on, or false to cancel,
// which makes git abort the command. Honour the token: it is cancelled on timeout, when the server closes, and when
// the helper goes away because the git run was cancelled.
public interface IGitEditor
{
    Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken);
}

internal static class EditorProtocol
{
    // Both separators on every OS: EditorClient sends Path.GetFullPath, which uses '\' on Windows, while
    // Path.GetFileName splits only on '/' elsewhere, so the result would otherwise depend on the server's OS.
    private static readonly char[] Separators = ['/', '\\'];

    // git names the file after its purpose: the interactive rebase to-do list, or the message of a commit, reword,
    // squash or merge. Anything else (a tag message, a hunk to edit) is Other.
    internal static EditorRequestKind Classify(string filePath) =>
        filePath[(filePath.LastIndexOfAny(Separators) + 1)..].ToUpperInvariant() switch
        {
            "GIT-REBASE-TODO" => EditorRequestKind.RebaseTodo,
            "COMMIT_EDITMSG" or "MERGE_MSG" or "SQUASH_MSG" => EditorRequestKind.CommitMessage,
            _ => EditorRequestKind.Other,
        };
}
