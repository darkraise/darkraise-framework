using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;

namespace Darkraise.Git.Listing;

public enum SubmoduleState
{
    Current,
    NotInitialized,
    Modified,
    Conflicted,
}

public sealed record SubmoduleInfo(string Path, string Name, string? Url, string Sha, SubmoduleState State);

public sealed record WorktreeInfo(
    string Path,
    string? Head,
    string? Branch,
    bool IsMain,
    bool IsBare,
    bool IsDetached,
    bool IsLocked,
    bool IsPrunable
);

public static partial class GitListing
{
    // Sha is what "git submodule status" prints: the checked-out commit when Modified, else the recorded one.
    public static async Task<IReadOnlyList<SubmoduleInfo>> SubmodulesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.WorkTree is null)
            return [];

        // Exit code 1 means .gitmodules is missing or names no submodule.
        var modules = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["config", "-z", "--file", ".gitmodules", "--get-regexp", @"^submodule\..*\.(path|url)$"]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (modules.ExitCode == 1)
            return [];
        if (!modules.Success)
            throw new GitCommandException(modules);
        var declared = ParseGitmodules(modules.OutputText);
        if (declared.Count == 0)
            return [];

        // A gitlink with no .gitmodules entry makes "submodule status" fail, so only declared gitlinks are passed on.
        var declaredPaths = declared.Select(module => module.Path).ToHashSet(StringComparer.Ordinal);
        var gitlinks = new List<string>();
        foreach (var pathspec in GitStaging.InlinePathspecs([.. declaredPaths]))
        {
            var staged = await ReadTextAsync(runner, layout, ["ls-files", "-z", "--stage", .. pathspec], cancellationToken)
                .ConfigureAwait(false);
            foreach (var path in ParseGitlinkPaths(staged))
            {
                if (declaredPaths.Contains(path) && !gitlinks.Contains(path))
                    gitlinks.Add(path);
            }
        }
        if (gitlinks.Count == 0)
            return [];

        var status = new StringBuilder();
        foreach (var pathspec in GitStaging.InlinePathspecs(gitlinks))
        {
            status.Append(
                await ReadTextAsync(runner, layout, ["submodule", "status", .. pathspec], cancellationToken).ConfigureAwait(false)
            );
        }
        return ParseSubmoduleStatus(status.ToString(), declared);
    }

    // "ls-files -z --stage" prints "<mode> <object> <stage>\t<path>\0"; mode 160000 marks a gitlink.
    private static IEnumerable<string> ParseGitlinkPaths(string output)
    {
        foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t');
            if (tab > 0 && entry.StartsWith("160000 ", StringComparison.Ordinal))
                yield return entry[(tab + 1)..];
        }
    }

    public static async Task<IReadOnlyList<WorktreeInfo>> WorktreesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(runner, layout, ["worktree", "list", "--porcelain", "-z"], cancellationToken)
            .ConfigureAwait(false);
        return ParseWorktrees(output);
    }

    // "config -z --get-regexp" prints "<key>\n<value>\0"; the subsection between "submodule." and the last
    // dot is the submodule name, which may itself contain dots or spaces.
    internal static IReadOnlyList<(string Name, string Path, string? Url)> ParseGitmodules(string output)
    {
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        var urls = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var newline = entry.IndexOf('\n');
            var key = newline < 0 ? entry : entry[..newline];
            var value = newline < 0 ? "" : entry[(newline + 1)..];
            var dot = key.LastIndexOf('.');
            if (dot <= "submodule.".Length)
                continue;
            var name = key["submodule.".Length..dot];
            var field = key[(dot + 1)..];
            if (field == "path")
            {
                paths[name] = value;
                if (!order.Contains(name))
                    order.Add(name);
            }
            else if (field == "url")
                urls[name] = value;
        }
        return order.Select(name => (name, paths[name], urls.GetValueOrDefault(name))).ToArray();
    }

    // Each line is "<state><sha> <path>[ (<describe>)]"; the path may contain spaces, so it is matched against
    // the declared paths rather than split. A path holding a newline spreads over several lines: the lines after
    // a status line that are not status lines themselves are joined onto it until a declared path matches.
    internal static IReadOnlyList<SubmoduleInfo> ParseSubmoduleStatus(
        string output,
        IReadOnlyList<(string Name, string Path, string? Url)> declared
    )
    {
        var submodules = new List<SubmoduleInfo>();
        var lines = output.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (!TryParseSubmoduleStatusLine(lines[i], out var state, out var sha, out var rest))
                continue;

            var match = MatchDeclared(rest, declared);
            var last = i;
            while (match is null && last + 1 < lines.Length && !TryParseSubmoduleStatusLine(lines[last + 1], out _, out _, out _))
            {
                last++;
                rest += "\n" + lines[last];
                match = MatchDeclared(rest, declared);
            }
            if (match is { } found)
            {
                submodules.Add(new SubmoduleInfo(found.Path, found.Name, found.Url, sha, state));
                i = last;
            }
        }
        return submodules;
    }

    private static bool TryParseSubmoduleStatusLine(string line, out SubmoduleState state, out string sha, out string rest)
    {
        state = default;
        sha = rest = "";
        var space = line.Length < 2 ? -1 : line.IndexOf(' ', 1);
        if (space is not (41 or 65))
            return false;
        SubmoduleState? parsed = line[0] switch
        {
            ' ' => SubmoduleState.Current,
            '-' => SubmoduleState.NotInitialized,
            '+' => SubmoduleState.Modified,
            'U' => SubmoduleState.Conflicted,
            _ => null,
        };
        var hash = line[1..space];
        if (parsed is null || !hash.All(char.IsAsciiHexDigit))
            return false;
        state = parsed.Value;
        sha = hash;
        rest = line[(space + 1)..];
        return true;
    }

    private static (string Name, string Path, string? Url)? MatchDeclared(
        string rest,
        IReadOnlyList<(string Name, string Path, string? Url)> declared
    )
    {
        (string Name, string Path, string? Url)? match = null;
        foreach (var candidate in declared)
        {
            if (
                (rest == candidate.Path || rest.StartsWith(candidate.Path + " (", StringComparison.Ordinal))
                && (match is null || candidate.Path.Length > match.Value.Path.Length)
            )
                match = candidate;
        }
        return match;
    }

    // Records are NUL-separated attribute lines ("worktree <path>", "HEAD <sha>", "branch <ref>", "bare",
    // "detached", "locked [reason]", "prunable [reason]") and end with an empty field; the main worktree is first.
    internal static IReadOnlyList<WorktreeInfo> ParseWorktrees(string output)
    {
        var worktrees = new List<WorktreeInfo>();
        WorktreeInfo? current = null;
        foreach (var field in output.Split('\0'))
        {
            if (field.Length == 0)
            {
                if (current is not null)
                    worktrees.Add(current);
                current = null;
                continue;
            }

            var space = field.IndexOf(' ');
            var key = space < 0 ? field : field[..space];
            var value = space < 0 ? "" : field[(space + 1)..];
            if (key == "worktree")
            {
                if (current is not null)
                    worktrees.Add(current);
                current = new WorktreeInfo(NormalizePath(value), null, null, worktrees.Count == 0, false, false, false, false);
                continue;
            }
            if (current is null)
                continue;

            current = key switch
            {
                "HEAD" => current with { Head = value.Trim('0').Length == 0 ? null : value },
                "branch" => current with { Branch = ShortName(value) },
                "bare" => current with { IsBare = true },
                "detached" => current with { IsDetached = true },
                "locked" => current with { IsLocked = true },
                "prunable" => current with { IsPrunable = true },
                _ => current,
            };
        }
        if (current is not null)
            worktrees.Add(current);
        return worktrees;
    }
}
