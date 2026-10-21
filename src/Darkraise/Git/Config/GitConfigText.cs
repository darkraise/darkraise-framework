using System.Text;

namespace Darkraise.Git.Config;

// git's config-file grammar (config.c: git_parse_source, get_base_var, get_value, parse_value), so a file reads as
// `git config -f <file> --list` reads it: # and ; comments outside quotes, quoted values with \" \\ \n \t \b escapes,
// backslash-newline continuations, a name without "=" as true, and [section "subsection"] or the older
// [section.subsection]. Anything git rejects throws FormatException.
internal static class GitConfigText
{
    internal static IReadOnlyList<GitConfigEntry> Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var reader = new Reader(content);
        var entries = new List<GitConfigEntry>();
        var section = "";
        var comment = false;
        while (true)
        {
            var c = reader.Next();
            if (c == '\n')
            {
                if (reader.AtEnd)
                    return entries;
                comment = false;
                continue;
            }
            if (comment || IsSpace(c))
                continue;
            if (c is '#' or ';')
            {
                comment = true;
                continue;
            }
            if (c == '[')
            {
                section = ReadSection(reader) ?? throw reader.Error();
                continue;
            }
            if (!char.IsAsciiLetter(c))
                throw reader.Error();
            var (name, value) = ReadVariable(reader, c);
            // git lists a name written before any section header as the bare name.
            var key = section.Length == 0 ? name : $"{section}.{name}";
            entries.Add(new GitConfigEntry(key, value ?? "true", GitConfigScope.Local, null));
        }
    }

    private static string? ReadSection(Reader reader)
    {
        var name = new StringBuilder();
        while (true)
        {
            var c = reader.Next();
            if (reader.AtEnd)
                return null;
            if (c == ']')
                return name.Length == 0 ? null : name.ToString();
            if (IsSpace(c))
                return ReadSubsection(reader, name, c);
            if (!IsKeyChar(c) && c != '.')
                return null;
            name.Append(char.ToLowerInvariant(c));
        }
    }

    private static string? ReadSubsection(Reader reader, StringBuilder name, char c)
    {
        do
        {
            if (c == '\n')
                return null;
            c = reader.Next();
        } while (IsSpace(c));
        if (c != '"')
            return null;

        name.Append('.');
        while (true)
        {
            c = reader.Next();
            if (c == '\n')
                return null;
            if (c == '"')
                break;
            // Inside a subsection a backslash escapes any character, and is dropped.
            if (c == '\\')
            {
                c = reader.Next();
                if (c == '\n')
                    return null;
            }
            name.Append(c);
        }
        return reader.Next() == ']' ? name.ToString() : null;
    }

    private static (string Name, string? Value) ReadVariable(Reader reader, char first)
    {
        var name = new StringBuilder().Append(char.ToLowerInvariant(first));
        char c;
        while (true)
        {
            c = reader.Next();
            if (reader.AtEnd || !IsKeyChar(c))
                break;
            name.Append(char.ToLowerInvariant(c));
        }
        while (c is ' ' or '\t')
            c = reader.Next();
        if (c == '\n')
            return (name.ToString(), null);
        if (c != '=')
            throw reader.Error();
        return (name.ToString(), ParseValue(reader) ?? throw reader.Error());
    }

    // Leading and trailing whitespace outside quotes is dropped, whitespace between words is kept as written.
    private static string? ParseValue(Reader reader)
    {
        var value = new StringBuilder();
        var quote = false;
        var comment = false;
        var trimLength = 0;
        while (true)
        {
            var c = reader.Next();
            if (c == '\n')
            {
                if (quote)
                    return null;
                if (trimLength > 0)
                    value.Length = trimLength;
                return value.ToString();
            }
            if (comment)
                continue;
            if (IsSpace(c) && !quote)
            {
                if (trimLength == 0)
                    trimLength = value.Length;
                if (value.Length > 0)
                    value.Append(c);
                continue;
            }
            if (!quote && (c is ';' or '#'))
            {
                comment = true;
                continue;
            }
            trimLength = 0;
            if (c == '\\')
            {
                c = reader.Next();
                switch (c)
                {
                    case '\n':
                        continue;
                    case 't':
                        c = '\t';
                        break;
                    case 'b':
                        c = '\b';
                        break;
                    case 'n':
                        c = '\n';
                        break;
                    case '\\':
                    case '"':
                        break;
                    default:
                        return null;
                }
                value.Append(c);
                continue;
            }
            if (c == '"')
            {
                quote = !quote;
                continue;
            }
            value.Append(c);
        }
    }

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r';

    private static bool IsKeyChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '-';

    // Yields "\r\n" as '\n', and '\n' forever once the text ends (AtEnd), as git's get_next_char does at EOF.
    private sealed class Reader(string text)
    {
        private const char ByteOrderMark = (char)0xFEFF;

        private int _position = text.Length > 0 && text[0] == ByteOrderMark ? 1 : 0;
        private int _line = 1;
        private bool _afterNewline;

        public bool AtEnd { get; private set; }

        public char Next()
        {
            if (_afterNewline)
            {
                _line++;
                _afterNewline = false;
            }
            if (_position >= text.Length)
            {
                AtEnd = true;
                return '\n';
            }
            var c = text[_position++];
            if (c == '\r' && _position < text.Length && text[_position] == '\n')
            {
                _position++;
                c = '\n';
            }
            if (c == '\n')
                _afterNewline = true;
            return c;
        }

        public FormatException Error() => new($"Bad git config line {_line}.");
    }
}
