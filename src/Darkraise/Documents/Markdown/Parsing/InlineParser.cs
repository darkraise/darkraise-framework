// Ported from cmark 0.31.2 (inlines.c) and cmark-gfm 0.29.0.gfm.13 (inlines.c, strikethrough.c), BSD-2-Clause License,
// Copyright (c) 2014 John MacFarlane, Copyright (c) 2017 GitHub, Inc.

using System.Buffers;
using System.Text;

namespace Darkraise.Documents.Markdown.Parsing;

/// <summary>Reads what stands in the lines of a block: emphasis, links, code and the like.</summary>
internal sealed class InlineParser
{
    private const int MaxBackticks = 1000;

    private static readonly SearchValues<char> s_special = SearchValues.Create("\n\\`&_*[]<!");
    private static readonly SearchValues<char> s_gitHubSpecial = SearchValues.Create("\n\\`&_*[]<!~:w");
    private static readonly SearchValues<char> s_smartSpecial = SearchValues.Create("\n\\`&_*[]<!\"'.-");
    private static readonly SearchValues<char> s_allSpecial = SearchValues.Create("\n\\`&_*[]<!~:w\"'.-");

    private readonly MarkdownNode _node;
    private readonly string _text;
    private readonly References _references;
    private readonly bool _isGitHub;
    private readonly bool _isSmart;
    private readonly SearchValues<char> _special;
    private int _at;
    private Delimiter? _lastDelimiter;
    private Bracket? _lastBracket;
    private bool _hasNoLinkOpeners = true;

    // Where the last run of each number of backticks is, once the text was searched to its end.
    private int[]? _backticks;
    private bool _isSearchedForBackticks;

    // What was searched for in vain needs no second search.
    private bool _hasNoCommentEnd;
    private bool _hasNoInstructionEnd;
    private bool _hasNoDeclarationEnd;
    private bool _hasNoDataEnd;

    private InlineParser(MarkdownNode node, string text, References references, MarkdownOptions options)
    {
        _node = node;
        _text = text;
        _references = references;
        _isGitHub = options.UseGitHubExtensions;
        _isSmart = options.UseSmartPunctuation;
        _special = (_isGitHub, _isSmart) switch
        {
            (true, true) => s_allSpecial,
            (true, _) => s_gitHubSpecial,
            (_, true) => s_smartSpecial,
            _ => s_special,
        };
    }

    /// <summary>Adds to a block what its text holds.</summary>
    internal static void Parse(MarkdownNode node, string text, References references, MarkdownOptions options)
    {
        var parser = new InlineParser(node, text.TrimEnd(' ', '\t', '\n', '\v', '\f', '\r'), references, options);
        while (parser._at < parser._text.Length)
            parser.ReadNext();
        parser.MatchDelimiters(0);
        JoinTexts(node);
    }

    private char Peek(int place) => place < _text.Length ? _text[place] : '\0';

    private void ReadNext()
    {
        char c = _text[_at];
        switch (c)
        {
            case '\n':
                ReadLineEnd();
                break;
            case '`':
                ReadCode();
                break;
            case '\\':
                ReadBackslash();
                break;
            case '&':
                string characters = Characters.ReadEntity(_text.AsSpan(_at + 1), out int length);
                _at += 1 + length;
                Add(length == 0 ? "&" : characters);
                break;
            case '<':
                ReadAngleBracket();
                break;
            case '*' or '_':
            case '~' when _isGitHub:
            case '"' or '\'' when _isSmart:
                ReadDelimiters(c);
                break;
            case '-' when _isSmart:
                ReadHyphens();
                break;
            case '.' when _isSmart && Peek(_at + 1) == '.' && Peek(_at + 2) == '.':
                _at += 3;
                Add("\u2026");
                break;
            case '[':
                _at++;
                Open(Add("["), false);
                break;
            case ']':
                ReadClosingBracket();
                break;
            case '!' when Peek(_at + 1) == '[':
                _at += 2;
                Open(Add("!["), true);
                break;
            case ':' or 'w' when _isGitHub && ReadWebAddress():
                break;
            default:
                ReadText();
                break;
        }
    }

