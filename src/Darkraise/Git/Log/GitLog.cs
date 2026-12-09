using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Log;

public static class GitLog
{
    // One field per line; %s never contains a newline, so the subject is always the ninth line and the body (%b,
    // which may span lines) is everything after it.
    internal const string Format = "%H%n%P%n%aN%n%aE%n%aI%n%cN%n%cE%n%cI%n%s%n%b";

    /// <summary>Streams the commits git log prints for the query, in its order.</summary>
    public static IAsyncEnumerable<CommitInfo> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, query, startObjects: null, cancellationToken);

    // The query's revisions are replaced by object IDs git reads on stdin, so the read lists the caller's ref
    // snapshot rather than the refs on disk when git starts.
    internal static IAsyncEnumerable<CommitInfo> ReadFromAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        IReadOnlyList<string> startObjects,
        CancellationToken cancellationToken
    ) => RunAsync(runner, layout, query, startObjects, cancellationToken);

    private static void Validate(LogQuery query)
    {
        if (query.Follow && query.Paths.Count != 1)
            throw new ArgumentException("Follow needs exactly one path.", nameof(query));
        // A blank pathspec matches everything, so it would silently drop the path filter.
        foreach (var path in query.Paths)
        {
            if (string.IsNullOrEmpty(path) || path.Contains('\0'))
                throw new ArgumentException("Paths must be non-empty and must not contain NUL.", nameof(query));
        }
        // Revisions go before "--", so git would take any other option there, such as --output=<file>.
        foreach (var revision in query.Revisions)
        {
            if (revision.StartsWith('-') && !IsRefSelection(revision))
            {
                throw new ArgumentException(
                    "A revision must not start with '-' unless it is --all, --branches, --tags, --remotes or --glob=<pattern>.",
                    nameof(query)
                );
            }
        }
    }

    private static async IAsyncEnumerable<CommitInfo> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        IReadOnlyList<string>? startObjects,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(query);
        Validate(query);
        if ((startObjects ?? query.Revisions).Count == 0)
            yield break;

        var arguments = new List<string> { "log", "--topo-order", "--no-show-signature", "-z", "--format=" + Format };
        if (query.MaxCount is { } maxCount)
            arguments.Add("--max-count=" + maxCount.ToString(CultureInfo.InvariantCulture));
        AddFilters(arguments, query);
        Stream? input = null;
        if (startObjects is null)
        {
            arguments.AddRange(query.Revisions);
        }
        else
        {
            arguments.Add("--stdin");
            // Encoded as the runner copies it, after git starts: thousands of refs would otherwise put two large
            // buffers, and often a collection, ahead of the first commit.
            input = new IdLinesStream(startObjects);
        }
        arguments.Add("--");
        foreach (var path in query.Paths)
            arguments.Add(":(literal)" + path);

        var process = runner.Start(
            new GitInvocation(layout.CommandDirectory, arguments) { StandardInputStream = input },
            cancellationToken
        );
        await using (process.ConfigureAwait(false))
        {
            var parser = new CommitParser();
            await foreach (
                var record in NulRecordReader.ReadAsync(process.StandardOutput, cancellationToken).ConfigureAwait(false)
            )
                yield return parser.Parse(record);

            var result = await process.Completion.ConfigureAwait(false);
            if (!result.Success)
                throw new GitCommandException(result);
        }
    }

    private static bool IsRefSelection(string revision) =>
        revision is "--all" or "--branches" or "--tags" or "--remotes"
        || revision.StartsWith("--glob=", StringComparison.Ordinal);

    // Patterns are git basic regular expressions, matched case-insensitively; both together must match.
    // --no-follow and --basic-regexp keep log.follow and grep.patternType in the user's config from changing that.
    private static void AddFilters(List<string> arguments, LogQuery query)
    {
        if (query.FirstParent)
            arguments.Add("--first-parent");
        arguments.Add(query.Follow ? "--follow" : "--no-follow");
        if (!string.IsNullOrEmpty(query.MessagePattern))
            arguments.Add("--grep=" + query.MessagePattern);
        if (!string.IsNullOrEmpty(query.AuthorPattern))
            arguments.Add("--author=" + query.AuthorPattern);
        if (!string.IsNullOrEmpty(query.MessagePattern) || !string.IsNullOrEmpty(query.AuthorPattern))
        {
            arguments.Add("--basic-regexp");
            arguments.Add("-i");
        }
    }
}

// One per read: identities come from the read's pool, and a parent ID's string is the one its commit later takes,
// because topo order lists children first.
// Object IDs as "<id>\n" lines of ASCII, each encoded only when the reader reaches it.
internal sealed class IdLinesStream(IReadOnlyList<string> ids) : Stream
{
    private int _index;

