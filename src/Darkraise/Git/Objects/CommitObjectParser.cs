using System.Text;
using Darkraise.Git.Log;

namespace Darkraise.Git.Objects;

public sealed record ParsedCommit(
    string Sha,
    string Tree,
    IReadOnlyList<string> Parents,
    GitSignature Author,
    GitSignature Committer,
    string? Encoding,
    string Message
);

// Tree, parents and the date git sorts by, read the way git's parse_commit_buffer reads them.
internal readonly record struct CommitHeader(string Tree, string[] Parents, ulong CommitDate);

public static class CommitObjectParser
{
    private const int TreeLineLength = 46;
    private const int ParentLineLength = 48;
    private const long MaxUnixSeconds = 253_402_300_799;
    private const int MaxOffsetMinutes = 14 * 60;

    // Single-byte encodings whose .NET decoding matched git's iconv for every byte value (probe, git 2.53.0).
    // Any other declared encoding throws NotSupportedException, so callers read the commit through git.
    internal static readonly HashSet<string> VerifiedEncodings = new(StringComparer.OrdinalIgnoreCase)
    {
        "ISO-8859-1",
        "ISO-8859-2",
        "ISO-8859-4",
        "ISO-8859-5",
        "ISO-8859-9",
        "ISO-8859-13",
        "ISO-8859-15",
        "windows-1250",
        "windows-1251",
        "windows-1252",
        "windows-1254",
        "windows-1256",
        "KOI8-R",
        "US-ASCII",
        "latin1",
        "cp1252",
    };