    private MarkdownNode Add(string text, MarkdownNodeKind kind = MarkdownNodeKind.Text)
    {
        var node = new MarkdownNode(kind, text);
        _node.Append(node);
        return node;
    }

    private void ReadText()
    {
        int start = _at++;
        int length = _text.AsSpan(_at).IndexOfAny(_special);
        _at = length < 0 ? _text.Length : _at + length;
        ReadOnlySpan<char> text = _text.AsSpan(start, _at - start);
        if (Peek(_at) == '\n')
            text = text.TrimEnd(" \t\v\f\r");
        if (!text.IsEmpty)
            Add(text.ToString());
    }

    private void ReadLineEnd()
    {
        bool isBreak = _at > 1 && _text[_at - 1] == ' ' && _text[_at - 2] == ' ';
        for (_at++; Characters.IsSpaceOrTab(Peek(_at)); _at++) { }
        Add("", isBreak ? MarkdownNodeKind.LineBreak : MarkdownNodeKind.SoftBreak);
    }

    private void ReadBackslash()
    {
        char next = Peek(++_at);
        if (next == '\n')
        {
            _at++;
            Add("", MarkdownNodeKind.LineBreak);
        }
        else if (Characters.IsPunctuation(next))
        {
            _at++;
            Add(next.ToString());
        }
        else
        {
            Add("\\");
        }
    }

    private void ReadCode()
    {
        int start = _at;
        int count = CountRun('`');
        int code = _at;
        int end = FindBackticks(count);
        if (end < 0)
        {
            _at = code;
            Add(_text[start..code]);
            return;
        }

        string text = _text[code..end].Replace('\n', ' ');
        if (text.Length > 1 && text[0] == ' ' && text[^1] == ' ' && text.AsSpan().ContainsAnyExcept(' '))
            text = text[1..^1];
        Add(text, MarkdownNodeKind.Code);
    }

    /// <summary>Goes behind the next run of backticks of a length.</summary>
    /// <returns>Where the run begins; negative when there is none.</returns>
    private int FindBackticks(int count)
    {
        if (count > MaxBackticks || (_isSearchedForBackticks && _backticks![count] <= _at))
            return -1;
        _backticks ??= new int[MaxBackticks + 1];
        while (_text.AsSpan(_at).IndexOf('`') is >= 0 and var next)
        {
            _at += next;
            int start = _at;
            int found = CountRun('`');
            if (found <= MaxBackticks)
                _backticks[found] = start;
            if (found == count)
                return start;
        }

        _isSearchedForBackticks = true;
        return -1;
    }

    private int CountRun(char mark)
    {
        int length = _text.AsSpan(_at).IndexOfAnyExcept(mark);
        length = length < 0 ? _text.Length - _at : length;
        _at += length;
        return length;
    }

    private void ReadHyphens()
    {
        int count = CountRun('-');
        if (count == 1)
        {
            Add("-");
            return;
        }

        // Long dashes, unless the hyphens only come out even with short ones.
        int shorter =
            count % 3 == 0 ? 0
            : count % 2 == 0 ? count / 2
            : count % 3 == 2 ? 1
            : 2;
        Add(new string('\u2014', (count - (shorter * 2)) / 3) + new string('\u2013', shorter));
    }

    private void ReadAngleBracket()
    {
        ReadOnlySpan<char> rest = _text.AsSpan(_at + 1);
        int length = Scanner.BracketedAddress(rest);
        bool isMail = length == 0 && (length = Scanner.BracketedMail(rest)) > 0;
        if (length > 0)
        {
            string address = rest[..(length - 1)].ToString();
            _at += length + 1;
            _node.Append(CreateLink((isMail ? "mailto:" : "") + Characters.Unescape(address), Characters.Unescape(address)));
            return;
        }

        length = MeasureHtml(rest);
        Add(_text.Substring(_at, length + 1), length == 0 ? MarkdownNodeKind.Text : MarkdownNodeKind.Html);
        _at += length + 1;
    }

    internal static MarkdownNode CreateLink(string target, string text)
    {
        var link = new MarkdownNode(MarkdownNodeKind.Link) { Target = target };
        link.Append(new MarkdownNode(MarkdownNodeKind.Text, text));
        return link;
    }

