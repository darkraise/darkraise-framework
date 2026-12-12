using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Git.Blame;

public sealed record BlameLine(int LineNumber, string Sha, GitSignature Author, string Summary, string Text);

public sealed record BlameCommit(string Sha, GitSignature Author, string Summary);

// Count lines from the 1-based FinalStart on, last changed by Commit. The blocks of one stream share one BlameCommit per
// commit.
public sealed record BlameBlock(BlameCommit Commit, int FinalStart, int Count);

public static class GitBlame
{
    public static async Task<IReadOnlyList<BlameLine>> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string revision = "HEAD",
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(revision);
        // blame takes options after the revision too, so "-L1,1" would be read as a line range, not a revision.
        if (revision.StartsWith('-'))
            throw new ArgumentException("A revision must not start with '-'.", nameof(revision));

        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["blame", "--porcelain", revision, "--", path]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return BlamePorcelainParser.Parse(result.StandardOutput, TextDecoding.DefaultFallbackCodePage);
    }

    /// <summary>
    /// Yields each block of lines as git finds it, in git's order rather than line order. The blocks count the lines of
    /// the file as committed, never of its textconv output. A run that fails throws <see cref="GitCommandException"/>
    /// after the blocks git printed before it failed; ending the enumeration early stops git.
    /// </summary>
    public static IAsyncEnumerable<BlameBlock> StreamAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string commitSha,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(commitSha);
        if (commitSha.StartsWith('-'))
            throw new ArgumentException("A commit must not start with '-'.", nameof(commitSha));
        return StreamBlocksAsync(runner, layout, path, commitSha, cancellationToken);
    }

    private static async IAsyncEnumerable<BlameBlock> StreamBlocksAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string commitSha,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var process = runner.Start(
            new GitInvocation(layout.CommandDirectory, ["blame", "--incremental", "--no-textconv", commitSha, "--", path]),
            cancellationToken
        );
        await using (process.ConfigureAwait(false))
        {
            var parser = new BlameIncrementalParser();
            var blocks = new List<BlameBlock>();
            var buffer = new byte[GitRunner.StreamChunkBytes];
            int read;
            while ((read = await process.StandardOutput.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                parser.Read(buffer.AsSpan(0, read), blocks);
                foreach (var block in blocks)
                    yield return block;
                blocks.Clear();
            }

            var result = await process.Completion.ConfigureAwait(false);
            if (!result.Success)
                throw new GitCommandException(result);
        }
    }
}

// --incremental prints "<sha> <original line> <final line> <count>", the commit's fields the first time the commit
// appears, and "filename <path>" last, which closes the block.
internal sealed class BlameIncrementalParser
{
    private readonly Dictionary<string, BlameCommit> _commits = new(StringComparer.Ordinal);
    private readonly ArrayBufferWriter<byte> _partialLine = new();

    private string? _sha;
    private BlameCommitFields _fields = new();
    private int _finalStart;
    private int _count;

    // Appends the blocks that end in this chunk; a line cut by the chunk's end waits for the next one.
    internal void Read(ReadOnlySpan<byte> chunk, List<BlameBlock> blocks)
    {
        int newline;
        while ((newline = chunk.IndexOf((byte)'\n')) >= 0)
        {
            var line = chunk[..newline];
            chunk = chunk[(newline + 1)..];
            if (_partialLine.WrittenCount == 0)
            {
                ReadLine(line, blocks);
                continue;
            }
            _partialLine.Write(line);
            ReadLine(_partialLine.WrittenSpan, blocks);
            _partialLine.ResetWrittenCount();
        }
        _partialLine.Write(chunk);
    }

    private void ReadLine(ReadOnlySpan<byte> line, List<BlameBlock> blocks)
    {
        if (_sha is null)
        {
            ReadHeader(line);
            return;
        }
        if (!line.StartsWith("filename "u8))
        {
            _fields.Read(line);
            return;
        }
        if (!_commits.TryGetValue(_sha, out var commit))
        {
            commit = new BlameCommit(_sha, _fields.Author(), _fields.Summary);
            _commits.Add(_sha, commit);
        }
        blocks.Add(new BlameBlock(commit, _finalStart, _count));
        _sha = null;
    }

    private void ReadHeader(ReadOnlySpan<byte> line)
    {
        var parts = BlameCommitFields.IsHeader(line) ? Encoding.ASCII.GetString(line).Split(' ') : [];
        if (
            parts.Length != 4
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out _finalStart)
            || !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out _count)
        )
            throw new FormatException($"Unexpected blame header: {Encoding.UTF8.GetString(line)}");
        _sha = parts[0];
        _fields = new BlameCommitFields();
    }
}

// The fields git blame prints once per commit, and what both output formats share in reading them.
internal sealed class BlameCommitFields
{
    private string _name = "";
    private string _email = "";
    private long _time;
    private TimeSpan _offset;

