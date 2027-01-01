using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Documents.Epub;

/// <summary>
/// Finds the passages in the source of an XHTML document. It reads the document from its start to its end once and keeps
/// going where the document is not well formed.
/// </summary>
internal sealed class EpubTextScanner(string source)
{
    private const char SoftHyphen = '\u00AD';
    private const int NotSkipping = -1;

    private static readonly SearchValues<char> s_special = SearchValues.Create(" \t\r\n\f\u00AD");
    private static readonly SearchValues<char> s_nameEnds = SearchValues.Create(" \t\r\n\f/>");
    private static readonly SearchValues<char> s_digits = SearchValues.Create("0123456789");
    private static readonly SearchValues<char> s_hexDigits = SearchValues.Create("0123456789abcdefABCDEF");
    private static readonly FrozenDictionary<string, ElementKind> s_kinds = new Dictionary<ElementKind, string>
    {
        [ElementKind.Block] =
            "address article aside blockquote body caption center dd details dialog dir div dl dt fieldset figcaption figure "
            + "footer form frameset h1 h2 h3 h4 h5 h6 header hgroup html legend li main menu nav ol optgroup option p search "
            + "section summary table tbody td tfoot th thead tr ul",
        [ElementKind.EmptyBlock] = "hr",
        [ElementKind.LineBreak] = "br",
        [ElementKind.Picture] = "img",
        [ElementKind.Empty] = "area base col embed input link meta param source track wbr",
        [ElementKind.Hidden] = "script style",
        [ElementKind.HiddenBlock] = "head pre",
        [ElementKind.Object] = "code math svg",
    }
        .SelectMany(kind => kind.Value.Split(' ').Select(name => (Name: name, Kind: kind.Key)))
        .ToFrozenDictionary(one => one.Name, one => one.Kind, StringComparer.OrdinalIgnoreCase);

    private readonly List<EpubPassage> _passages = [];
    private readonly StringBuilder _text = new();
    private readonly List<EpubTextPart> _parts = [];
    private string? _textLanguage;
    private string? _blockLanguage;
    private bool _hasSeveralLanguages;

    private readonly Stack<OpenElement> _open = new();

    // How many elements of each name are open, so that an end tag without its start tag costs no search.
    private readonly Dictionary<string, int> _openCounts = new(StringComparer.OrdinalIgnoreCase);

    // The number of open elements around the one whose content is left out.
    private int _skippedFrom = NotSkipping;
    private int _objectStart = NotSkipping;
    private int _position;

    private enum ElementKind
    {
        Inline,
        Block,
        EmptyBlock,
        LineBreak,
        Picture,
        Empty,
        Hidden,
        HiddenBlock,
        Object,
    }

    private string? Language => _open.TryPeek(out OpenElement element) ? element.Language : null;

    internal List<EpubPassage> Read()
    {
        while (_position < source.Length)
        {
            char one = source[_position];
            if (one == '&')
                ReadReference();
            else if (one != '<')
            {
                int length = source.AsSpan(_position).IndexOfAny('<', '&');
                int end = length < 0 ? source.Length : _position + length;
                AddText(_position, end, isInCData: false);
                _position = end;
            }
            else if (!TryReadMarkup())
            {
                AddCharacters(EpubTextPartKind.Bare, "<", _position, 1);
                _position++;
            }
        }

        EndPassage();
        return _passages;
    }

    private bool TryReadMarkup()
    {
        ReadOnlySpan<char> rest = source.AsSpan(_position);
        if (rest.StartsWith("<!--"))
            _position = FindAfter("-->", _position + 4);
        else if (rest.StartsWith("<![CDATA["))
        {
            int start = _position + "<![CDATA[".Length;
            _position = FindAfter("]]>", start);
            AddText(start, source.AsSpan(start, _position - start).EndsWith("]]>") ? _position - 3 : _position, isInCData: true);
        }
        else if (rest.StartsWith("<?"))
            _position = FindAfter("?>", _position + 2);
        else if (rest.StartsWith("<!"))
            SkipDeclaration();
        else
            return TryReadTag();
        return true;
    }

    private int FindAfter(string text, int start)
    {
        int found = source.IndexOf(text, start, StringComparison.Ordinal);
        return found < 0 ? source.Length : found + text.Length;
    }