    private int MeasureHtml(ReadOnlySpan<char> text)
    {
        if (text.StartsWith("?"))
            return MeasureTo("?>", 1, text, ref _hasNoInstructionEnd);
        if (!text.StartsWith("!"))
            return Scanner.HtmlTag(text);
        if (text.StartsWith("!-->"))
            return 4;
        if (text.StartsWith("!--->"))
            return 5;
        if (text.StartsWith("!--"))
            return MeasureTo("-->", 3, text, ref _hasNoCommentEnd);
        if (text.StartsWith("![CDATA[", StringComparison.OrdinalIgnoreCase))
            return MeasureTo("]]>", 8, text, ref _hasNoDataEnd);
        return text.Length > 1 && char.IsAsciiLetter(text[1]) ? MeasureTo(">", 2, text, ref _hasNoDeclarationEnd) : 0;
    }

    private static int MeasureTo(string end, int from, ReadOnlySpan<char> text, ref bool hasNoEnd)
    {
        if (hasNoEnd)
            return 0;
        int length = text[from..].IndexOf(end, StringComparison.Ordinal);
        hasNoEnd = length < 0;
        return length < 0 ? 0 : from + length + end.Length;
    }

    private bool ReadWebAddress()
    {
        if (_lastBracket is not null)
            return false;
        int start = WebAddress.FindStart(_text, _at);
        int end = start < 0 ? 0 : WebAddress.FindEnd(_text, _at);
        if (end == 0)
            return false;

        // The letters before the colon are read already.
        for (int left = _at - start; left > 0; )
        {
            MarkdownNode before = _node.LastChild!;
            int cut = Math.Min(left, before.Text.Length);
            before.Text = before.Text[..^cut];
            left -= cut;
            if (before.Text.Length == 0)
                before.Remove();
        }

        string address = _text[start..end];
        _node.Append(CreateLink(_text[_at] == ':' ? address : "http://" + address, address));
        _at = end;
        return true;
    }

    private void ReadDelimiters(char mark)
    {
        int start = _at;
        int count = 1;
        if (mark is '"' or '\'')
            _at++;
        else
            count = CountRun(mark);
        (int before, int after) = (start, _at);
        if (_isGitHub && mark != '~')
        {
            // What strikes text stands between other marks and the text they belong to.
            while (before > 0 && _text[before - 1] == '~')
                before--;
            while (Peek(after) == '~')
                after++;
        }

        Rune? previous = Characters.Before(_text, before);
        Rune? next = Characters.At(_text, after);
        bool isAfterPunctuation = Characters.IsPunctuationOrSymbol(previous);
        bool isBeforePunctuation = Characters.IsPunctuationOrSymbol(next);
        bool isLeft = !Characters.IsSpace(next) && (!isBeforePunctuation || Characters.IsSpace(previous) || isAfterPunctuation);
        bool isRight = !Characters.IsSpace(previous) && (!isAfterPunctuation || Characters.IsSpace(next) || isBeforePunctuation);
        (bool canOpen, bool canClose) = mark switch
        {
            '_' => (isLeft && (!isRight || isAfterPunctuation), isRight && (!isLeft || isBeforePunctuation)),
            '"' or '\'' => (
                isLeft && (!isRight || previous is { Value: '(' or '[' }) && previous is not { Value: ']' or ')' },
                isRight
            ),
            _ => (isLeft, isRight),
        };
        MarkdownNode node = Add(
            mark switch
            {
                '\'' => "\u2019",
                '"' => canClose ? "\u201d" : "\u201c",
                _ => _text[start.._at],
            }
        );
        if ((!canOpen && !canClose) || (mark == '~' && count > 2))
            return;
        // Quotes match whatever stands around them, as marks do whose number three divides.
        int length = mark is '"' or '\'' ? 3 : count;
        var delimiter = new Delimiter(mark, node, length, _at, canOpen, canClose) { Previous = _lastDelimiter };
        if (_lastDelimiter is not null)
            _lastDelimiter.Next = delimiter;
        _lastDelimiter = delimiter;
    }

