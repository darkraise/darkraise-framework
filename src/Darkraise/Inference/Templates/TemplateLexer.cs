using System.Globalization;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Inference.Templates;

/// <summary>
/// Cuts a template into tokens and takes away the white space around its tags, with <c>trim_blocks</c> and <c>lstrip_blocks</c>
/// as every published template expects them.
/// </summary>
internal sealed class TemplateLexer
{
    // Looking up a name costs one step, however long it is.
    private const int LongestName = 256;

    private readonly string _source;
    private readonly CancellationToken _cancellationToken;
    private readonly List<TemplateToken> _tokens = [];
    private int _position;
    private int _line = 1;

    private TemplateLexer(string source, CancellationToken cancellationToken)
    {
        _source = source;
        _cancellationToken = cancellationToken;
    }

    /// <returns>The tokens, the last of them an <see cref="TemplateTokenKind.End"/>.</returns>
    internal static List<TemplateToken> Read(string template, CancellationToken cancellationToken)
    {
        string source = template.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (source.EndsWith('\n'))
            source = source[..^1];
        TemplateLexer lexer = new(source, cancellationToken);
        lexer.ReadAll();
        return lexer._tokens;
    }

    /// <summary>What Python takes for white space, which is that of .NET and four separators.</summary>
    internal static bool IsSpace(char c) => char.IsWhiteSpace(c) || c is >= '\u001C' and <= '\u001F';

    internal static MalformedFileException Broken(int line, string why) =>
        new($"The chat template is broken in line {line}: {why}.");

    internal static UnsupportedFormatException Unsupported(int line, string what) =>
        new($"The chat template uses {what} in line {line}, which is not supported.");

    internal static string Quote(string text) => text.Length > 80 ? $"'{text[..80]}…'" : $"'{text}'";

    private void ReadAll()
    {
        while (_position < _source.Length)
        {
            int tag = FindTag();
            if (tag < 0)
            {
                Add(TemplateTokenKind.Data, _source[_position..]);
                break;
            }

            char kind = _source[tag + 1];
            char sign = Peek(tag + 2) is '-' or '+' ? _source[tag + 2] : default;
            int end = FindEndOfText(tag, sign, isVariable: kind == '{');
            if (end > _position)
                Add(TemplateTokenKind.Data, _source[_position..end]);
            Advance(tag);
            int line = _line;
            Advance(tag + (sign == default ? 2 : 3));
            if (kind == '#')
                SkipComment(line);
            else
                ReadTag(kind == '%', line);
        }

        Add(TemplateTokenKind.End, "");
    }

    private int FindTag()
    {
        for (int i = _position; (i = _source.IndexOf('{', i)) >= 0; i++)
        {
            if (Peek(i + 1) is '%' or '{' or '#')
                return i;
        }

        return -1;
    }

    private int FindEndOfText(int tag, char sign, bool isVariable)
    {
        int end = tag;
        if (sign == '-')
        {
            while (end > _position && IsSpace(_source[end - 1]))
                end--;
        }
        else if (sign == default && !isVariable)
        {
            // Only a tag that begins its line loses the space before it.
            while (end > _position && _source[end - 1] != '\n' && IsSpace(_source[end - 1]))
                end--;
            if (end > 0 && _source[end - 1] != '\n')
                return tag;
        }

        return end;
    }

    private void SkipComment(int line)
    {
        int end = _source.IndexOf("#}", _position, StringComparison.Ordinal);
        if (end < 0)
            throw Broken(line, "a comment has no end");
        char sign = end > _position ? _source[end - 1] : default;
        Advance(end + 2);
        SkipSpaceAfterTag(sign, trimsLine: true);
    }

    private void ReadTag(bool isBlock, int line)
    {
        _tokens.Add(new(isBlock ? TemplateTokenKind.BlockStart : TemplateTokenKind.VariableStart, "", line));
        // Inside of brackets "}}" closes two mappings.
        int open = 0;
        while (_position < _source.Length)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (open == 0 && ReadTagEnd(isBlock))
                return;
            char c = _source[_position];
            if (IsSpace(c))
                Advance(_position + 1);
            else if (char.IsAsciiDigit(c))
                ReadNumber();
            else if (IsNameCharacter(c))
                ReadName();
            else if (c is '\'' or '"')
                ReadText();
            else
            {
                string found = ReadOperator();
                if (found is "(" or "[" or "{")
                    open++;
                else if (open > 0 && found is ")" or "]" or "}")
                    open--;
            }
        }

