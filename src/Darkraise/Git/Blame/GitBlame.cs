using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Git.Blame;

public sealed record BlameLine(int LineNumber, string Sha, GitSignature Author, string Summary, string Text);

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
}

// --porcelain prints a commit's author and summary only the first time the commit appears, so they are
// remembered by SHA. Every line starts with "<sha> <original line> <final line>[ <group size>]" and its
// content follows on a line that starts with a tab.
internal static class BlamePorcelainParser
{
    private sealed class CommitFields
    {
        public string Author = "";
        public string Email = "";
        public long Time;
        public TimeSpan Offset;
        public string Summary = "";
    }

    internal static IReadOnlyList<BlameLine> Parse(ReadOnlySpan<byte> output, int fallbackCodePage)
    {
        var commits = new Dictionary<string, CommitFields>(StringComparer.Ordinal);
        var pending = new List<(int LineNumber, string Sha, int Start, int Length)>();
        CommitFields? current = null;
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
            if (current is null || currentSha is null || IsHeader(line))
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
                    current = new CommitFields();
                    commits.Add(currentSha, current);
                }
                continue;
            }

            var space = line.IndexOf((byte)' ');
            var key = Encoding.ASCII.GetString(space < 0 ? line : line[..space]);
            var value = space < 0 ? "" : Encoding.UTF8.GetString(line[(space + 1)..]);
            switch (key)
            {
                case "author":
                    current.Author = value;
                    break;
                case "author-mail":
                    current.Email = value.Trim('<', '>');
                    break;
                case "author-time":
                    current.Time = ParseTime(value);
                    break;
                case "author-tz":
                    current.Offset = ParseOffset(value);
                    break;
                case "summary":
                    current.Summary = value;
                    break;
            }
        }

        var encoding = isUtf8 ? Encoding.UTF8 : TextDecoding.Fallback(fallbackCodePage);
        var lines = new BlameLine[pending.Count];
        for (var i = 0; i < lines.Length; i++)
        {
            var (lineNumber, sha, start, length) = pending[i];
            var fields = commits[sha];
            var author = new GitSignature(fields.Author, fields.Email, AuthorDate(fields));
            lines[i] = new BlameLine(lineNumber, sha, author, fields.Summary, encoding.GetString(output.Slice(start, length)));
        }
        return lines;
    }

    // A header starts with a full hexadecimal object id followed by a space.
    private static bool IsHeader(ReadOnlySpan<byte> line)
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
    private static DateTimeOffset AuthorDate(CommitFields fields)
    {
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(fields.Time).ToOffset(fields.Offset);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException($"Unusable blame author time: {fields.Time}", exception);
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