    private void Remove(Delimiter delimiter)
    {
        if (delimiter.Next is null)
            _lastDelimiter = delimiter.Previous;
        else
            delimiter.Next.Previous = delimiter.Previous;
        if (delimiter.Previous is not null)
            delimiter.Previous.Next = delimiter.Next;
        if (delimiter.Left == 0)
            delimiter.Node.Remove();
        else if (delimiter.Left < delimiter.Length)
            delimiter.Node.Text = new string(delimiter.Mark, delimiter.Left);
    }

    private void RemoveBetween(Delimiter opener, Delimiter closer)
    {
        while (closer.Previous != opener)
            Remove(closer.Previous!);
    }

    /// <summary>Makes emphasis of the marks that stand after a place.</summary>
    private void MatchDelimiters(int from)
    {
        Delimiter? closer = null;
        for (Delimiter? one = _lastDelimiter; one is not null && one.Position >= from; one = one.Previous)
            closer = one;
        // Before these no opener is left for a closer of a kind.
        Span<int> bottoms = stackalloc int[Delimiter.Kinds];
        bottoms.Fill(from);
        while (closer is not null)
        {
            if (!closer.CanClose)
            {
                closer = closer.Next;
                continue;
            }

            ref int bottom = ref bottoms[closer.Kind];
            Delimiter? opener = closer.Previous;
            while (opener is not null && opener.Position >= bottom && !opener.Matches(closer))
                opener = opener.Previous;
            if (opener is null || opener.Position < bottom)
            {
                Delimiter old = closer;
                closer = closer.Next;
                bottom = old.Position;
                if (old.Mark is '"' or '\'')
                    old.Node.Text = old.Mark == '"' ? "\u201d" : "\u2019";
                if (!old.CanOpen)
                    Remove(old);
            }
            else if (closer.Mark is '"' or '\'')
            {
                (opener.Node.Text, closer.Node.Text) = closer.Mark == '"' ? ("\u201c", "\u201d") : ("\u2018", "\u2019");
                Delimiter old = closer;
                closer = closer.Next;
                Remove(opener);
                Remove(old);
            }
            else
            {
                closer = closer.Mark == '~' ? Strike(opener, closer) : Emphasise(opener, closer);
            }
        }

        while (_lastDelimiter is { } last && last.Position >= from)
            Remove(last);
    }

    private Delimiter? Strike(Delimiter opener, Delimiter closer)
    {
        RemoveBetween(opener, closer);
        if (opener.Length == closer.Length)
        {
            Enclose(new MarkdownNode(MarkdownNodeKind.Strikethrough), opener, closer);
            opener.Left = closer.Left = 0;
        }

        Delimiter? next = closer.Next;
        Remove(opener);
        Remove(closer);
        return next;
    }

    /// <returns>The closer that is next: the same one while it has marks left.</returns>
    private Delimiter? Emphasise(Delimiter opener, Delimiter closer)
    {
        int used = opener.Left >= 2 && closer.Left >= 2 ? 2 : 1;
        RemoveBetween(opener, closer);
        Enclose(new MarkdownNode(used == 2 ? MarkdownNodeKind.Strong : MarkdownNodeKind.Emphasis), opener, closer);
        opener.Left -= used;
        closer.Left -= used;
        if (opener.Left == 0)
            Remove(opener);
        if (closer.Left > 0)
            return closer;
        Delimiter? next = closer.Next;
        Remove(closer);
        return next;
    }

    private static void Enclose(MarkdownNode node, Delimiter opener, Delimiter closer)
    {
        while (opener.Node.Next is { } child && child != closer.Node)
        {
            child.Remove();
            node.Append(child);
        }

        opener.Node.InsertAfter(node);
    }

    private void Open(MarkdownNode node, bool isImage)
    {
        if (_lastBracket is not null)
            _lastBracket.HasBracketAfter = true;
        _lastBracket = new Bracket(node, isImage, _at, _lastBracket);
        if (!isImage)
            _hasNoLinkOpeners = false;
    }

