using System.Buffers;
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

public sealed record StatusSnapshot(BranchStatus Branch, IReadOnlyList<StatusEntry> Entries)
{
    // The read stopped at StatusOptions.UntrackedLimit untracked entries; more exist.
    public bool IsUntrackedTruncated { get; init; }
}

public sealed record StatusOptions
{
    public bool IncludeUntracked { get; init; } = true;

    public bool IgnoreSubmoduleDirt { get; init; }

    // The most untracked entries a read returns; null for no cap. Tracked, renamed and unmerged entries are never capped.
    public int? UntrackedLimit { get; init; }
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
        if (options.UntrackedLimit is { } limit)
            ArgumentOutOfRangeException.ThrowIfNegative(limit, nameof(options));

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
        var reader = new StatusRecordReader(options.UntrackedLimit);
        var result = await runner
            .RunStreamingAsync(
                new GitInvocation(layout.CommandDirectory, arguments),
                chunk => reader.Read(chunk.Span),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return reader.Finish();
    }

    public static async Task<bool> HasChangesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => (await ReadFirstEntryAsync(runner, layout, cancellationToken).ConfigureAwait(false)).HasChanges;

    // Without --branch every record is an entry, so the first byte of output answers the question and git is stopped
    // there rather than left to list a large work tree.
    internal static async Task<(bool HasChanges, GitRunResult Run)> ReadFirstEntryAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        string[] arguments = ["status", "--porcelain=v2", "-z", "--untracked-files=normal", "--ignore-submodules=dirty"];
        var hasChanges = false;
        var result = await runner
            .RunStreamingAsync(
                new GitInvocation(layout.CommandDirectory, arguments),
                chunk =>
                {
                    hasChanges |= !chunk.IsEmpty;
                    return !hasChanges;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return (hasChanges, result);
    }

    internal static StatusSnapshot Parse(ReadOnlySpan<byte> output)
    {
        var reader = new StatusRecordReader(untrackedLimit: null);
        reader.Read(output);
        return reader.Finish();
    }

    // porcelain v2 with -z: "1 XY sub mH mI mW hH hI path", "2 XY sub mH mI mW hH hI Xscore path" followed by
    // the original path as its own record, "u XY sub m1 m2 m3 mW h1 h2 h3 path", "? path", "# branch.* value".
    // Output arrives in chunks that can split a record, so a partial record is carried over to the next chunk.
    internal sealed class StatusRecordReader(int? untrackedLimit)
    {
        private readonly ArrayBufferWriter<byte> _carry = new();
        private readonly List<StatusEntry> _entries = [];
        private string[]? _renameFields;
        private string? _head;
        private string? _upstream;
        private int _ahead;
        private int _behind;
        private bool _detached;
        private int _untracked;
        private bool _truncated;

        // False once the record after the limit-th untracked one arrives: the caller stops reading there.
        public bool Read(ReadOnlySpan<byte> chunk)
        {
            if (_truncated)
                return false;
            while (!chunk.IsEmpty)
            {
                var end = chunk.IndexOf((byte)0);
                if (end < 0)
                {
                    _carry.Write(chunk);
                    return true;
                }
                bool more;
                if (_carry.WrittenCount > 0)
                {
                    _carry.Write(chunk[..end]);
                    more = Record(_carry.WrittenSpan);
                    _carry.ResetWrittenCount();
                }
                else
                {
                    more = Record(chunk[..end]);
                }
                if (!more)
                    return false;
                chunk = chunk[(end + 1)..];
            }
            return true;
        }

        // The text after the last NUL is a record too, as String.Split would make it, so a buffered parse is unchanged.
        public StatusSnapshot Finish()
        {
            if (!_truncated)
            {
                Record(_carry.WrittenSpan);
                _carry.ResetWrittenCount();
                if (_renameFields is { } fields)
                    _entries.Add(Changed(fields[1], fields[2], fields[9], null));
            }
            return new StatusSnapshot(new BranchStatus(_head, _upstream, _ahead, _behind, _detached), _entries)
            {
                IsUntrackedTruncated = _truncated,
            };
        }

        private bool Record(ReadOnlySpan<byte> bytes)
        {
            var record = Encoding.UTF8.GetString(bytes);
            if (_renameFields is { } fields)
            {
                _renameFields = null;
                _entries.Add(Changed(fields[1], fields[2], fields[9], record));
                return true;
            }
            if (record.Length < 2)
                return true;
            switch (record[0])
            {
                case '#':
                    ReadHeader(record, ref _head, ref _upstream, ref _ahead, ref _behind, ref _detached);
                    break;
                case '1':
                {
                    var changed = Fields(record, 9);
                    _entries.Add(Changed(changed[1], changed[2], changed[8], null));
                    break;
                }
                case '2':
                    _renameFields = Fields(record, 10);
                    break;
                case 'u':
                {
                    var unmerged = Fields(record, 11);
                    _entries.Add(
                        new StatusEntry(
                            unmerged[10],
                            null,
                            FileState.Unmerged | State(unmerged[1][0]),
                            FileState.Unmerged | State(unmerged[1][1]),
                            IsUntracked: false,
                            IsConflicted: true,
                            Submodule(unmerged[2])
                        )
                    );
                    break;
                }
                case '?':
                    if (_untracked == untrackedLimit)
                    {
                        _truncated = true;
                        return false;
                    }
                    _untracked++;
                    _entries.Add(
                        new StatusEntry(record[2..], null, FileState.None, FileState.None, true, false, SubmoduleChange.None)
                    );
                    break;
            }
            return true;
        }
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
