using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Reflog;

// Sha is the value the entry set and PreviousSha the value before it (all zeros when the entry created the ref);
// Message is git's reflog message as written ("reset: moving to HEAD~1"); Selector names the entry for git
// ("HEAD@{2}", "refs/heads/main@{0}"). On a reftable repository PreviousSha is the next older retained entry's Sha
// and zeros mean the oldest retained entry, which after an expiry or a delete that did not rewrite the log can differ
// from the old value git stored.
public sealed record ReflogEntry(string Sha, string PreviousSha, string Selector, string Message, DateTimeOffset When);

public static class GitReflog
{
    // Newest first, at most maxCount entries; empty when the reference has no reflog (an unborn branch, a bare
    // repository). The files backend is read directly: `reflog show` has no placeholder for the old value and skips
    // entries whose commit is gone, so only the log file gives PreviousSha exactly. A reftable repository goes
    // through `reflog show`, where PreviousSha is the next older retained entry's Sha (zeros for the oldest one kept,
    // not necessarily the ref's creation) and Selector counts the entries git printed.
    public static async Task<IReadOnlyList<ReflogEntry>> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string reference = "HEAD",
        int maxCount = 200,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(reference);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        if (!IsReferenceName(reference))
            throw new ArgumentException("Expected HEAD or a full ref name such as refs/heads/main.", nameof(reference));

        if (layout.RefStorage == RefStorage.Reftable)
            return await ReadThroughGitAsync(runner, layout, reference, maxCount, cancellationToken).ConfigureAwait(false);

        var path = LogPath(layout, reference);
        return await Task.Run(
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    byte[] content;
                    try
                    {
                        using var stream = new FileStream(
                            path,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete
                        );
                        using var buffer = new MemoryStream();
                        stream.CopyTo(buffer);
                        content = buffer.ToArray();
                    }
                    // UnauthorizedAccessException: the name is a namespace (refs/heads), whose log path is a directory.
                    catch (Exception exception)
                        when (exception is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
                    {
                        return (IReadOnlyList<ReflogEntry>)[];
                    }
                    return ParseLog(content, reference, maxCount);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // One line per entry, oldest first: "<old> <new> <name> <<email>> <seconds> <+hhmm>\t<message>". A line that
    // does not parse is skipped and not counted, as git itself does when it numbers @{n}.
    internal static IReadOnlyList<ReflogEntry> ParseLog(ReadOnlySpan<byte> content, string reference, int maxCount)
    {
        var entries = new List<ReflogEntry>();
        var end = content.Length;
        while (end > 0 && entries.Count < maxCount)
        {
            var start = content[..end].LastIndexOf((byte)'\n') + 1;
            var line = content[start..end];
            end = start > 0 ? start - 1 : 0;
            if (TryParseLine(line, out var sha, out var previous, out var message, out var when))
                entries.Add(new ReflogEntry(sha, previous, Selector(reference, entries.Count), message, when));
        }
        return entries;
    }

    // `reflog show -z` output with the format %H%x00%gD%x00%gs and --date=raw: three NUL-terminated fields per
    // entry, the selector reading "<ref>@{<seconds> <+hhmm>}". The caller asked for one entry more than it returns,
    // so the last entry kept still finds its previous value.
    internal static IReadOnlyList<ReflogEntry> ParseShow(ReadOnlySpan<byte> output, string reference, int maxCount)
    {
        var fields = Encoding.UTF8.GetString(output).Split('\0');
        var records = new List<(string Sha, DateTimeOffset When, string Message)>();
        for (var i = 0; i + 2 < fields.Length; i += 3)
        {
            var selector = fields[i + 1];
            var open = selector.LastIndexOf('{');
            var close = selector.LastIndexOf('}');
            if (open < 0 || close < open || !TryParseTime(selector[(open + 1)..close], out var when))
                throw new FormatException($"Unexpected reflog selector '{selector}'.");
            records.Add((fields[i], when, fields[i + 2]));
        }

        var entries = new List<ReflogEntry>();
        for (var i = 0; i < records.Count && i < maxCount; i++)
        {
            var (sha, when, message) = records[i];
            var previous = i + 1 < records.Count ? records[i + 1].Sha : new string('0', sha.Length);
            entries.Add(new ReflogEntry(sha, previous, Selector(reference, i), message, when));
        }
        return entries;
    }

    private static async Task<IReadOnlyList<ReflogEntry>> ReadThroughGitAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string reference,
        int maxCount,
        CancellationToken cancellationToken
    )
    {
        var exists = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, ["reflog", "exists", reference]), cancellationToken)
            .ConfigureAwait(false);
        if (exists.ExitCode == 1)
            return [];
        if (!exists.Success)
            throw new GitCommandException(exists);

