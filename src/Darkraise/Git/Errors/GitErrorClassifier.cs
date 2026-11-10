using Darkraise.Git.Execution;

namespace Darkraise.Git.Errors;

// Maps a failed run to the action the host offers. The runner forces LC_ALL=C.UTF-8, so git's messages are
// English. Checks run in order: the earlier ones name a cause that later, broader texts would also match.
public static class GitErrorClassifier
{
    private static readonly string[] AuthenticationTexts =
    [
        "Authentication failed",
        "could not read Username",
        "could not read Password",
        "terminal prompts disabled",
        "Permission denied (",
        "Permission denied, please try again",
        "HTTP Basic: Access denied",
        "Invalid username or password",
        "The requested URL returned error: 401",
        "The requested URL returned error: 403",
        "Host key verification failed",
    ];

    private static readonly string[] NetworkTexts =
    [
        "Could not resolve host",
        "Could not resolve hostname",
        "Failed to connect to",
        "Could not connect to server",
        "Connection timed out",
        "Connection refused",
        "Connection reset",
        "Network is unreachable",
        "Operation timed out",
        "ssh: connect to host",
    ];

    private static readonly string[] SigningTexts = ["gpg failed to sign", "Couldn't load public key", "signing failed"];

    private static readonly string[] FileLockedTexts = ["unable to unlink", "Permission denied", "Device or resource busy"];

    private static readonly string[] ConflictTexts =
    [
        "CONFLICT (",
        "Automatic merge failed",
        "could not apply",
        "you need to resolve your current index first",
        "because you have unmerged files",
        // git apply --3way: "Applied patch to '<path>' with conflicts."
        "' with conflicts.",
        "You must edit all merge conflicts",
    ];

    private static readonly string[] NonFastForwardTexts =
    [
        "(non-fast-forward)",
        "(fetch first)",
        "(stale info)",
        "(remote ref updated since checkout)",
        "Not possible to fast-forward",
        "Updates were rejected because",
    ];

    private static readonly string[] NothingToCommitTexts =
    [
        "nothing to commit",
        "nothing added to commit",
        "no changes added to commit",
    ];

    public static GitErrorKind Classify(GitRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Success)
            return GitErrorKind.None;

        var error = result.StandardError;
        var output = result.OutputText;
        if (Has(error, "detected dubious ownership"))
            return GitErrorKind.DubiousOwnership;
        if (Has(error, ".lock': File exists"))
            return GitErrorKind.IndexLocked;
        if (HasAny(error, AuthenticationTexts))
            return GitErrorKind.AuthenticationFailed;
        if (HasAny(error, NetworkTexts))
            return GitErrorKind.NetworkFailure;
        if (HasAny(error, SigningTexts))
            return GitErrorKind.SigningFailed;
        if (Has(error, "Filename too long"))
            return GitErrorKind.FilenameTooLong;
        if (HasAny(error, FileLockedTexts) || (Has(error, "git rm: '") && Has(error, "Invalid argument")))
            return GitErrorKind.FileLocked;
        if (HasAny(error, ConflictTexts) || HasAny(output, ConflictTexts))
            return GitErrorKind.Conflict;
        if (HasAny(error, NonFastForwardTexts))
            return GitErrorKind.NonFastForward;
        if (HasAny(output, NothingToCommitTexts))
            return GitErrorKind.NothingToCommit;
        if (IsHookFailure(result, error))
            return GitErrorKind.HookFailed;
        return GitErrorKind.Unknown;
    }

    // The lock file an IndexLocked failure names (index.lock, or a ref's .lock), as git printed it with forward
    // slashes, so the host checks and removes that file and no other. Null when the run names none.
    public static string? LockPath(GitRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        const string start = "Unable to create '";
        const string end = ".lock': File exists";
        var error = result.StandardError;
        var close = error.IndexOf(end, StringComparison.OrdinalIgnoreCase);
        if (close < 0)
            return null;
        var open = error.LastIndexOf(start, close, StringComparison.OrdinalIgnoreCase);
        return open < 0 ? null : error[(open + start.Length)..(close + ".lock".Length)];
    }

    // A failing pre-commit, commit-msg or pre-push hook prints only its own output, so the command and its
    // exit code are the evidence: git commit exits 1 for a hook, and a push a hook stopped names no ref as rejected.
    private static bool IsHookFailure(GitRunResult result, string error)
    {
        if (Has(error, "hook declined"))
            return true;

        var command = Subcommand(result.Arguments);
        if (command == "commit")
            return result.ExitCode == 1 && !Has(error, "Aborting commit");
        // "src refspec <ref> does not match any" means the ref to push does not exist locally: no hook ran.
        if (command == "push")
            return Has(error, "failed to push some refs")
                && !Has(error, "[rejected]")
                && !Has(error, "[remote rejected]")
                && !Has(error, "src refspec");
        return false;
    }

    // The first argument after git's own options ("-c key=value", "-C dir", "--no-pager").
    internal static string? Subcommand(IReadOnlyList<string> arguments)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument is "-c" or "-C")
            {
                i++;
                continue;
            }
            if (!argument.StartsWith('-'))
                return argument;
        }
        return null;
    }

    private static bool Has(string text, string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static bool HasAny(string text, string[] values)
    {
        foreach (var value in values)
        {
            if (Has(text, value))
                return true;
        }
        return false;
    }
}