    // The characters of ids[_index] already read; its length means the newline is next.
    private int _offset;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var written = 0;
        while (written < buffer.Length && _index < ids.Count)
        {
            var id = ids[_index];
            if (_offset < id.Length)
            {
                var count = Math.Min(id.Length - _offset, buffer.Length - written);
                written += Encoding.ASCII.GetBytes(id.AsSpan(_offset, count), buffer[written..]);
                _offset += count;
            }
            else
            {
                buffer[written++] = (byte)'\n';
                _index++;
                _offset = 0;
            }
        }
        return written;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<int>(cancellationToken)
            : ValueTask.FromResult(Read(buffer.Span));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

internal sealed class CommitParser
{
    private readonly IdentityPool _pool = new();
    private readonly Dictionary<ObjectIdKey, string> _pendingParents = [];

    private const int FieldCount = 10;

    internal CommitInfo Parse(byte[] record)
    {
        var span = record.AsSpan();
        while (span.Length > 0 && span[0] == (byte)'\n')
            span = span[1..];
        Span<Range> fields = stackalloc Range[FieldCount];
        var start = 0;
        for (var i = 0; i < FieldCount - 1; i++)
        {
            var end = span[start..].IndexOf((byte)'\n');
            if (end < 0)
                throw new FormatException(
                    $"Unexpected git log record: {Encoding.UTF8.GetString(span[..Math.Min(span.Length, 200)])}"
                );
            fields[i] = start..(start + end);
            start += end + 1;
        }
        fields[FieldCount - 1] = start..;

        var author = new GitSignature(_pool.Get(span[fields[2]]), _pool.Get(span[fields[3]]), ParseDate(span[fields[4]]));
        var committer = _pool.Signature(
            _pool.Get(span[fields[5]]),
            _pool.Get(span[fields[6]]),
            ParseDate(span[fields[7]]),
            author
        );
        return new CommitInfo(
            Sha(span[fields[0]]),
            Parents(span[fields[1]]),
            author,
            committer,
            Subject(span[fields[8]]),
            HasText(span[fields[9]])
        );
    }

    // From the read's pool, so commits with one subject (a repeated "Fix lint issue", a merge's default message) share
    // one string. Decoded as Encoding.UTF8.GetString decodes it; a new string only for a subject not seen yet.
    private string Subject(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
            return string.Empty;
        var maxChars = Encoding.UTF8.GetMaxCharCount(utf8.Length);
        char[]? rented = null;
        Span<char> chars = maxChars <= 256 ? stackalloc char[256] : (rented = ArrayPool<char>.Shared.Rent(maxChars));
        try
        {
            var count = Encoding.UTF8.GetChars(utf8, chars);
            return _pool.Get((ReadOnlySpan<char>)chars[..count]);
        }
        finally
        {
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented);
        }
    }

    // string.IsNullOrWhiteSpace's answer for the decoded bytes, without decoding them to a string.
    private static bool HasText(ReadOnlySpan<byte> utf8)
    {
        while (!utf8.IsEmpty)
        {
            var b = utf8[0];
            if (b < 0x80)
            {
                if (!char.IsWhiteSpace((char)b))
                    return true;
                utf8 = utf8[1..];
                continue;
            }
            Rune.DecodeFromUtf8(utf8, out var rune, out var consumed);
            if (!Rune.IsWhiteSpace(rune))
                return true;
            utf8 = utf8[consumed..];
        }
        return false;
    }

    // An ID that is not 40 hex digits (a SHA-256 repository's) is decoded on its own, unpooled.
    private string Sha(ReadOnlySpan<byte> hex) =>
        ObjectIdKey.TryFromHex(hex, out var key) && _pendingParents.Remove(key, out var known)
            ? known
            : Encoding.ASCII.GetString(hex);

    private string[] Parents(ReadOnlySpan<byte> field)
    {
        var parents = new List<string>(2);
        foreach (var range in field.Split((byte)' '))
        {
            var hex = field[range];
            if (hex.IsEmpty)
                continue;
            if (!ObjectIdKey.TryFromHex(hex, out var key))
            {
                parents.Add(Encoding.ASCII.GetString(hex));
                continue;
            }
            if (!_pendingParents.TryGetValue(key, out var parent))
            {
                parent = Encoding.ASCII.GetString(hex);
                _pendingParents.Add(key, parent);
            }
            parents.Add(parent);
        }
        return [.. parents];
    }

    private static DateTimeOffset ParseDate(ReadOnlySpan<byte> value)
    {
        Span<char> text = stackalloc char[value.Length];
        Encoding.ASCII.GetChars(value, text);
        return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.None);
    }
}
