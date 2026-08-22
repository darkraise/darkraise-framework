using System.Text;

namespace Darkraise.Git;

/// <summary>
/// Provides methods to build Git command arguments.
/// </summary>
public static class GitArguments
{
    private static readonly HashSet<string> AllowedResetModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "soft",
        "mixed",
        "hard",
        "merge",
        "keep",
    };

    /// <summary>
    /// Builds arguments for git init.
    /// </summary>
    /// <param name="directory">Optional directory to initialize.</param>
    /// <param name="bare">Create a bare repository.</param>
    /// <param name="initialBranch">Initial branch name.</param>
    public static string Init(string? directory = null, bool bare = false, string? initialBranch = null)
    {
        var parts = new List<string> { "init" };

        if (bare)
            parts.Add("--bare");

        if (!string.IsNullOrEmpty(initialBranch))
            parts.Add($"--initial-branch={SanitizeRefName(initialBranch, nameof(initialBranch))}");

        if (!string.IsNullOrEmpty(directory))
            parts.Add(QuoteIfNeeded(directory));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git clone.
    /// </summary>
    /// <param name="url">The repository URL to clone.</param>
    /// <param name="directory">Optional target directory.</param>
    /// <param name="branch">Optional branch to clone.</param>
    /// <param name="depth">Optional depth for shallow clone.</param>
    public static string Clone(string url, string? directory = null, string? branch = null, int? depth = null)
    {
        ValidateNoControlChars(url, nameof(url));
        ValidateNoLeadingDash(url, nameof(url));

        var parts = new List<string> { "clone" };

        if (!string.IsNullOrEmpty(branch))
            parts.Add($"--branch {SanitizeRefName(branch, nameof(branch))}");

        if (depth.HasValue)
            parts.Add($"--depth {depth.Value}");

        parts.Add("--progress");
        parts.Add(QuoteIfNeeded(url));

        if (!string.IsNullOrEmpty(directory))
            parts.Add(QuoteIfNeeded(directory));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git remote add.
    /// </summary>
    /// <param name="url">The remote URL.</param>
    /// <param name="name">The remote name (default: origin).</param>
    public static string RemoteAdd(string url, string name = "origin")
    {
        ValidateNoControlChars(url, nameof(url));
        ValidateNoLeadingDash(url, nameof(url));
        return $"remote add {SanitizeRefName(name, nameof(name))} {QuoteIfNeeded(url)}";
    }

    /// <summary>
    /// Builds arguments for git remote remove.
    /// </summary>
    /// <param name="name">The remote name to remove.</param>
    public static string RemoteRemove(string name)
    {
        return $"remote remove {SanitizeRefName(name, nameof(name))}";
    }

    /// <summary>
    /// Builds arguments for git fetch.
    /// </summary>
    /// <param name="remote">The remote name (default: origin).</param>
    /// <param name="prune">Remove remote-tracking references that no longer exist.</param>
    /// <param name="all">Fetch from all remotes.</param>
    public static string Fetch(string remote = "origin", bool prune = false, bool all = false)
    {
        var parts = new List<string> { "fetch" };

        if (all)
            parts.Add("--all");
        else
            parts.Add(SanitizeRefName(remote, nameof(remote)));

        if (prune)
            parts.Add("--prune");

        parts.Add("--progress");

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git pull.
    /// </summary>
    /// <param name="remote">The remote name (default: origin).</param>
    /// <param name="branch">Optional branch to pull.</param>
    /// <param name="rebase">Use rebase instead of merge.</param>
    public static string Pull(string remote = "origin", string? branch = null, bool rebase = false)
    {
        var parts = new List<string> { "pull" };

        if (rebase)
            parts.Add("--rebase");

        parts.Add(SanitizeRefName(remote, nameof(remote)));

        if (!string.IsNullOrEmpty(branch))
            parts.Add(SanitizeRefName(branch, nameof(branch)));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git push.
    /// </summary>
    /// <param name="remote">The remote name (default: origin).</param>
    /// <param name="branch">Optional branch to push.</param>
    /// <param name="setUpstream">Set upstream tracking reference.</param>
    /// <param name="force">Force push.</param>
    public static string Push(string remote = "origin", string? branch = null, bool setUpstream = false, bool force = false)
    {
        var parts = new List<string> { "push" };

        if (setUpstream)
            parts.Add("-u");

        if (force)
            parts.Add("--force");

        parts.Add(SanitizeRefName(remote, nameof(remote)));

        if (!string.IsNullOrEmpty(branch))
            parts.Add(SanitizeRefName(branch, nameof(branch)));

        parts.Add("--progress");

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git checkout.
    /// </summary>
    /// <param name="branch">The branch or commit to checkout.</param>
    /// <param name="createBranch">Create a new branch.</param>
    /// <param name="files">Optional files to checkout.</param>
    public static string Checkout(string branch, bool createBranch = false, IEnumerable<string>? files = null)
    {
        var parts = new List<string> { "checkout" };

        if (createBranch)
            parts.Add("-b");

        parts.Add(SanitizeRefName(branch, nameof(branch)));

        if (files != null)
        {
            parts.Add("--");
            parts.AddRange(files.Select(QuoteIfNeeded));
        }

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git branch.
    /// </summary>
    /// <param name="name">Branch name for create/delete operations.</param>
    /// <param name="delete">Delete the branch.</param>
    /// <param name="forceDelete">Force delete the branch.</param>
    /// <param name="listAll">List all branches including remote.</param>
    public static string Branch(string? name = null, bool delete = false, bool forceDelete = false, bool listAll = false)
    {
        var parts = new List<string> { "branch" };

        if (listAll)
            parts.Add("-a");

        if (forceDelete)
            parts.Add("-D");
        else if (delete)
            parts.Add("-d");

        if (!string.IsNullOrEmpty(name))
            parts.Add(SanitizeRefName(name, nameof(name)));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git add.
    /// </summary>
    /// <param name="files">Files to add. If empty, adds all.</param>
    public static string Add(params string[] files)
    {
        if (files.Length == 0)
            return "add -A";

        // The pathspec separator keeps leading-dash file names from being parsed as options.
        return "add -- " + string.Join(" ", files.Select(QuoteIfNeeded));
    }

    /// <summary>
    /// Builds arguments for git commit.
    /// </summary>
    /// <param name="message">The commit message.</param>
    /// <param name="amend">Amend the previous commit.</param>
    /// <param name="allowEmpty">Allow empty commits.</param>
    public static string Commit(string message, bool amend = false, bool allowEmpty = false)
    {
        var parts = new List<string> { "commit" };

        if (amend)
            parts.Add("--amend");

        if (allowEmpty)
            parts.Add("--allow-empty");

        parts.Add($"-m {QuoteIfNeeded(message)}");

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git status.
    /// </summary>
    /// <param name="porcelain">Machine-readable output.</param>
    /// <param name="short">Short format.</param>
    public static string Status(bool porcelain = false, bool @short = false)
    {
        var parts = new List<string> { "status" };

        if (porcelain)
            parts.Add("--porcelain");
        else if (@short)
            parts.Add("--short");

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git log.
    /// </summary>
    /// <param name="count">Number of commits.</param>
    /// <param name="format">Output format (oneline, short, medium, full, fuller, email, raw).</param>
    /// <param name="oneline">Shorthand for --format=oneline --abbrev-commit.</param>
    public static string Log(int? count = null, string? format = null, bool oneline = false)
    {
        var parts = new List<string> { "log" };

        if (oneline)
            parts.Add("--oneline");
        else if (!string.IsNullOrEmpty(format))
        {
            ValidateNoControlChars(format, nameof(format));
            parts.Add($"--format={format}");
        }

        if (count.HasValue)
            parts.Add($"-n {count.Value}");

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git diff.
    /// </summary>
    /// <param name="cached">Show staged changes.</param>
    /// <param name="stat">Show diffstat.</param>
    public static string Diff(bool cached = false, bool stat = false)
    {
        var parts = new List<string> { "diff" };

        if (cached)
            parts.Add("--cached");

        if (stat)
            parts.Add("--stat");

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git stash.
    /// </summary>
    /// <param name="message">Optional stash message.</param>
    public static string Stash(string? message = null)
    {
        if (string.IsNullOrEmpty(message))
            return "stash";

        return $"stash push -m {QuoteIfNeeded(message)}";
    }

    /// <summary>
    /// Builds arguments for git stash pop.
    /// </summary>
    /// <param name="index">Stash index to pop.</param>
    public static string StashPop(int? index = null)
    {
        return index.HasValue ? $"stash pop stash@{{{index.Value}}}" : "stash pop";
    }

    /// <summary>
    /// Builds arguments for git ls-tree.
    /// </summary>
    /// <param name="treeish">Tree reference (e.g., HEAD, origin/main).</param>
    /// <param name="recursive">Recurse into subdirectories.</param>
    /// <param name="nameOnly">Show only file names.</param>
    public static string LsTree(string treeish = "HEAD", bool recursive = true, bool nameOnly = true)
    {
        var parts = new List<string> { "ls-tree" };

        if (recursive)
            parts.Add("-r");

        if (nameOnly)
            parts.Add("--name-only");

        parts.Add(SanitizeRefName(treeish, nameof(treeish)));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git reset.
    /// </summary>
    /// <param name="mode">Reset mode (soft, mixed, hard, merge, keep).</param>
    /// <param name="target">Target commit.</param>
    public static string Reset(string mode = "mixed", string target = "HEAD")
    {
        if (!AllowedResetModes.Contains(mode))
            throw new ArgumentException(
                $"Invalid reset mode '{mode}'. Allowed values: {string.Join(", ", AllowedResetModes)}.",
                nameof(mode)
            );

        SanitizeRefName(target, nameof(target));

        return $"reset --{mode} {target}";
    }

    /// <summary>
    /// Builds arguments for git merge.
    /// </summary>
    /// <param name="branch">Branch to merge.</param>
    /// <param name="noFf">Create a merge commit even for fast-forward.</param>
    /// <param name="squash">Squash commits.</param>
    public static string Merge(string branch, bool noFf = false, bool squash = false)
    {
        var parts = new List<string> { "merge" };

        if (noFf)
            parts.Add("--no-ff");

        if (squash)
            parts.Add("--squash");

        parts.Add(SanitizeRefName(branch, nameof(branch)));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git rebase.
    /// </summary>
    /// <param name="upstream">Upstream branch.</param>
    /// <param name="onto">Optional new base.</param>
    public static string Rebase(string upstream, string? onto = null)
    {
        var parts = new List<string> { "rebase" };

        if (!string.IsNullOrEmpty(onto))
            parts.Add($"--onto {SanitizeRefName(onto, nameof(onto))}");

        parts.Add(SanitizeRefName(upstream, nameof(upstream)));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git tag.
    /// </summary>
    /// <param name="name">Tag name.</param>
    /// <param name="message">Tag message (creates annotated tag).</param>
    /// <param name="commit">Commit to tag.</param>
    public static string Tag(string name, string? message = null, string? commit = null)
    {
        var parts = new List<string> { "tag" };

        if (!string.IsNullOrEmpty(message))
        {
            parts.Add("-a");
            parts.Add($"-m {QuoteIfNeeded(message)}");
        }

        parts.Add(SanitizeRefName(name, nameof(name)));

        if (!string.IsNullOrEmpty(commit))
            parts.Add(SanitizeRefName(commit, nameof(commit)));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git rev-parse.
    /// </summary>
    /// <param name="reference">Git reference to parse.</param>
    public static string RevParse(string reference = "HEAD")
    {
        return $"rev-parse {SanitizeRefName(reference, nameof(reference))}";
    }

    /// <summary>
    /// Builds arguments for git config.
    /// </summary>
    /// <param name="key">Configuration key.</param>
    /// <param name="value">Optional value to set.</param>
    /// <param name="global">Use global config.</param>
    public static string Config(string key, string? value = null, bool global = false)
    {
        ValidateConfigKey(key);
        var parts = new List<string> { "config" };

        if (global)
            parts.Add("--global");

        parts.Add(key);

        if (!string.IsNullOrEmpty(value))
            parts.Add(QuoteIfNeeded(value));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git config --add (multi-valued keys).
    /// </summary>
    /// <param name="key">Configuration key.</param>
    /// <param name="value">Value to add.</param>
    /// <param name="global">Use global config.</param>
    public static string ConfigAdd(string key, string value, bool global = false)
    {
        ValidateConfigKey(key);
        var parts = new List<string> { "config" };

        if (global)
            parts.Add("--global");

        parts.Add("--add");
        parts.Add(key);
        parts.Add(QuoteIfNeeded(value));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git config --get-all (multi-valued keys).
    /// </summary>
    /// <param name="key">Configuration key.</param>
    /// <param name="global">Use global config.</param>
    public static string ConfigGetAll(string key, bool global = false)
    {
        ValidateConfigKey(key);
        var parts = new List<string> { "config" };

        if (global)
            parts.Add("--global");

        parts.Add("--get-all");
        parts.Add(key);

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Builds arguments for git config --unset.
    /// </summary>
    /// <param name="key">Configuration key.</param>
    /// <param name="valueRegex">Optional value regex to match the specific entry to unset.</param>
    /// <param name="global">Use global config.</param>
    public static string ConfigUnset(string key, string? valueRegex = null, bool global = false)
    {
        ValidateConfigKey(key);
        var parts = new List<string> { "config" };

        if (global)
            parts.Add("--global");

        parts.Add("--unset");
        parts.Add(key);

        if (!string.IsNullOrEmpty(valueRegex))
            parts.Add(QuoteIfNeeded(valueRegex));

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Validates that a Git ref name (branch, tag, remote) contains only safe characters.
    /// Allowed: alphanumeric, dash, dot, slash, underscore, at-sign, curly braces.
    /// Rejects names starting with '-' to prevent flag injection.
    /// Rejects names containing '..', ending with '.lock', or containing control characters.
    /// </summary>
    /// <param name="name">The ref name to validate.</param>
    /// <param name="paramName">The parameter name for the exception message.</param>
    /// <returns>The validated ref name.</returns>
    /// <exception cref="ArgumentException">If the name is invalid.</exception>
    internal static string SanitizeRefName(string name, string paramName = "name")
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Git ref name cannot be null or empty.", paramName);

        if (name.StartsWith('-'))
            throw new ArgumentException($"Git ref name cannot start with '-': {name}", paramName);

        if (name.Contains(".."))
            throw new ArgumentException($"Git ref name cannot contain '..': {name}", paramName);

        if (name.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Git ref name cannot end with '.lock': {name}", paramName);

        foreach (var c in name)
        {
            if (char.IsControl(c))
                throw new ArgumentException($"Git ref name cannot contain control characters.", paramName);

            if (c == ' ' || c == '~' || c == '^' || c == ':' || c == '?' || c == '*' || c == '[' || c == '\\')
                throw new ArgumentException($"Git ref name contains invalid character '{c}': {name}", paramName);
        }

        return name;
    }

    /// <summary>
    /// Validates that a string value does not contain control characters (newlines, null bytes, etc.)
    /// that could enable command injection.
    /// </summary>
    private static void ValidateNoControlChars(string value, string paramName)
    {
        foreach (var c in value)
        {
            if (char.IsControl(c) && c != '\t')
                throw new ArgumentException($"Value cannot contain control characters (found U+{(int)c:X4}).", paramName);
        }
    }

    /// <summary>
    /// Validates that a value does not start with '-', which would make git parse it as an option.
    /// </summary>
    private static void ValidateNoLeadingDash(string value, string paramName)
    {
        if (value.StartsWith('-'))
            throw new ArgumentException($"Value cannot start with '-': {value}", paramName);
    }

    internal static void ValidateConfigKey(string key, string paramName = "key")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ValidateNoControlChars(key, paramName);
        ValidateNoLeadingDash(key, paramName);

        if (key.Contains(' '))
            throw new ArgumentException($"Config key cannot contain whitespace: '{key}'", paramName);
    }

    private static string QuoteIfNeeded(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "\"\"";

        // Reject control characters that could enable injection
        ValidateNoControlChars(value, nameof(value));

        // Any whitespace, not just a space: an unquoted tab would split the value into two
        // arguments once the command line is re-parsed.
        if (!value.Any(char.IsWhiteSpace) && !value.Contains('"') && !value.Contains('\''))
            return value;

        // Standard Windows command-line quoting: backslashes are escape characters only
        // when they directly precede a double quote. Doubling every backslash corrupts
        // Windows paths and URLs.
        var sb = new StringBuilder(value.Length + 8);
        sb.Append('"');
        var backslashes = 0;
        foreach (var c in value)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                backslashes = 0;
                sb.Append('"');
                continue;
            }

            sb.Append('\\', backslashes);
            backslashes = 0;
            sb.Append(c);
        }

        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }
}