    private void SkipDeclaration()
    {
        bool isInSubset = false;
        for (_position += 2; _position < source.Length; )
        {
            char one = source[_position++];
            if (one is '"' or '\'')
                _position = FindAfter(one == '"' ? "\"" : "'", _position);
            else if (one == '<' && source.AsSpan(_position).StartsWith("!--"))
                _position = FindAfter("-->", _position + 3);
            else if (one == '[')
                isInSubset = true;
            else if (one == ']')
                isInSubset = false;
            else if (one == '>' && !isInSubset)
                return;
        }
    }

    private bool TryReadTag()
    {
        int start = _position;
        bool isEnd = start + 1 < source.Length && source[start + 1] == '/';
        int nameStart = start + (isEnd ? 2 : 1);
        if (nameStart >= source.Length || !IsNameStart(source[nameStart]))
            return false;
        int end = FindTagEnd(nameStart);
        if (end < 0)
            return false;

        ReadOnlySpan<char> tag = source.AsSpan(nameStart, end - nameStart);
        int nameLength = tag.IndexOfAny(s_nameEnds);
        ReadOnlySpan<char> name = nameLength < 0 ? tag : tag[..nameLength];
        _position = end + 1;
        if (isEnd)
            Close(name, start);
        else
            Open(name, tag[name.Length..], start);
        return true;
    }

    private static bool IsNameStart(char one) => char.IsAsciiLetter(one) || one is '_' or ':' || one > '\u007F';

    // A tag with a "<" in it is none, because the sign before it was meant as text, unless the "<" is in the value of an attribute.
    // In what is left out it is none even so: nothing there can be escaped, and an edit behind it must not make a tag of it.
    private int FindTagEnd(int position)
    {
        int start = position;
        while (true)
        {
            int length = source.AsSpan(position).IndexOfAny("<>\"'");
            if (length < 0 || source[position + length] == '<')
                return -1;
            position += length;
            char one = source[position];
            if (one == '>')
                return position;
            bool isValue = source.AsSpan(start, position - start).TrimEnd(" \t\r\n\f").EndsWith("=");
            length = source.AsSpan(++position).IndexOf(one);
            if (length < 0)
                return -1;
            bool hasSign = source.AsSpan(position, length).Contains('<');
            position += length + 1;
            if (
                hasSign
                && !(_skippedFrom == NotSkipping && isValue && position < source.Length && s_nameEnds.Contains(source[position]))
            )
                return -1;
        }
    }

    private void Open(ReadOnlySpan<char> name, ReadOnlySpan<char> attributes, int start)
    {
        bool isEmpty = attributes.EndsWith("/");
        ElementKind kind = GetKind(name);
        if (kind is ElementKind.LineBreak or ElementKind.Picture or ElementKind.Empty or ElementKind.EmptyBlock)
            isEmpty = true;
        if (_skippedFrom == NotSkipping)
        {
            if (kind is ElementKind.Block or ElementKind.EmptyBlock or ElementKind.HiddenBlock)
                EndPassage();
            else if (kind == ElementKind.LineBreak)
                AddLineBreak(start);
            else if (kind == ElementKind.Picture || (kind == ElementKind.Object && isEmpty))
                AddObject(start, _position);
            if (!isEmpty && kind is ElementKind.Hidden or ElementKind.HiddenBlock or ElementKind.Object)
            {
                _skippedFrom = _open.Count;
                _objectStart = kind == ElementKind.Object ? start : NotSkipping;
            }
        }

        if (isEmpty)
            return;
        var counts = _openCounts.GetAlternateLookup<ReadOnlySpan<char>>();
        string key = counts.TryGetValue(name, out string? known, out int count) ? known : name.ToString();
        _openCounts[key] = count + 1;
        string? language = ReadLanguage(attributes) ?? Language;
        bool isBlock = kind == ElementKind.Block;
        string? blockLanguage = isBlock || !_open.TryPeek(out OpenElement parent) ? language : parent.BlockLanguage;
        _open.Push(new(key, language, blockLanguage, isBlock));
    }

