using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Status;

[Flags]
public enum FileState
{
    None = 0,
    Modified = 1,
    Added = 2,
    Deleted = 4,
    Renamed = 8,
    Copied = 16,
    TypeChanged = 32,
    Unmerged = 64,
}

[Flags]
public enum SubmoduleChange
{
    None = 0,
    CommitChanged = 1,
    ModifiedContent = 2,
    UntrackedContent = 4,
}

public sealed record StatusEntry(
    string Path,
    string? OriginalPath,
    FileState Index,
    FileState WorkTree,
    bool IsUntracked,
    bool IsConflicted,
    SubmoduleChange Submodule
);

public sealed record BranchStatus(string? Head, string? Upstream, int Ahead, int Behind, bool IsDetached);

public sealed record StatusSnapshot(BranchStatus Branch, IReadOnlyList<StatusEntry> Entries);

public sealed record StatusOptions
{
    public bool IncludeUntracked { get; init; } = true;

    public bool IgnoreSubmoduleDirt { get; init; }
}

public static class GitStatus
{
    public static async Task<StatusSnapshot> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        StatusOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        options ??= new StatusOptions();

        // --renames overrides status.renames=false; untracked files are listed one by one, not as directories.
        string[] arguments =
        [
            "status",
            "--porcelain=v2",
            "-z",
            "--branch",
            "--renames",
            options.IncludeUntracked ? "--untracked-files=all" : "--untracked-files=no",
            options.IgnoreSubmoduleDirt ? "--ignore-submodules=dirty" : "--ignore-submodules=none",
        ];
        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return Parse(result.StandardOutput);
    }

    // porcelain v2 with -z: "1 XY sub mH mI mW hH hI path", "2 XY sub mH mI mW hH hI Xscore path" followed by
    // the original path as its own record, "u XY sub m1 m2 m3 mW h1 h2 h3 path", "? path", "# branch.* value".
    internal static StatusSnapshot Parse(ReadOnlySpan<byte> output)
    {
        var records = Encoding.UTF8.GetString(output).Split('\0');
        string? head = null;
        string? upstream = null;
        int ahead = 0,
            behind = 0;
        var detached = false;
        var entries = new List<StatusEntry>();
        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            if (record.Length < 2)
                continue;
            switch (record[0])
            {
                case '#':
                    ReadHeader(record, ref head, ref upstream, ref ahead, ref behind, ref detached);
                    break;
                case '1':
                {
                    var fields = Fields(record, 9);
                    entries.Add(Changed(fields[1], fields[2], fields[8], null));
                    break;
                }
                case '2':
                {
                    var fields = Fields(record, 10);
                    var original = i + 1 < records.Length ? records[++i] : null;
                    entries.Add(Changed(fields[1], fields[2], fields[9], original));
                    break;
                }
                case 'u':
                {
                    var fields = Fields(record, 11);
                    entries.Add(
                        new StatusEntry(
                            fields[10],
                            null,
                            FileState.Unmerged | State(fields[1][0]),
                            FileState.Unmerged | State(fields[1][1]),
                            IsUntracked: false,
                            IsConflicted: true,
                            Submodule(fields[2])
                        )
                    );
                    break;
                }
                case '?':
                    entries.Add(
                        new StatusEntry(record[2..], null, FileState.None, FileState.None, true, false, SubmoduleChange.None)
                    );
                    break;
            }
        }

        return new StatusSnapshot(new BranchStatus(head, upstream, ahead, behind, detached), entries);
    }

    private static string[] Fields(string record, int count)
    {
        var fields = record.Split(' ', count);
        if (fields.Length < count || fields[1].Length != 2)
            throw new FormatException($"Unexpected git status record: {record}");
        return fields;
    }

    private static StatusEntry Changed(string xy, string submodule, string path, string? originalPath) =>
        new(path, originalPath, State(xy[0]), State(xy[1]), false, false, Submodule(submodule));

    private static void ReadHeader(
        string record,
        ref string? head,
        ref string? upstream,
        ref int ahead,
        ref int behind,
        ref bool detached
    )
    {
        if (record.StartsWith("# branch.head ", StringComparison.Ordinal))
        {
            var value = record["# branch.head ".Length..];
            detached = value == "(detached)";
            head = detached ? null : value;
        }
        else if (record.StartsWith("# branch.upstream ", StringComparison.Ordinal))
        {
            upstream = record["# branch.upstream ".Length..];
        }
        else if (record.StartsWith("# branch.ab ", StringComparison.Ordinal))
        {
            // "+<ahead> -<behind>"
            var parts = record["# branch.ab ".Length..].Split(' ');
            if (parts.Length == 2)
            {
                ahead = int.Parse(parts[0].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
                behind = int.Parse(parts[1].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
            }
        }
    }

    // In an unmerged record X and Y name the two sides; 'U' means that side modified the path.
    private static FileState State(char code) =>
        code switch
        {
            'M' => FileState.Modified,
            'A' => FileState.Added,
            'D' => FileState.Deleted,
            'R' => FileState.Renamed,
            'C' => FileState.Copied,
            'T' => FileState.TypeChanged,
            _ => FileState.None,
        };

    // "N..." for an ordinary path; "S<c><m><u>" for a submodule.
    private static SubmoduleChange Submodule(string field)
    {
        if (field.Length != 4 || field[0] != 'S')
            return SubmoduleChange.None;
        var change = SubmoduleChange.None;
        if (field[1] == 'C')
            change |= SubmoduleChange.CommitChanged;
        if (field[2] == 'M')
            change |= SubmoduleChange.ModifiedContent;
        if (field[3] == 'U')
            change |= SubmoduleChange.UntrackedContent;
        return change;
    }
}