    private void ReadClosingBracket()
    {
        int after = ++_at;
        if (_lastBracket is not { } opener)
        {
            Add("]");
            return;
        }

        _lastBracket = opener.Previous;
        // A link holds no other one.
        if (!opener.IsImage && _hasNoLinkOpeners)
        {
            Add("]");
            return;
        }

        if ((ReadTargetInBrackets() ?? FindReference(opener, after)) is not { } found)
        {
            _at = after;
            Add("]");
            return;
        }

        var link = new MarkdownNode(opener.IsImage ? MarkdownNodeKind.Image : MarkdownNodeKind.Link)
        {
            Target = found.Target,
            Title = found.Title,
        };
        while (opener.Node.Next is { } child)
        {
            child.Remove();
            link.Append(child);
        }

        opener.Node.InsertBefore(link);
        opener.Node.Remove();
        MatchDelimiters(opener.Position);
        if (!opener.IsImage)
            _hasNoLinkOpeners = true;
    }

    private (string Target, string? Title)? ReadTargetInBrackets()
    {
        if (Peek(_at) != '(')
            return null;
        int at = _at + 1 + Scanner.Spaces(_text.AsSpan(_at + 1));
        if (!References.ReadTarget(_text, ref at, out ReadOnlySpan<char> target))
            return null;
        int spaces = Scanner.Spaces(_text.AsSpan(at));
        at += spaces;
        int length = spaces == 0 ? 0 : Scanner.LinkTitle(_text.AsSpan(at));
        ReadOnlySpan<char> title = _text.AsSpan(at, length);
        at += length;
        at += Scanner.Spaces(_text.AsSpan(at));
        if (Peek(at) != ')')
            return null;
        _at = at + 1;
        return (References.CleanTarget(target), References.CleanTitle(title));
    }

    private (string Target, string? Title)? FindReference(Bracket opener, int after)
    {
        bool hasLabel = References.ReadLabel(_text, ref _at, out ReadOnlySpan<char> label);
        if (hasLabel && !label.IsEmpty)
            return _references.Find(label);
        return opener.HasBracketAfter ? null : _references.Find(_text.AsSpan(opener.Position, after - 1 - opener.Position));
    }

    private static void JoinTexts(MarkdownNode root)
    {
        for (MarkdownNode? node = root.FirstChild; node is not null; node = node.NextWithin(root))
        {
            if (node.Kind is not MarkdownNodeKind.Text || node.Next is not { Kind: MarkdownNodeKind.Text })
                continue;
            var text = new StringBuilder(node.Text);
            while (node.Next is { Kind: MarkdownNodeKind.Text } next)
            {
                text.Append(next.Text);
                next.Remove();
            }

            node.Text = text.ToString();
        }
    }

    private sealed class Bracket(MarkdownNode node, bool isImage, int position, Bracket? previous)
    {
        internal MarkdownNode Node => node;

        internal bool IsImage => isImage;

        /// <summary>Where its text begins.</summary>
        internal int Position => position;

        internal Bracket? Previous => previous;

        internal bool HasBracketAfter { get; set; }
    }

    /// <summary>A run of marks that may open or close emphasis.</summary>
    private sealed class Delimiter(char mark, MarkdownNode node, int length, int position, bool canOpen, bool canClose)
    {
        internal const int Kinds = 20;

        internal char Mark => mark;

        internal MarkdownNode Node => node;

        internal int Length { get; } = length;

        /// <summary>Where the run ends.</summary>
        internal int Position => position;

        internal bool CanOpen => canOpen;

        internal bool CanClose => canClose;

        /// <summary>How many of its marks are not used.</summary>
        internal int Left { get; set; } = length;

        internal Delimiter? Previous { get; set; }

        internal Delimiter? Next { get; set; }

        /// <summary>Closers of one kind match the same openers.</summary>
        internal int Kind =>
            mark switch
            {
                '"' => 0,
                '\'' => 1,
                '_' => 2,
                '*' => 8,
                _ => 14,
            } + (mark is '"' or '\'' ? 0 : (canOpen ? 3 : 0) + (Length % 3));

        internal bool Matches(Delimiter closer) =>
            canOpen
            && mark == closer.Mark
            && ((!closer.CanOpen && !canClose) || closer.Length % 3 == 0 || (Length + closer.Length) % 3 != 0);
    }
}