    static CommitObjectParser()
    {
        // Commit encodings such as ISO-8859-1 or Shift_JIS need the code-page encodings; the provider is in-box.
        System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static ParsedCommit Parse(string sha, ReadOnlySpan<byte> content)
    {
        ArgumentNullException.ThrowIfNull(sha);

        return Parse(sha, content, ParseHeader(sha, content));
    }

    // For a caller that already holds ParseHeader's result for this content, so the header is not parsed twice. With a
    // pool, names and emails are the read's shared strings and a committer equal to the author is the author.
    internal static ParsedCommit Parse(string sha, ReadOnlySpan<byte> content, CommitHeader header, IdentityPool? pool = null)
    {
        var encodingName = FindHeader(content, "encoding"u8);
        var text = Decode(sha, content, encodingName);

        string? author = null;
        string? committer = null;
        var position = 0;
        while (position < text.Length)
        {
            var end = text.IndexOf('\n', position);
            if (end < 0)
                end = text.Length;
            if (end == position)
                break;

            var line = text.AsSpan(position, end - position);
            // git's pretty printer keeps the last author and committer lines it sees.
            if (line.StartsWith("author ", StringComparison.Ordinal))
                author = line[7..].ToString();
            else if (line.StartsWith("committer ", StringComparison.Ordinal))
                committer = line[10..].ToString();
            position = end + 1;
        }

        if (author is null || committer is null)
            throw new InvalidDataException($"Commit {sha} has no author or committer line.");
        var message = position < text.Length ? text[(position + 1)..] : string.Empty;

        var authorSignature = ParseSignature(sha, author, pool);
        var committerSignature = ParseSignature(sha, committer, pool);
        if (pool is not null)
        {
            committerSignature = pool.Signature(
                committerSignature.Name,
                committerSignature.Email,
                committerSignature.When,
                authorSignature
            );
        }
        return new ParsedCommit(sha, header.Tree, header.Parents, authorSignature, committerSignature, encodingName, message);
    }

    // git's %s: skip leading blank lines, then join the first paragraph's lines with single spaces,
    // each line stripped of trailing whitespace. With a pool, commits with one subject share one string.
    internal static string ExtractSubject(string message, IdentityPool? pool = null)
    {
        ArgumentNullException.ThrowIfNull(message);

        var position = 0;
        while (NextLine(message, position, out var length, out var trimmed) && trimmed == 0)
            position += length;

        var subject = new StringBuilder();
        while (NextLine(message, position, out var length, out var trimmed) && trimmed > 0)
        {
            if (subject.Length > 0)
                subject.Append(' ');
            subject.Append(message, position, trimmed);
            position += length;
        }
        var text = subject.ToString();
        return pool?.Get(text) ?? text;
    }

    // git's %b is non-blank: past leading blank lines and the subject paragraph, any line has a non-space character.
    internal static bool HasBody(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var position = 0;
        while (NextLine(message, position, out var length, out var trimmed) && trimmed == 0)
            position += length;
        while (NextLine(message, position, out var length, out var trimmed) && trimmed > 0)
            position += length;
        while (NextLine(message, position, out var length, out var trimmed))
        {
            if (trimmed > 0)
                return true;
            position += length;
        }
        return false;
    }

    internal static CommitHeader ParseHeader(string sha, ReadOnlySpan<byte> content)
    {
        if (content.Length <= TreeLineLength || !content.StartsWith("tree "u8) || content[TreeLineLength - 1] != (byte)'\n')
            throw new InvalidDataException($"Commit {sha} is not a commit object.");

        var tree = ReadHex(sha, content.Slice(5, ObjectId.HexLength));
        var position = TreeLineLength;
        var parents = new List<string>(2);
        while (position + ParentLineLength - 1 < content.Length && content[position..].StartsWith("parent "u8))
        {
            if (content.Length <= position + ParentLineLength || content[position + ParentLineLength - 1] != (byte)'\n')
                throw new InvalidDataException($"Commit {sha} has a malformed parent line.");
            parents.Add(ReadHex(sha, content.Slice(position + 7, ObjectId.HexLength)));
            position += ParentLineLength;
        }

        return new CommitHeader(tree, [.. parents], ParseCommitDate(content[position..]));
    }

    // git's parse_commit_date: the number after the last '>' of a committer line that directly follows the
    // author line; 0 when the header does not have that shape.
    internal static ulong ParseCommitDate(ReadOnlySpan<byte> rest)
    {
        if (rest.Length <= 6 || !rest.StartsWith("author"u8))
            return 0;
        var authorEnd = rest.IndexOf((byte)'\n');
        if (authorEnd < 0)
            return 0;
        var line = rest[(authorEnd + 1)..];
        if (line.Length <= 9 || !line.StartsWith("committer"u8))
            return 0;
        var eol = line.IndexOf((byte)'\n');
        if (eol < 0)
            return 0;
        line = line[..eol];
        var greater = line.LastIndexOf((byte)'>');
        if (greater < 0)
            return 0;

        var position = greater + 1;
        while (position < line.Length && IsGitSpace((char)line[position]))
            position++;
        if (position >= line.Length || !(char.IsAsciiDigit((char)line[position]) || line[position] == (byte)'-'))
            return 0;

        var negative = line[position] == (byte)'-';
        if (negative)
            position++;
        var value = ParseUnsigned(line[position..], out var overflow);
        if (overflow)
            return ulong.MaxValue;
        return negative ? unchecked(0UL - value) : value;
    }

    internal static GitSignature ParseSignature(string sha, string ident) => ParseSignature(sha, ident, null);

    internal static GitSignature ParseSignature(string sha, string ident, IdentityPool? pool)
    {
        var less = ident.IndexOf('<');
        var greater = less < 0 ? -1 : ident.IndexOf('>', less + 1);
        if (greater < 0)
            throw new InvalidDataException($"Commit {sha} has a malformed identity '{ident}'.");

        var nameEnd = less;
        while (nameEnd > 0 && IsGitSpace(ident[nameEnd - 1]))
            nameEnd--;
        var name = pool?.Get(ident.AsSpan(0, nameEnd)) ?? ident[..nameEnd];
        var email = pool?.Get(ident.AsSpan(less + 1, greater - less - 1)) ?? ident[(less + 1)..greater];

        var position = ident.LastIndexOf('>') + 1;
        while (position < ident.Length && IsGitSpace(ident[position]))
            position++;
        var dateStart = position;
        while (position < ident.Length && char.IsAsciiDigit(ident[position]))
            position++;
        var dateEnd = position;
        while (position < ident.Length && IsGitSpace(ident[position]))
            position++;
        if (dateEnd == dateStart || position >= ident.Length || ident[position] is not ('+' or '-'))
            throw new InvalidDataException($"Commit {sha} has an identity without a date: '{ident}'.");
        var sign = ident[position] == '-' ? -1 : 1;
        var tzStart = ++position;
        while (position < ident.Length && char.IsAsciiDigit(ident[position]))
            position++;
        if (position == tzStart)
            throw new InvalidDataException($"Commit {sha} has an identity without a time zone: '{ident}'.");

        // git's show_ident_date: a date beyond time_t shows as the epoch in UTC, and a zone beyond int as UTC.
        var seconds = ParseUnsigned(Encoding.ASCII.GetBytes(ident[dateStart..dateEnd]), out var overflow);
        ulong zone = 0;
        if (overflow || seconds > long.MaxValue)
        {
            seconds = 0;
        }
        else
        {
            zone = ParseUnsigned(Encoding.ASCII.GetBytes(ident[tzStart..position]), out var zoneOverflow);
            if (zoneOverflow || zone >= (sign > 0 ? int.MaxValue : 2_147_483_648UL))
                zone = 0;
        }
        if (seconds > MaxUnixSeconds)
            throw new InvalidDataException($"Commit {sha} has a date past year 9999: '{ident}'.");

        var hours = zone / 100;
        var minutes = zone % 100;
        if (minutes >= 60 || hours * 60 + minutes > MaxOffsetMinutes)
            throw new InvalidDataException($"Commit {sha} has a time zone outside ±14:00: '{ident}'.");

        var offset = TimeSpan.FromMinutes(sign * (int)(hours * 60 + minutes));
        var local = (long)seconds + (long)offset.TotalSeconds;
        if (local > MaxUnixSeconds)
            throw new InvalidDataException($"Commit {sha} has a local time past year 9999: '{ident}'.");
        var when = DateTimeOffset.FromUnixTimeSeconds((long)seconds).ToOffset(offset);
        return new GitSignature(name, email, when);
    }

    // git re-encodes the whole commit to UTF-8 when its encoding header names another encoding, and shows
    // the raw bytes when that conversion fails; the raw bytes are then read as UTF-8 like any git output.
    private static string Decode(string sha, ReadOnlySpan<byte> content, string? encodingName)
    {
        var nul = content.IndexOf((byte)0);
        if (nul >= 0)
            content = content[..nul];

        if (encodingName is not null && !IsUtf8Name(encodingName))
        {
            if (!VerifiedEncodings.Contains(encodingName))
            {
                throw new NotSupportedException(
                    $"Commit {sha} declares encoding '{encodingName}', which is not verified to decode as git's iconv does."
                );
            }

            var encoding = System.Text.Encoding.GetEncoding(
                encodingName,
                EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback
            );
            try
            {
                var decoded = encoding.GetString(content);
                if (!HasUndefinedWindowsByte(encoding, decoded))
                    return decoded;
            }
            catch (DecoderFallbackException)
            {
                // Not valid in the declared encoding: git falls back to the raw bytes.
            }
        }

        return System.Text.Encoding.UTF8.GetString(content);
    }

    // .NET maps the bytes the Windows code pages leave undefined (0x81 in windows-1252, for one) to C1
    // controls, where iconv rejects them; every defined byte of those code pages decodes to something else.
    private static bool HasUndefinedWindowsByte(System.Text.Encoding encoding, string decoded) =>
        encoding.CodePage is >= 1250 and <= 1258 && decoded.Any(c => c is >= '\u0080' and <= '\u009f');

    private static bool IsUtf8Name(string name) =>
        name.Equals("utf-8", StringComparison.OrdinalIgnoreCase) || name.Equals("utf8", StringComparison.OrdinalIgnoreCase);

    private static string? FindHeader(ReadOnlySpan<byte> content, ReadOnlySpan<byte> key)
    {
        var position = 0;
        while (position < content.Length)
        {
            var end = content[position..].IndexOf((byte)'\n');
            end = end < 0 ? content.Length : position + end;
            if (end == position)
                return null;
            var line = content[position..end];
            if (line.Length > key.Length && line.StartsWith(key) && line[key.Length] == (byte)' ')
                return Encoding.Latin1.GetString(line[(key.Length + 1)..]);
            position = end + 1;
        }
        return null;
    }

    private static bool NextLine(string text, int position, out int length, out int trimmed)
    {
        if (position >= text.Length)
        {
            length = trimmed = 0;
            return false;
        }

        var newline = text.IndexOf('\n', position);
        length = newline < 0 ? text.Length - position : newline - position + 1;
        trimmed = length;
        while (trimmed > 0 && IsGitSpace(text[position + trimmed - 1]))
            trimmed--;
        return true;
    }

    private static string ReadHex(string sha, ReadOnlySpan<byte> hex)
    {
        foreach (var digit in hex)
        {
            if (!char.IsAsciiHexDigit((char)digit))
                throw new InvalidDataException($"Commit {sha} has a malformed object id.");
        }
        return Encoding.ASCII.GetString(hex).ToLowerInvariant();
    }

    // strtoumax over the leading digits; true overflow saturates like the C library does.
    private static ulong ParseUnsigned(ReadOnlySpan<byte> digits, out bool overflow)
    {
        overflow = false;
        ulong value = 0;
        foreach (var digit in digits)
        {
            if (!char.IsAsciiDigit((char)digit))
                break;
            var next = (ulong)(digit - '0');
            if (value > (ulong.MaxValue - next) / 10)
            {
                overflow = true;
                return ulong.MaxValue;
            }
            value = value * 10 + next;
        }
        return value;
    }

    // git's isspace: space, tab, line feed and carriage return only.
    internal static bool IsGitSpace(char c) => c is ' ' or '\t' or '\n' or '\r';
}