        throw Broken(line, "a tag has no end");
    }

    private bool ReadTagEnd(bool isBlock)
    {
        char sign = _source[_position] is '-' or '+' ? _source[_position] : default;
        int end = sign == default ? _position : _position + 1;
        if ((sign == '+' && !isBlock) || Peek(end) != (isBlock ? '%' : '}') || Peek(end + 1) != '}')
            return false;
        Add(isBlock ? TemplateTokenKind.BlockEnd : TemplateTokenKind.VariableEnd, "");
        Advance(end + 2);
        SkipSpaceAfterTag(sign, trimsLine: isBlock);
        return true;
    }

    private void SkipSpaceAfterTag(char sign, bool trimsLine)
    {
        int end = _position;
        if (sign == '-')
        {
            while (end < _source.Length && IsSpace(_source[end]))
                end++;
        }
        else if (sign != '+' && trimsLine && Peek(end) == '\n')
            end++;

        Advance(end);
    }

    private void ReadNumber()
    {
        int end = _position;
        while (char.IsAsciiDigit(Peek(end)) || (Peek(end) == '_' && char.IsAsciiDigit(Peek(end + 1))))
            end++;
        string number = _source[_position..end];
        if (Peek(end) is '.' or 'e' or 'E' && char.IsAsciiDigit(Peek(end + 1)))
            throw Unsupported(_line, $"the number {Quote(number + Peek(end) + Peek(end + 1))} that is not whole");
        Add(TemplateTokenKind.Number, number.Replace("_", "", StringComparison.Ordinal));
        Advance(end);
    }

    private void ReadName()
    {
        int end = _position;
        while (IsNameCharacter(Peek(end)))
            end++;
        string name = _source[_position..end];
        if (name.Length > LongestName)
            throw Unsupported(_line, $"a name of more than {LongestName} characters");
        // What follows is no template any more.
        if (name == "raw" && _tokens[^1].Kind == TemplateTokenKind.BlockStart)
            throw Unsupported(_line, "the statement 'raw'");
        Add(TemplateTokenKind.Name, name);
        Advance(end);
    }

    private string ReadOperator()
    {
        char c = _source[_position];
        char next = Peek(_position + 1);
        string found = (c, next) switch
        {
            ('=' or '!' or '<' or '>', '=') or ('*', '*') or ('/', '/') => _source.Substring(_position, 2),
            _ => c.ToString(),
        };
        if (found is "*" or "**" or "/" or "//")
            throw Unsupported(_line, $"the operator '{found}'");
        if (found.Length == 1 && !"+-%~()[]{},.:|=<>".Contains(c, StringComparison.Ordinal))
            throw Broken(_line, $"the character U+{(int)c:X4} has no place in a tag");
        Add(TemplateTokenKind.Operator, found);
        Advance(_position + found.Length);
        return found;
    }

    private void ReadText()
    {
        char quote = _source[_position];
        int line = _line;
        StringBuilder text = new();
        int i = _position + 1;
        while (i < _source.Length && _source[i] != quote)
        {
            if (_source[i] == '\\')
                i = ReadEscape(i + 1, text, line);
            else
                text.Append(_source[i++]);
        }

        if (i >= _source.Length)
            throw Broken(line, "a text has no closing quote");
        Add(TemplateTokenKind.Text, text.ToString());
        Advance(i + 1);
    }

    // Those of Python.
    private int ReadEscape(int i, StringBuilder text, int line)
    {
        char c = Peek(i);
        switch (c)
        {
            case '\n':
                return i + 1;
            case 'x':
                return ReadCodePoint(i + 1, digits: 2, text, line);
            case 'u':
                return ReadCodePoint(i + 1, digits: 4, text, line);
            case 'U':
                return ReadCodePoint(i + 1, digits: 8, text, line);
            case 'N':
                throw Unsupported(line, "the name of a character");
            case >= '0' and <= '7':
                int value = 0;
                for (int end = i + 3; i < end && Peek(i) is >= '0' and <= '7'; i++)
                    value = value * 8 + (_source[i] - '0');
                text.Append((char)value);
                return i;
        }

        int known = "\\'\"abfnrtv".IndexOf(c, StringComparison.Ordinal);
        if (known >= 0)
            text.Append("\\'\"\a\b\f\n\r\t\v"[known]);
        else
            text.Append('\\').Append(c);
        return i + 1;
    }

    private int ReadCodePoint(int start, int digits, StringBuilder text, int line)
    {
        if (
            start + digits > _source.Length
            || !uint.TryParse(
                _source.AsSpan(start, digits),
                NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,
                out uint value
            )
            || value > 0x10FFFF
        )
            throw Broken(line, "a text has a damaged escape");
        if (value > char.MaxValue)
            text.Append(char.ConvertFromUtf32((int)value));
        else
            text.Append((char)value);
        return start + digits;
    }

    private void Add(TemplateTokenKind kind, string text) => _tokens.Add(new(kind, text, _line));

    private void Advance(int position)
    {
        _line += _source.AsSpan(_position, position - _position).Count('\n');
        _position = position;
    }

    private char Peek(int position) => position < _source.Length ? _source[position] : default;

    private static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c == '_';
}
