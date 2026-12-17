using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;
using System.Threading.Channels;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Trees;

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

        // A branch can move between the runs; one commit makes the text and the blocks describe the same file.
        var resolved = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "--verify", revision + "^{commit}"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!resolved.Success)
            throw new GitCommandException(resolved);
        var commitSha = resolved.OutputText.TrimEnd('\n');

        var blob = await GitTree.ReadBlobAsync(runner, layout, commitSha, path, cancellationToken).ConfigureAwait(false);
        var text = SplitLines(blob, TextDecoding.DefaultFallbackCodePage);
        var lines = new BlameLine?[text.Count];
        await foreach (var block in StreamAsync(runner, layout, path, commitSha, cancellationToken).ConfigureAwait(false))
        {
            var commit = block.Commit;
            for (var number = block.FinalStart; number < block.FinalStart + block.Count; number++)
                lines[number - 1] = new BlameLine(number, commit.Sha, commit.Author, commit.Summary, text[number - 1]);
        }
        return EveryLine(lines, path);
    }

    // A run that ends without a block for some line would otherwise return a null in its place.
    internal static BlameLine[] EveryLine(BlameLine?[] lines, string path)
    {
        var missing = Array.IndexOf(lines, null);
        if (missing >= 0)
            throw new InvalidDataException($"git blame named no commit for line {missing + 1} of {path}.");
        return lines!;
    }

    // The lines git blame counts: one for each newline, and one for text after the last newline. One trailing CR is
    // dropped from each.
    internal static IReadOnlyList<string> SplitLines(ReadOnlySpan<byte> blob, int fallbackCodePage)
    {
        var encoding = Utf8.IsValid(blob) ? Encoding.UTF8 : TextDecoding.Fallback(fallbackCodePage);
        var lines = new List<string>(blob.Count((byte)'\n') + 1);
        while (!blob.IsEmpty)
        {
            var newline = blob.IndexOf((byte)'\n');
            var line = newline < 0 ? blob : blob[..newline];
            blob = newline < 0 ? [] : blob[(newline + 1)..];
            if (line.EndsWith("\r"u8))
                line = line[..^1];
            lines.Add(encoding.GetString(line));
        }
        return lines;
    }

    /// <summary>
    /// Yields each block of lines as git finds it, in git's order rather than line order. The blocks count the lines of
    /// the file as committed, never of its textconv output. A run that fails throws <see cref="GitCommandException"/>
    /// after the blocks git printed before it failed; ending the enumeration early stops git. The run takes a scheduler
    /// slot at the priority of the flow that asks for the first block, and the blocks the reader has not taken yet wait in
    /// memory.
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
        return StreamBlocksAsync(runner, layout, path, commitSha, blocksQueuedForTest: null, cancellationToken);
    }

    internal static async IAsyncEnumerable<BlameBlock> StreamBlocksAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        string commitSha,
        Action? blocksQueuedForTest,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // The run holds a scheduler slot, so git must never wait for the reader: what it has not taken is queued.
        var queue = Channel.CreateUnbounded<BlameBlock>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var pump = Task.Run(PumpAsync, CancellationToken.None);
        try
        {
            await foreach (var block in queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                // The queue hands out what it already holds without looking at the token.
                cancellationToken.ThrowIfCancellationRequested();
                yield return block;
            }
            await pump.ConfigureAwait(false);
        }
        finally
        {
            stop.Cancel();
            await pump.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        async Task PumpAsync()
        {
            try
            {
                var parser = new BlameIncrementalParser();
                var blocks = new List<BlameBlock>();
                var result = await runner
                    .RunStreamingAsync(
                        new GitInvocation(
                            layout.CommandDirectory,
                            ["blame", "--incremental", "--no-textconv", commitSha, "--", path]
                        ),
                        piece =>
                        {
                            parser.Read(piece.Span, blocks);
                            if (blocks.Count == 0)
                                return true;
                            foreach (var block in blocks)
                                queue.Writer.TryWrite(block);
                            blocks.Clear();
                            blocksQueuedForTest?.Invoke();
                            return true;
                        },
                        stop.Token
                    )
                    .ConfigureAwait(false);
                if (!result.Success)
                    throw new GitCommandException(result);
            }
            finally
            {
                // Completed without the failure, which the reader gets from this task after the queued blocks.
                queue.Writer.TryComplete();
            }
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

// The fields git blame prints once per commit.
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