        var count = (maxCount == int.MaxValue ? maxCount : maxCount + 1).ToString(CultureInfo.InvariantCulture);
        var show = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    [
                        "reflog",
                        "show",
                        "-z",
                        "--date=raw",
                        "--format=%H%x00%gD%x00%gs",
                        "-n",
                        count,
                        "--end-of-options",
                        reference,
                        "--",
                    ]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!show.Success)
            throw new GitCommandException(show);
        return ParseShow(show.StandardOutput, reference, maxCount);
    }

    private static bool TryParseLine(
        ReadOnlySpan<byte> line,
        out string sha,
        out string previous,
        out string message,
        out DateTimeOffset when
    )
    {
        sha = previous = message = "";
        when = default;

        var tab = line.IndexOf((byte)'\t');
        var head = tab < 0 ? line : line[..tab];
        var firstSpace = head.IndexOf((byte)' ');
        if (firstSpace is not (40 or 64) || head.Length < firstSpace * 2 + 2 || head[firstSpace * 2 + 1] != (byte)' ')
            return false;
        var old = head[..firstSpace];
        var value = head[(firstSpace + 1)..(firstSpace * 2 + 1)];
        if (!IsHex(old) || !IsHex(value))
            return false;

        var identity = head[(firstSpace * 2 + 2)..];
        var close = identity.LastIndexOf((byte)'>');
        if (close < 0 || !TryParseTime(Encoding.UTF8.GetString(identity[(close + 1)..]).Trim(), out when))
            return false;

        previous = Encoding.ASCII.GetString(old);
        sha = Encoding.ASCII.GetString(value);
        message = tab < 0 ? "" : Encoding.UTF8.GetString(line[(tab + 1)..]).TrimEnd('\r');
        return true;
    }

    // The last second DateTimeOffset holds (9999-12-31T23:59:59Z); a parsed second count is never negative.
    private const long MaxUnixSeconds = 253402300799;

    // "<seconds> <+hhmm>", git's raw date.
    private static bool TryParseTime(string text, out DateTimeOffset when)
    {
        when = default;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (
            parts.Length != 2
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || parts[1].Length != 5
            || parts[1][0] is not ('+' or '-')
            || !int.TryParse(parts[1].AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            || !int.TryParse(parts[1].AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
        )
            return false;

        // A damaged entry can name a time DateTimeOffset cannot hold; it is skipped rather than aborting the whole read.
        if (seconds > MaxUnixSeconds)
            return false;

        var offset = new TimeSpan(hours, minutes, 0);
        if (parts[1][0] == '-')
            offset = -offset;
        // DateTimeOffset only holds offsets up to 14 hours.
        if (offset.Duration() > TimeSpan.FromHours(14))
            offset = TimeSpan.Zero;
        var instant = DateTimeOffset.FromUnixTimeSeconds(seconds);
        // At the end of the range the local time can overflow even for an offset that is allowed.
        when = instant.UtcTicks + offset.Ticks <= DateTime.MaxValue.Ticks ? instant.ToOffset(offset) : instant;
        return true;
    }

    private static bool IsHex(ReadOnlySpan<byte> text)
    {
        foreach (var b in text)
        {
            if (b is not ((>= (byte)'0' and <= (byte)'9') or (>= (byte)'a' and <= (byte)'f')))
                return false;
        }
        return true;
    }

    private static string Selector(string reference, int index) =>
        reference + "@{" + index.ToString(CultureInfo.InvariantCulture) + "}";

    // HEAD and the refs git keeps per worktree log under the worktree's own git dir; everything else is shared.
    private static string LogPath(RepositoryLayout layout, string reference)
    {
        var perWorktree =
            reference == "HEAD"
            || reference.StartsWith("refs/bisect/", StringComparison.Ordinal)
            || reference.StartsWith("refs/worktree/", StringComparison.Ordinal)
            || reference.StartsWith("refs/rewritten/", StringComparison.Ordinal);
        var root = perWorktree ? layout.GitDir : layout.CommonDir;
        return Path.Combine(root, "logs", reference.Replace('/', Path.DirectorySeparatorChar));
    }

    // A name that cannot climb out of the logs directory: HEAD, or refs/ followed by plain path segments.
    private static bool IsReferenceName(string reference)
    {
        if (reference == "HEAD")
            return true;
        if (!reference.StartsWith("refs/", StringComparison.Ordinal))
            return false;
        foreach (var segment in reference.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..")
                return false;
            foreach (var character in segment)
            {
                if (char.IsControl(character) || character is '\\' or ':' or '<' or '>' or '|' or '"' or '?' or '*')
                    return false;
            }
        }
        return true;
    }
}