    internal string Summary { get; private set; } = "";

    internal GitSignature Author() => new(_name, _email, AuthorDate());

    internal void Read(ReadOnlySpan<byte> line)
    {
        var space = line.IndexOf((byte)' ');
        var key = Encoding.ASCII.GetString(space < 0 ? line : line[..space]);
        var value = space < 0 ? "" : Encoding.UTF8.GetString(line[(space + 1)..]);
        switch (key)
        {
            case "author":
                _name = value;
                break;
            case "author-mail":
                _email = value.Trim('<', '>');
                break;
            case "author-time":
                _time = ParseTime(value);
                break;
            case "author-tz":
                _offset = ParseOffset(value);
                break;
            case "summary":
                Summary = value;
                break;
        }
    }

    // A header starts with a full hexadecimal object id followed by a space.
    internal static bool IsHeader(ReadOnlySpan<byte> line)
    {
        var space = line.IndexOf((byte)' ');
        if (space is not (40 or 64))
            return false;
        foreach (var value in line[..space])
        {
            if (value is not ((>= (byte)'0' and <= (byte)'9') or (>= (byte)'a' and <= (byte)'f')))
                return false;
        }
        return true;
    }

    private static long ParseTime(string value)
    {
        try
        {
            return long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
        }
        catch (OverflowException exception)
        {
            throw new InvalidDataException($"Unusable blame author time: {value}", exception);
        }
    }

    // The time and the zone arrive on separate lines, so the date is only checked once both are known.
    private DateTimeOffset AuthorDate()
    {
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(_time).ToOffset(_offset);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException($"Unusable blame author time: {_time}", exception);
        }
    }

    // DateTimeOffset holds offsets up to 14 hours either way; a zone with minutes above 59, or beyond 14 hours, reads as
    // no offset, like a malformed one.
    private static TimeSpan ParseOffset(string value)
    {
        if (value.Length != 5 || (value[0] != '+' && value[0] != '-'))
            return TimeSpan.Zero;
        var hours = int.Parse(value.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture);
        var minutes = int.Parse(value.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture);
        if (minutes > 59)
            return TimeSpan.Zero;
        var offset = new TimeSpan(hours, minutes, 0);
        if (offset > TimeSpan.FromHours(14))
            return TimeSpan.Zero;
        return value[0] == '-' ? -offset : offset;
    }
}

// --porcelain prints a commit's author and summary only the first time the commit appears, so they are
// remembered by SHA. Every line starts with "<sha> <original line> <final line>[ <group size>]" and its
// content follows on a line that starts with a tab.
internal static class BlamePorcelainParser
{
    internal static IReadOnlyList<BlameLine> Parse(ReadOnlySpan<byte> output, int fallbackCodePage)
    {
        var commits = new Dictionary<string, BlameCommitFields>(StringComparer.Ordinal);
        var pending = new List<(int LineNumber, string Sha, int Start, int Length)>();
        BlameCommitFields? current = null;
        string? currentSha = null;
        var currentLine = 0;
        var isUtf8 = true;

        var position = 0;
        while (position < output.Length)
        {
            var start = position;
            var newline = output[start..].IndexOf((byte)'\n');
            var length = newline < 0 ? output.Length - start : newline;
            position = newline < 0 ? output.Length : start + length + 1;
            var line = output.Slice(start, length);

            if (line.IsEmpty)
                continue;
            if (line[0] == (byte)'\t')
            {
                if (currentSha is null)
                    throw new FormatException("A blame content line came before its header.");
                var content = line[1..];
                if (content.EndsWith("\r"u8))
                    content = content[..^1];
                isUtf8 &= Utf8.IsValid(content);
                pending.Add((currentLine, currentSha, start + 1, content.Length));
                continue;
            }
            if (current is null || currentSha is null || BlameCommitFields.IsHeader(line))
            {
                var fields = Encoding.ASCII.GetString(line).Split(' ');
                if (
                    fields.Length < 3
                    || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out currentLine)
                )
                    throw new FormatException($"Unexpected blame header: {Encoding.UTF8.GetString(line)}");
                currentSha = fields[0];
                if (!commits.TryGetValue(currentSha, out current))
                {
                    current = new BlameCommitFields();
                    commits.Add(currentSha, current);
                }
                continue;
            }

            current.Read(line);
        }

        var encoding = isUtf8 ? Encoding.UTF8 : TextDecoding.Fallback(fallbackCodePage);
        var lines = new BlameLine[pending.Count];
        for (var i = 0; i < lines.Length; i++)
        {
            var (lineNumber, sha, start, length) = pending[i];
            var fields = commits[sha];
            lines[i] = new BlameLine(
                lineNumber,
                sha,
                fields.Author(),
                fields.Summary,
                encoding.GetString(output.Slice(start, length))
            );
        }
        return lines;
    }
}