    private void Close(ReadOnlySpan<char> name, int start)
    {
        var counts = _openCounts.GetAlternateLookup<ReadOnlySpan<char>>();
        if (!counts.TryGetValue(name, out int count) || count == 0)
        {
            if (_skippedFrom == NotSkipping && GetKind(name) == ElementKind.Block)
                EndPassage();
            return;
        }

        bool isFound = false;
        while (!isFound)
        {
            OpenElement element = _open.Pop();
            _openCounts[element.Name]--;
            isFound = name.Equals(element.Name, StringComparison.OrdinalIgnoreCase);
            if (_open.Count == _skippedFrom)
            {
                _skippedFrom = NotSkipping;
                if (_objectStart != NotSkipping)
                    AddObject(_objectStart, isFound ? _position : start);
            }
            else if (element.IsBlock && _skippedFrom == NotSkipping)
                EndPassage();
        }
    }

    private static ElementKind GetKind(ReadOnlySpan<char> name) =>
        s_kinds.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name[(name.LastIndexOf(':') + 1)..], out ElementKind kind)
            ? kind
            : ElementKind.Inline;

    // The language of XML goes before that of HTML; an empty one says that the language is not known.
    private static string? ReadLanguage(ReadOnlySpan<char> attributes)
    {
        if (!attributes.Contains("lang", StringComparison.Ordinal))
            return null;
        string? language = null;
        while (true)
        {
            attributes = attributes.TrimStart(" \t\r\n\f/");
            int equals = attributes.IndexOf('=');
            if (equals < 0)
                return language;
            ReadOnlySpan<char> name = attributes[..equals].TrimEnd(" \t\r\n\f");
            attributes = attributes[(equals + 1)..].TrimStart(" \t\r\n\f");
            if (attributes.IsEmpty || attributes[0] is not ('"' or '\''))
                return language;
            int end = attributes[1..].IndexOf(attributes[0]);
            if (end < 0)
                return language;
            ReadOnlySpan<char> value = attributes.Slice(1, end).Trim();
            attributes = attributes[(end + 2)..];
            if (name is "xml:lang")
                return value.ToString();
            if (name is "lang")
                language = value.ToString();
        }
    }

    private void ReadReference()
    {
        int start = _position++;
        int end = _position;
        if (end < source.Length && source[end] == '#')
            end++;
        while (end < source.Length && (char.IsLetterOrDigit(source[end]) || source[end] is '_' or '-' or '.' or ':'))
            end++;
        ReadOnlySpan<char> name = source.AsSpan(_position, end - _position);
        if (end >= source.Length || source[end] != ';' || !TryDecode(name, out string? text))
        {
            // As HTML readers show it, which take the old names without the ";".
            text = NamedReferences.Match(source.AsSpan(_position), inAttributeValue: false, out int length);
            _position += length;
            if (text is not null && text[0] == SoftHyphen)
                AddHidden(EpubTextPartKind.SoftHyphen, start, _position - start, isInCData: false);
            else
                AddCharacters(EpubTextPartKind.Bare, text ?? "&", start, _position - start);
            return;
        }

        _position = end + 1;
        if (text is null)
            AddObject(start, _position);
        else if (text is " " or "\t" or "\n" or "\r")
            AddWhiteSpace(EpubTextPartKind.Reference, start, _position - start, isInCData: false);
        else if (text[0] == SoftHyphen)
            AddHidden(EpubTextPartKind.SoftHyphen, start, _position - start, isInCData: false);
        else
            AddCharacters(EpubTextPartKind.Reference, text, start, _position - start);
    }

    // Null is the text of an entity that is not of XML or HTML, or that is more than one character.
    private static bool TryDecode(ReadOnlySpan<char> name, out string? text)
    {
        text = null;
        if (name.IsEmpty || name is "#")
            return false;
        if (name[0] != '#')
        {
            if (
                NamedReferences.Texts.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out string? known)
                && known.Length == (char.IsHighSurrogate(known[0]) ? 2 : 1)
            )
                text = known;
            return true;
        }

        ReadOnlySpan<char> digits = name[1..];
        bool isHex = digits[0] is 'x' or 'X';
        if (isHex)
            digits = digits[1..];
        if (digits.IsEmpty || digits.ContainsAnyExcept(isHex ? s_hexDigits : s_digits))
            return false;
        // Too large a number does not fit and is as wrong as one of a surrogate.
        bool isNumber = int.TryParse(
            digits,
            isHex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
            CultureInfo.InvariantCulture,
            out int value
        );
        text = isNumber && value > 0 && Rune.TryCreate(value, out Rune rune) ? rune.ToString() : "\uFFFD";
        return true;
    }

    private void AddText(int start, int end, bool isInCData)
    {
        while (start < end && _skippedFrom == NotSkipping)
        {
            int length = source.AsSpan(start, end - start).IndexOfAny(s_special);
            if (length < 0)
                length = end - start;
            if (length > 0)
            {
                AddLanguage();
                AddPart(EpubTextPartKind.Literal, isInCData, length, start, length);
                _text.Append(source, start, length);
                start += length;
                continue;
            }

            if (source[start] == SoftHyphen)
                AddHidden(EpubTextPartKind.SoftHyphen, start, 1, isInCData);
            else
                AddWhiteSpace(EpubTextPartKind.Literal, start, 1, isInCData);
            start++;
        }
    }

    private void AddCharacters(EpubTextPartKind kind, string text, int start, int length)
    {
        if (_skippedFrom != NotSkipping)
            return;
        AddLanguage();
        AddPart(kind, isInCData: false, text.Length, start, length);
        _text.Append(text);
    }

    private void AddWhiteSpace(EpubTextPartKind kind, int start, int length, bool isInCData)
    {
        if (_skippedFrom != NotSkipping)
            return;
        if (_text.Length == 0 || _text[^1] == ' ')
        {
            AddHidden(EpubTextPartKind.WhiteSpace, start, length, isInCData);
            return;
        }

        AddPart(kind, isInCData, 1, start, length);
        _text.Append(' ');
    }

    private void AddLineBreak(int start)
    {
        if (_text.Length == 0 || _text[^1] == ' ')
            return;
        AddPart(EpubTextPartKind.Object, isInCData: false, 1, start, _position - start);
        _text.Append(' ');
    }

    private void AddObject(int start, int end)
    {
        if (_skippedFrom != NotSkipping)
            return;
        AddPart(EpubTextPartKind.Object, isInCData: false, 1, start, end - start);
        _text.Append(EpubPassage.Object);
    }

    private void AddHidden(EpubTextPartKind kind, int start, int length, bool isInCData)
    {
        if (_skippedFrom == NotSkipping && _text.Length > 0)
            AddPart(kind, isInCData, 0, start, length);
    }

    private void AddPart(EpubTextPartKind kind, bool isInCData, int textLength, int start, int length)
    {
        if (
            kind is EpubTextPartKind.Literal or EpubTextPartKind.WhiteSpace
            && _parts is [.., var last]
            && last.Kind == kind
            && last.IsInCData == isInCData
            && last.SourceEnd == start
        )
        {
            _parts[^1] = last with { TextLength = last.TextLength + textLength, SourceLength = last.SourceLength + length };
            return;
        }

        _parts.Add(new(kind, isInCData, _text.Length, textLength, start, length));
    }

    private void AddLanguage()
    {
        if (_textLanguage is null)
        {
            // Every edge of a block ends the passage, so all of it stands in the block of its first character.
            _textLanguage = Language ?? "";
            _blockLanguage = _open.TryPeek(out OpenElement element) ? element.BlockLanguage : null;
        }
        else if (_textLanguage != (Language ?? ""))
            _hasSeveralLanguages = true;
    }

    private void EndPassage()
    {
        if (_text.Length > 0 && _text[^1] == ' ')
        {
            _text.Length--;
            while (_parts[^1].TextStart >= _text.Length)
                _parts.RemoveAt(_parts.Count - 1);
            if (_parts[^1].TextEnd > _text.Length)
                _parts[^1] = _parts[^1] with
                {
                    TextLength = _parts[^1].TextLength - 1,
                    SourceLength = _parts[^1].SourceLength - 1,
                };
        }

        string text = _text.ToString();
        if (text.Any(one => one != EpubPassage.Object && !char.IsWhiteSpace(one)))
        {
            string? language = _hasSeveralLanguages ? _blockLanguage : _textLanguage;
            _passages.Add(new(text, string.IsNullOrEmpty(language) ? null : language, [.. _parts]));
        }

        _text.Clear();
        _parts.Clear();
        _textLanguage = null;
        _hasSeveralLanguages = false;
    }

    private readonly record struct OpenElement(string Name, string? Language, string? BlockLanguage, bool IsBlock);
}
