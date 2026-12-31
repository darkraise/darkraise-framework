using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Css;
using Darkraise.Css.Syntax;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The rules of style sheets.</summary>
/// <param name="context">Where the findings go.</param>
/// <param name="path">The file the style sheet is in.</param>
/// <param name="book">The book.</param>
/// <param name="item">The file in the manifest.</param>
/// <param name="at">The element that holds the sheet; null for a file of its own.</param>
/// <param name="baseUrl">What its links are relative to.</param>
internal sealed partial class StyleRules(
    ValidationContext context,
    string path,
    Publication book,
    ManifestItem? item,
    XElement? at,
    string? baseUrl
)
{
    private const int MaxDepth = 32;

    private CssTokenStream _stream = null!;
    private bool _isBroken;
    private int _depth;

    internal void CheckFile(byte[] bytes)
    {
        if (bytes is [0xFE, 0xFF, ..] or [0xFF, 0xFE, ..])
        {
            context.Warn("CSS-003", path, null, "The style sheet is written in UTF-16; UTF-8 is better.");
            CheckSheet((bytes[0] == 0xFE ? Encoding.BigEndianUnicode : Encoding.Unicode).GetString(bytes, 2, bytes.Length - 2));
            return;
        }

        string text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        if (
            CharsetPattern().Match(text) is { Success: true } charset
            && !charset.Groups[1].Value.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
        )
        {
            context.Error("CSS-004", path, null, $"The style sheet is written in {charset.Groups[1].Value} and not in UTF-8.");
            return;
        }

        CheckSheet(text);
    }

    internal void CheckSheet(string text)
    {
        _stream = CssTokenizer.Tokenize(CssTokenizer.Preprocess(text), context.CancellationToken);
        CheckRules(0, _stream.Tokens.Count);
    }

    /// <summary>Checks the value of a <c>style</c> attribute.</summary>
    internal void CheckDeclarations(string text)
    {
        _stream = CssTokenizer.Tokenize(CssTokenizer.Preprocess(text), context.CancellationToken);
        CheckBlock(0, _stream.Tokens.Count);
    }

    private CssToken this[int index] => _stream.Tokens[index];

    private int Skip(int index, int end)
    {
        while (index < end && this[index].Kind is CssTokenKind.Whitespace or CssTokenKind.Cdo or CssTokenKind.Cdc)
            index++;
        return index;
    }

    private void CheckRules(int index, int end)
    {
        if (_depth == MaxDepth)
        {
            Broken(index, "too many blocks in each other");
            return;
        }

        _depth++;
        CheckRuleList(index, end);
        _depth--;
    }

    private void CheckRuleList(int index, int end)
    {
        while ((index = Skip(index, end)) < end)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            int start = index;
            while (
                index < end
                && this[index].Kind is not (CssTokenKind.OpenBrace or CssTokenKind.CloseBrace or CssTokenKind.Semicolon)
            )
                index = IsOpening(index) ? Math.Min(_stream.EndOf(index), end) : index + 1;
            bool isAt = this[start].Kind == CssTokenKind.AtKeyword;
            if (index >= end || this[index].Kind != CssTokenKind.OpenBrace)
            {
                if (isAt && (index >= end || this[index].Kind == CssTokenKind.Semicolon))
                    CheckStatement(start, index);
                else
                    Broken(index >= end ? start : index, "a rule without a block");
                index++;
                continue;
            }

            int close = _stream.EndOf(index);
            if (close > end || !IsClosed(index, close))
            {
                Broken(start, "a block that is not closed");
                close = end + 1;
            }

            string name = isAt ? this[start].Value.ToLowerInvariant() : "";
            if (name is "media" or "supports" or "layer" or "container" or "document" or "-moz-document" or "scope")
            {
                CheckRules(index + 1, close - 1);
            }
            else if (!name.EndsWith("keyframes", StringComparison.Ordinal) && name is not ("page" or "font-feature-values"))
            {
                if (!isAt)
                    CheckSelector(start, index);
                CheckBlock(index + 1, close - 1, isFont: name == "font-face", start);
            }

            index = close;
        }
    }

    // An unclosed block ends with the text, and so do those around it.
    private bool IsClosed(int index, int close)
    {
        if (close - 1 == index || this[close - 1].Kind != CssTokenKind.CloseBrace)
            return false;
        if (close < _stream.Tokens.Count)
            return true;
        for (int i = index + 1; i < close - 1; i++)
        {
            if ((IsOpening(i) || this[i].Kind == CssTokenKind.OpenBrace) && _stream.EndOf(i) == close)
                return false;
        }

        return true;
    }

    private bool IsOpening(int index) =>
        this[index].Kind is CssTokenKind.Function or CssTokenKind.OpenParenthesis or CssTokenKind.OpenBracket;

    private void CheckStatement(int start, int end)
    {
        if (!this[start].Value.Equals("import", StringComparison.OrdinalIgnoreCase))
            return;
        for (int i = start + 1; i < end; i++)
        {
            if (this[i].Kind is CssTokenKind.String or CssTokenKind.Url)
            {
                AddLink(LinkKind.StyleSheet, i, this[i].Value);
                return;
            }
        }
    }

    private void CheckSelector(int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            if (
                this[i].Kind == CssTokenKind.Delim
                && this[i].Value == "."
                && i + 1 < end
                && this[i + 1].Kind == CssTokenKind.Ident
            )
                item?.StyledClasses.Add(this[i + 1].Value);
        }
    }

    private void CheckBlock(int index, int end, bool isFont = false, int rule = 0)
    {
        bool isEmpty = true;
        while (true)
        {
            while (index < end && this[index].Kind is CssTokenKind.Whitespace or CssTokenKind.Semicolon)
                index++;
            if (index >= end)
                break;
            isEmpty = false;
            int start = index;
            bool hasBlock = false;
            while (index < end && this[index].Kind != CssTokenKind.Semicolon)
            {
                if (this[index].Kind == CssTokenKind.OpenBrace)
                {
                    hasBlock = true;
                    index = Math.Min(_stream.EndOf(index), end);
                    if (
                        this[start].Kind != CssTokenKind.Ident
                        || Skip(start + 1, end) is var next && this[next].Kind != CssTokenKind.Colon
                    )
                        break;
                    continue;
                }

                index = IsOpening(index) ? Math.Min(_stream.EndOf(index), end) : index + 1;
            }

            if (hasBlock && this[start].Kind != CssTokenKind.Ident)
            {
                CheckRules(start, index);
                continue;
            }

            int colon = Skip(start + 1, end);
            if (this[start].Kind != CssTokenKind.Ident || colon >= index || this[colon].Kind != CssTokenKind.Colon)
            {
                if (this[start].Kind != CssTokenKind.Delim || this[start].Value != "*")
                    Broken(start, "a declaration without a name or a colon");
                continue;
            }

            if (Skip(colon + 1, index) >= index && !this[start].Value.StartsWith("--", StringComparison.Ordinal))
                Broken(start, "a declaration without a value");
            CheckDeclaration(this[start].Value.ToLowerInvariant(), start, colon + 1, index, isFont);
        }

        if (isFont && isEmpty)
            Add(EpubSeverity.Warning, "CSS-019", rule, "The @font-face rule is empty.");
    }

    private void CheckDeclaration(string name, int start, int index, int end, bool isFont)
    {
        if (name is "direction" or "unicode-bidi")
            Add(EpubSeverity.Error, "CSS-001", start, $"The property \"{name}\" may not be in a style sheet of a book.");
        if (name.StartsWith("-epub-", StringComparison.Ordinal))
            Add(EpubSeverity.Usage, "OBS-001", start, $"the CSS prefixed property \"{name}\" is outdated");
        for (int i = index; i < end; i++)
        {
            string? url =
                this[i].Kind == CssTokenKind.Url ? this[i].Value
                : this[i].Kind == CssTokenKind.Function
                && this[i].Value.Equals("url", StringComparison.OrdinalIgnoreCase)
                && Skip(i + 1, end) is var next
                && next < end
                && this[next].Kind == CssTokenKind.String
                    ? this[next].Value
                : null;
            if (this[i].Kind is CssTokenKind.BadUrl or CssTokenKind.BadString)
                Broken(i, "a text or URL that is not closed");
            if (url is null)
                continue;
            if (url.Trim().Length == 0)
                Add(EpubSeverity.Error, "CSS-002", i, "The URL is empty.");
            else
                AddLink(isFont ? LinkKind.Font : LinkKind.Other, i, url);
        }
    }

    private void AddLink(LinkKind kind, int index, string text)
    {
        if (text.TrimStart().StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            item?.Features.Add("remote-resources");
        if (BookUrl.Check(context, path, at, text, baseUrl) is not { } url)
            return;
        CssSourcePosition place = _stream.PositionOf(index);
        if (kind == LinkKind.StyleSheet && url.Kind == UrlKind.Local)
            book.Sheets.Add((path, url.Path));
        book.Links.Add(new Link(kind, path, at, url) { Place = at is null ? (place.Line, place.Column) : default });
    }

    // One error is enough: what follows it may be read wrongly.
    private void Broken(int index, string what)
    {
        if (_isBroken)
            return;
        _isBroken = true;
        Add(EpubSeverity.Error, "CSS-008", index, $"The style sheet has an error: {what}.");
    }

    private void Add(EpubSeverity severity, string id, int index, string message)
    {
        CssSourcePosition place = _stream.PositionOf(Math.Max(index, 0));
        (int line, int column) = (place.Line, place.Column);
        if (at is IXmlLineInfo holder && holder.HasLineInfo())
            (line, column) = (holder.LineNumber + line - 1, line == 1 ? holder.LinePosition : column);
        context.Add(new EpubFinding(id, severity, message, path, line, column));
    }

    [GeneratedRegex("""^@charset\s+"([^"]*)";""", RegexOptions.IgnoreCase)]
    private static partial Regex CharsetPattern();
}
