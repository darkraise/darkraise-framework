using System.Collections.Frozen;
using System.Text;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>
/// What one script writes into the document, or all of them into one that was opened for it. It is read a character at a time only to tell whether every element that was begun
/// has ended, which is when the script can find what it wrote; the parser reads it then.
/// </summary>
internal sealed class WrittenMarkup(HtmlElement? script)
{
    // Markup nested deeper waits for the script's end.
    private const int MaxDepth = 256;
    private const int MaxNameLength = 64;

    // A character reference may go on in the next text.
    private const int MaxReferenceLength = 34;

    private static readonly FrozenSet<string> Voids = FrozenSet.ToFrozenSet(
        ["area", "base", "br", "col", "embed", "frame", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"],
        StringComparer.OrdinalIgnoreCase
    );

    private static readonly FrozenSet<string> Texts = FrozenSet.ToFrozenSet(
        ["iframe", "noembed", "noframes", "script", "style", "textarea", "title", "xmp"],
        StringComparer.OrdinalIgnoreCase
    );

    private enum Place
    {
        Text,
        TagStart,
        Name,
        Attributes,
        Quoted,
        Declaration,
        Comment,
        RawText,
    }

    private readonly List<string> _open = [];
    private readonly StringBuilder _name = new();
    private Place _place;
    private bool _isEnd;
    private char _quote;
    private char _last;
    private int _dashes;
    private int _match;
    private bool _isTooDeep;

    // How many of the open elements are an svg or a math.
    private int _foreign;

    public HtmlElement? Script => script;

    /// <summary>What was written and is not in the document yet.</summary>
    public StringBuilder Text { get; } = new();

    /// <summary>The last node that was put in, and the last that went to the body because the head has no place for it.</summary>
    public HtmlNode? Last { get; set; }

    public HtmlNode? LastInBody { get; set; }

    /// <summary>The scripts among what was put in, which have not run.</summary>
    public List<HtmlElement> Scripts { get; } = [];

    public bool IsWhole => _place == Place.Text && _open.Count == 0 && !_isTooDeep && !EndsInReference();

    public void Add(string text)
    {
        Text.Append(text);
        for (int i = 0; i < text.Length && !_isTooDeep; i++)
        {
            Heap.Pace(i);
            Read(text[i]);
        }
    }

    public string Take()
    {
        string text = Text.ToString();
        Text.Clear();
        return text;
    }

    private bool EndsInReference()
    {
        for (int i = Text.Length - 1; i >= Math.Max(0, Text.Length - MaxReferenceLength); i--)
        {
            if (Text[i] == '&')
                return true;
            if (!char.IsAsciiLetterOrDigit(Text[i]) && Text[i] != '#')
                return false;
        }
        return false;
    }

    private void Read(char c)
    {
        switch (_place)
        {
            case Place.Text when c == '<':
                _place = Place.TagStart;
                _isEnd = false;
                break;
            case Place.TagStart when c == '/' && !_isEnd:
                _isEnd = true;
                break;
            case Place.TagStart when char.IsAsciiLetter(c):
                _name.Clear().Append(c);
                _place = Place.Name;
                break;
            case Place.TagStart when c == '!' && !_isEnd:
                (_place, _match) = (Place.Declaration, 0);
                break;
            case Place.TagStart:
                _place =
                    c == '<' ? Place.TagStart
                    : c == '>' ? Place.Text
                    : _isEnd || c == '?' ? Place.Declaration
                    : Place.Text;
                (_isEnd, _match) = (false, 2);
                break;
            case Place.Name when !(char.IsWhiteSpace(c) || c is '/' or '>'):
                if (_name.Length < MaxNameLength)
                    _name.Append(c);
                break;
            case Place.Name or Place.Attributes when c == '>':
                EndTag();
                break;
            case Place.Name:
                (_place, _last) = (Place.Attributes, c);
                break;
            case Place.Attributes when c is '"' or '\'' && _last == '=':
                (_place, _quote) = (Place.Quoted, c);
                break;
            case Place.Attributes:
                if (!char.IsWhiteSpace(c))
                    _last = c;
                break;
            case Place.Quoted when c == _quote:
                (_place, _last) = (Place.Attributes, c);
                break;
            case Place.Declaration:
                ReadDeclaration(c);
                break;
            case Place.Comment:
                if (c == '>' && _dashes >= 2)
                    _place = Place.Text;
                _dashes = c == '-' ? _dashes + 1 : 0;
                break;
            case Place.RawText:
                ReadRawText(c);
                break;
        }
    }

    private void ReadDeclaration(char c)
    {
        if (c == '>')
            _place = Place.Text;
        else if (_match < 2 && c == '-')
        {
            // "<!-->" and "<!--->" are whole comments.
            if (++_match == 2)
                (_place, _dashes) = (Place.Comment, 2);
        }
        else
            _match = 2;
    }

    // Up to the end tag of the element that holds the text.
    private void ReadRawText(char c)
    {
        string name = _open[^1];
        int length = name.Length + 2;
        if (_match == length)
        {
            if (c == '>' || c == '/' || char.IsWhiteSpace(c))
            {
                _isEnd = true;
                _name.Clear().Append(name);
                (_place, _last) = (Place.Attributes, c);
                if (c == '>')
                    EndTag();
                return;
            }
            _match = 0;
        }
        char wanted =
            _match == 0 ? '<'
            : _match == 1 ? '/'
            : name[_match - 2];
        _match =
            char.ToLowerInvariant(c) == wanted ? _match + 1
            : c == '<' ? 1
            : 0;
    }

    private void EndTag()
    {
        _place = Place.Text;
        string name = _name.ToString().ToLowerInvariant();
        Heap.Step(1 + (_isEnd ? _open.Count / 16 : 0));
        if (_isEnd)
        {
            int at = _open.LastIndexOf(name);
            if (at < 0)
                return;
            for (int i = at; i < _open.Count; i++)
                _foreign -= IsForeign(_open[i]) ? 1 : 0;
            _open.RemoveRange(at, _open.Count - at);
            return;
        }
        bool isForeign = _foreign > 0 || IsForeign(name);
        if (Voids.Contains(name) || isForeign && _last == '/')
            return;
        if (_open.Count == MaxDepth)
        {
            _isTooDeep = true;
            return;
        }
        _open.Add(name);
        _foreign += IsForeign(name) ? 1 : 0;
        if (!isForeign && Texts.Contains(name))
            (_place, _match) = (Place.RawText, 0);
    }

    private static bool IsForeign(string name) => name is "svg" or "math";
}
