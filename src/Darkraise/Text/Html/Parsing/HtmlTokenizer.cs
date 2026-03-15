using System.Text;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Text.Html.Parsing;

/// <summary>
/// A WHATWG HTML5-compliant tokenizer that converts a raw HTML string into a flat sequence of
/// <see cref="HtmlToken"/> objects.
/// </summary>
/// <remarks>
/// <para>
/// The tokenizer is a single-pass, character-by-character state machine whose named states mirror
/// the WHATWG HTML Living Standard tokenization section
/// (https://html.spec.whatwg.org/multipage/parsing.html#tokenization).
/// </para>
/// <para>
/// Malformed HTML is handled gracefully: the tokenizer never throws. When a construct cannot be
/// parsed, it either emits a best-effort token or silently discards the problematic characters
/// and continues in an appropriate recovery state.
/// </para>
/// <para>
/// Entity decoding (named and numeric character references) is performed inline during
/// tokenization and is controlled by <see cref="HtmlParserOptions.DecodeEntities"/>. Line and
/// column positions (1-based) are tracked and stamped on every emitted token.
/// </para>
/// </remarks>
internal sealed class HtmlTokenizer
{
    // -------------------------------------------------------------------------
    // Tokenizer state enumeration (mirrors WHATWG HTML §13.2.5)
    // -------------------------------------------------------------------------

    private enum TokenizerState
    {
        Data,
        TagOpen,
        TagName,
        EndTagOpen,
        SelfClosingStartTag,
        BeforeAttributeName,
        AttributeName,
        AfterAttributeName,
        BeforeAttributeValue,
        AttributeValueDoubleQuoted,
        AttributeValueSingleQuoted,
        AttributeValueUnquoted,
        AfterAttributeValueQuoted,
        MarkupDeclarationOpen,
        CommentStart,
        CommentStartDash,
        Comment,
        CommentEndDash,
        CommentEnd,
        Doctype,
        BeforeDocTypeName,
        DocTypeName,
        AfterDocTypeName,
        BogusComment,
        CDATASection,
        CDATASectionBracket,
        CDATASectionEnd,
        ScriptData,
        ScriptDataEndTagOpen,
        ScriptDataEndTagName,
        RawText,
        RawTextEndTagOpen,
        RawTextEndTagName,
    }

    // -------------------------------------------------------------------------
    // Raw-text element sets
    // -------------------------------------------------------------------------

    /// <summary>
    /// Elements whose content is consumed verbatim (raw-text mode) — ends only when a matching
    /// end tag is encountered. Excludes <c>script</c>, which uses dedicated script-data states.
    /// </summary>
    private static readonly HashSet<string> RawTextElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "style",
        "textarea",
        "title",
        "xmp",
    };

    // -------------------------------------------------------------------------
    // Core fields
    // -------------------------------------------------------------------------

    private readonly string _source;
    private readonly HtmlParserOptions _options;

    // Current read position in _source.
    private int _position;

    // 1-based source-location tracking.
    private int _line;
    private int _column;

    // Source location captured at the start of the token currently being assembled.
    private int _tokenLine;
    private int _tokenColumn;

    // Active tokenizer state.
    private TokenizerState _state;

    // General-purpose character accumulation buffer (comments, CDATA, DOCTYPE name, bogus comment).
    private readonly StringBuilder _buffer = new();

    // Accumulates verbatim content inside script / raw-text regions.
    private readonly StringBuilder _rawBuffer = new();

    // ---- Current tag being assembled ----
    private bool _isEndTag;
    private bool _isSelfClosing;

    // Tag name built up character by character (lower-cased).
    private readonly StringBuilder _tagNameBuffer = new();

    // ---- Current attribute being assembled ----
    private readonly StringBuilder _attrNameBuffer = new();
    private readonly StringBuilder _attrValueBuffer = new();

    // Completed attribute list for the tag under construction (first-wins duplicate rule).
    private readonly List<(string Name, string Value)> _attributes = [];

    // ---- DOCTYPE fields ----
    private string? _doctypeName;
    private string? _doctypePublicId;
    private string? _doctypeSystemId;
    private bool _doctypeForceQuirks;
    private bool _doctypePublicIdPresent;
    private bool _doctypeSystemIdPresent;

    // ---- Raw-text / script region tracking ----
    // Lower-case name of the element that will terminate the current raw-content region.
    private string _rawEndTagName = string.Empty;

    // A token that must be returned on the next ConsumeNextToken call, deferred so that a
    // raw-content TextToken can be emitted before the end tag that closes the region.
    private HtmlToken? _deferred;

    // -------------------------------------------------------------------------
    // Construction
    // -------------------------------------------------------------------------

    /// <summary>
    /// Initializes the tokenizer.
    /// </summary>
    /// <param name="source">The HTML source string to tokenize.</param>
    /// <param name="options">
    /// Parser configuration. When <see langword="null"/>, default options are used.
    /// </param>
    internal HtmlTokenizer(string source, HtmlParserOptions? options = null)
    {
        _source = source;
        _options = options ?? new HtmlParserOptions();
        _state = TokenizerState.Data;
        _line = 1;
        _column = 1;
        _tokenLine = 1;
        _tokenColumn = 1;
    }

    // -------------------------------------------------------------------------
    // Public interface
    // -------------------------------------------------------------------------

    /// <summary>
    /// Enumerates all tokens produced from the source string in order, ending with an
    /// <see cref="EndOfFileToken"/> sentinel.
    /// </summary>
    internal IEnumerable<HtmlToken> Tokenize()
    {
        // Consecutive text fragments are coalesced into a single TextToken before yielding.
        var textAccumulator = new StringBuilder();
        int textLine = _line;
        int textColumn = _column;

        while (true)
        {
            HtmlToken? token = ConsumeNextToken();

            if (token is null)
            {
                // Signal from ConsumeNextToken that EOF was reached.
                if (textAccumulator.Length > 0)
                {
                    yield return MakeTextToken(textAccumulator.ToString(), textLine, textColumn);
                    textAccumulator.Clear();
                }

                yield return new EndOfFileToken { Line = _line, Column = _column };
                yield break;
            }

            if (token is TextToken textToken)
            {
                // Coalesce with any pending text.
                if (textAccumulator.Length == 0)
                {
                    textLine = textToken.Line;
                    textColumn = textToken.Column;
                }

                textAccumulator.Append(textToken.Text);
                continue;
            }

            // Non-text token: flush any accumulated text first.
            if (textAccumulator.Length > 0)
            {
                yield return MakeTextToken(textAccumulator.ToString(), textLine, textColumn);
                textAccumulator.Clear();
            }

            yield return token;
        }
    }

    // -------------------------------------------------------------------------
    // State machine driver
    // -------------------------------------------------------------------------

    /// <summary>
    /// Advances the state machine until exactly one token is ready to emit. Returns
    /// <see langword="null"/> to signal end-of-file to <see cref="Tokenize"/>.
    /// </summary>
    private HtmlToken? ConsumeNextToken()
    {
        // Return any deferred token (e.g. an end tag queued after a raw-text TextToken).
        if (_deferred is not null)
        {
            var queued = _deferred;
            _deferred = null;
            ApplyPostEmitSwitch(queued);
            return queued;
        }

        while (true)
        {
            if (_position >= _source.Length)
            {
                return FlushAtEof();
            }

            char c = _source[_position];

            HtmlToken? emitted = _state switch
            {
                TokenizerState.Data => HandleData(c),
                TokenizerState.TagOpen => HandleTagOpen(c),
                TokenizerState.TagName => HandleTagName(c),
                TokenizerState.EndTagOpen => HandleEndTagOpen(c),
                TokenizerState.SelfClosingStartTag => HandleSelfClosingStartTag(c),
                TokenizerState.BeforeAttributeName => HandleBeforeAttributeName(c),
                TokenizerState.AttributeName => HandleAttributeName(c),
                TokenizerState.AfterAttributeName => HandleAfterAttributeName(c),
                TokenizerState.BeforeAttributeValue => HandleBeforeAttributeValue(c),
                TokenizerState.AttributeValueDoubleQuoted => HandleAttrValueDoubleQuoted(c),
                TokenizerState.AttributeValueSingleQuoted => HandleAttrValueSingleQuoted(c),
                TokenizerState.AttributeValueUnquoted => HandleAttrValueUnquoted(c),
                TokenizerState.AfterAttributeValueQuoted => HandleAfterAttrValueQuoted(c),
                TokenizerState.MarkupDeclarationOpen => HandleMarkupDeclarationOpen(),
                TokenizerState.CommentStart => HandleCommentStart(c),
                TokenizerState.CommentStartDash => HandleCommentStartDash(c),
                TokenizerState.Comment => HandleComment(c),
                TokenizerState.CommentEndDash => HandleCommentEndDash(c),
                TokenizerState.CommentEnd => HandleCommentEnd(c),
                TokenizerState.Doctype => HandleDoctype(c),
                TokenizerState.BeforeDocTypeName => HandleBeforeDocTypeName(c),
                TokenizerState.DocTypeName => HandleDocTypeName(c),
                TokenizerState.AfterDocTypeName => HandleAfterDocTypeName(c),
                TokenizerState.BogusComment => HandleBogusComment(c),
                TokenizerState.CDATASection => HandleCDATASection(c),
                TokenizerState.CDATASectionBracket => HandleCDATASectionBracket(c),
                TokenizerState.CDATASectionEnd => HandleCDATASectionEnd(c),
                TokenizerState.ScriptData => HandleScriptData(c),
                TokenizerState.ScriptDataEndTagOpen => HandleScriptDataEndTagOpen(c),
                TokenizerState.ScriptDataEndTagName => HandleScriptDataEndTagName(c),
                TokenizerState.RawText => HandleRawText(c),
                TokenizerState.RawTextEndTagOpen => HandleRawTextEndTagOpen(c),
                TokenizerState.RawTextEndTagName => HandleRawTextEndTagName(c),
                _ => SkipUnknownState(),
            };

            if (emitted is not null)
            {
                ApplyPostEmitSwitch(emitted);
                return emitted;
            }
        }
    }

    // -------------------------------------------------------------------------
    // State handlers
    // -------------------------------------------------------------------------

    // --- Data ---

    private HtmlToken? HandleData(char c)
    {
        if (c == '<')
        {
            _tokenLine = _line;
            _tokenColumn = _column;
            Advance();
            _state = TokenizerState.TagOpen;
            return null;
        }

        if (c == '&' && _options.DecodeEntities)
        {
            int tl = _line,
                tc = _column;
            Advance(); // consume '&'
            var decoded = ConsumeCharacterReference();
            return new TextToken(decoded) { Line = tl, Column = tc };
        }

        int sl = _line,
            sc = _column;
        Advance();
        return new TextToken(c.ToString()) { Line = sl, Column = sc };
    }

    // --- TagOpen ---

    private HtmlToken? HandleTagOpen(char c)
    {
        if (c == '!')
        {
            Advance();
            _state = TokenizerState.MarkupDeclarationOpen;
            return null;
        }

        if (c == '/')
        {
            Advance();
            _state = TokenizerState.EndTagOpen;
            return null;
        }

        if (IsAsciiAlpha(c))
        {
            BeginTag(isEndTag: false);
            // Reconsume this character in TagName (do not advance).
            _state = TokenizerState.TagName;
            return null;
        }

        if (c == '?')
        {
            // Parse error — treat as bogus comment.
            Advance();
            _buffer.Clear();
            _buffer.Append('?');
            _state = TokenizerState.BogusComment;
            return null;
        }

        // Not a valid tag-open sequence — emit the stray '<' as text and reconsume in Data.
        _state = TokenizerState.Data;
        return new TextToken("<") { Line = _tokenLine, Column = _tokenColumn };
    }

    // --- TagName ---

    private HtmlToken? HandleTagName(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            _state = TokenizerState.BeforeAttributeName;
            return null;
        }

        if (c == '/')
        {
            Advance();
            _state = TokenizerState.SelfClosingStartTag;
            return null;
        }

        if (c == '>')
        {
            Advance();
            return EmitCurrentTag();
        }

        _tagNameBuffer.Append(char.ToLowerInvariant(c));
        Advance();
        return null;
    }

    // --- EndTagOpen ---

    private HtmlToken? HandleEndTagOpen(char c)
    {
        if (IsAsciiAlpha(c))
        {
            BeginTag(isEndTag: true);
            _state = TokenizerState.TagName;
            return null;
        }

        if (c == '>')
        {
            // Parse error — empty end tag; discard.
            Advance();
            _state = TokenizerState.Data;
            return null;
        }

        // Anything else: parse error — bogus comment.
        _buffer.Clear();
        _state = TokenizerState.BogusComment;
        return null;
    }

    // --- SelfClosingStartTag ---

    private HtmlToken? HandleSelfClosingStartTag(char c)
    {
        if (c == '>')
        {
            Advance();
            _isSelfClosing = true;
            return EmitCurrentTag();
        }

        // Parse error — reconsume in BeforeAttributeName.
        _state = TokenizerState.BeforeAttributeName;
        return null;
    }

    // --- BeforeAttributeName ---

    private HtmlToken? HandleBeforeAttributeName(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            return null;
        }

        if (c is '/' or '>')
        {
            // Delegate to AfterAttributeName without consuming (it handles both).
            _state = TokenizerState.AfterAttributeName;
            return null;
        }

        if (c == '=')
        {
            // Parse error — '=' begins the attribute name.
            _attrNameBuffer.Clear();
            _attrNameBuffer.Append('=');
            _attrValueBuffer.Clear();
            Advance();
            _state = TokenizerState.AttributeName;
            return null;
        }

        // Start of a new attribute name.
        _attrNameBuffer.Clear();
        _attrValueBuffer.Clear();
        _state = TokenizerState.AttributeName;
        return null;
    }

    // --- AttributeName ---

    private HtmlToken? HandleAttributeName(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            FinalizeCurrentAttribute();
            _state = TokenizerState.AfterAttributeName;
            return null;
        }

        if (c == '/')
        {
            Advance();
            FinalizeCurrentAttribute();
            _state = TokenizerState.SelfClosingStartTag;
            return null;
        }

        if (c == '=')
        {
            Advance();
            _state = TokenizerState.BeforeAttributeValue;
            return null;
        }

        if (c == '>')
        {
            FinalizeCurrentAttribute();
            Advance();
            return EmitCurrentTag();
        }

        _attrNameBuffer.Append(char.ToLowerInvariant(c));
        Advance();
        return null;
    }

    // --- AfterAttributeName ---

    private HtmlToken? HandleAfterAttributeName(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            return null;
        }

        if (c == '/')
        {
            Advance();
            FinalizeCurrentAttribute();
            _state = TokenizerState.SelfClosingStartTag;
            return null;
        }

        if (c == '=')
        {
            Advance();
            _state = TokenizerState.BeforeAttributeValue;
            return null;
        }

        if (c == '>')
        {
            FinalizeCurrentAttribute();
            Advance();
            return EmitCurrentTag();
        }

        // New attribute immediately follows.
        FinalizeCurrentAttribute();
        _attrNameBuffer.Clear();
        _attrValueBuffer.Clear();
        _state = TokenizerState.AttributeName;
        return null;
    }

    // --- BeforeAttributeValue ---

    private HtmlToken? HandleBeforeAttributeValue(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            return null;
        }

        if (c == '"')
        {
            Advance();
            _state = TokenizerState.AttributeValueDoubleQuoted;
            return null;
        }

        if (c == '\'')
        {
            Advance();
            _state = TokenizerState.AttributeValueSingleQuoted;
            return null;
        }

        if (c == '>')
        {
            // Parse error — missing attribute value.
            FinalizeCurrentAttribute();
            Advance();
            return EmitCurrentTag();
        }

        // Unquoted value — reconsume in unquoted state.
        _state = TokenizerState.AttributeValueUnquoted;
        return null;
    }

    // --- AttributeValueDoubleQuoted ---

    private HtmlToken? HandleAttrValueDoubleQuoted(char c)
    {
        if (c == '"')
        {
            Advance();
            FinalizeCurrentAttribute();
            _state = TokenizerState.AfterAttributeValueQuoted;
            return null;
        }

        if (c == '&' && _options.DecodeEntities)
        {
            Advance(); // consume '&'
            _attrValueBuffer.Append(ConsumeCharacterReference());
            return null;
        }

        _attrValueBuffer.Append(c);
        Advance();
        return null;
    }

    // --- AttributeValueSingleQuoted ---

    private HtmlToken? HandleAttrValueSingleQuoted(char c)
    {
        if (c == '\'')
        {
            Advance();
            FinalizeCurrentAttribute();
            _state = TokenizerState.AfterAttributeValueQuoted;
            return null;
        }

        if (c == '&' && _options.DecodeEntities)
        {
            Advance(); // consume '&'
            _attrValueBuffer.Append(ConsumeCharacterReference());
            return null;
        }

        _attrValueBuffer.Append(c);
        Advance();
        return null;
    }

    // --- AttributeValueUnquoted ---

    private HtmlToken? HandleAttrValueUnquoted(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            FinalizeCurrentAttribute();
            _state = TokenizerState.BeforeAttributeName;
            return null;
        }

        if (c == '&' && _options.DecodeEntities)
        {
            Advance(); // consume '&'
            _attrValueBuffer.Append(ConsumeCharacterReference());
            return null;
        }

        if (c == '>')
        {
            FinalizeCurrentAttribute();
            Advance();
            return EmitCurrentTag();
        }

        _attrValueBuffer.Append(c);
        Advance();
        return null;
    }

    // --- AfterAttributeValueQuoted ---

    private HtmlToken? HandleAfterAttrValueQuoted(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            _state = TokenizerState.BeforeAttributeName;
            return null;
        }

        if (c == '/')
        {
            Advance();
            _state = TokenizerState.SelfClosingStartTag;
            return null;
        }

        if (c == '>')
        {
            Advance();
            return EmitCurrentTag();
        }

        // Parse error — missing whitespace between attributes; reconsume in BeforeAttributeName.
        _state = TokenizerState.BeforeAttributeName;
        return null;
    }

    // --- MarkupDeclarationOpen ---

    private HtmlToken? HandleMarkupDeclarationOpen()
    {
        if (StartsWithExact("--"))
        {
            ConsumeChars(2);
            _buffer.Clear();
            _state = TokenizerState.CommentStart;
            return null;
        }

        if (StartsWithIgnoreCase("DOCTYPE"))
        {
            ConsumeChars(7);
            ResetDoctypeFields();
            _state = TokenizerState.Doctype;
            return null;
        }

        if (StartsWithExact("[CDATA["))
        {
            ConsumeChars(7);
            _buffer.Clear();
            _state = TokenizerState.CDATASection;
            return null;
        }

        // Unknown markup declaration: parse error — bogus comment.
        _buffer.Clear();
        _state = TokenizerState.BogusComment;
        return null;
    }

    // --- CommentStart ---

    private HtmlToken? HandleCommentStart(char c)
    {
        if (c == '-')
        {
            Advance();
            _state = TokenizerState.CommentStartDash;
            return null;
        }

        if (c == '>')
        {
            // Parse error — empty comment.
            Advance();
            _state = TokenizerState.Data;
            return EmitComment();
        }

        // Reconsume in Comment.
        _state = TokenizerState.Comment;
        return null;
    }

    // --- CommentStartDash ---

    private HtmlToken? HandleCommentStartDash(char c)
    {
        if (c == '-')
        {
            Advance();
            _state = TokenizerState.CommentEnd;
            return null;
        }

        if (c == '>')
        {
            // Parse error — premature end of comment.
            Advance();
            _state = TokenizerState.Data;
            return EmitComment();
        }

        _buffer.Append('-');
        _state = TokenizerState.Comment;
        return null;
    }

    // --- Comment ---

    private HtmlToken? HandleComment(char c)
    {
        if (c == '-')
        {
            Advance();
            _state = TokenizerState.CommentEndDash;
            return null;
        }

        _buffer.Append(c);
        Advance();
        return null;
    }

    // --- CommentEndDash ---

    private HtmlToken? HandleCommentEndDash(char c)
    {
        if (c == '-')
        {
            Advance();
            _state = TokenizerState.CommentEnd;
            return null;
        }

        _buffer.Append('-');
        _state = TokenizerState.Comment;
        return null;
    }

    // --- CommentEnd ---

    private HtmlToken? HandleCommentEnd(char c)
    {
        if (c == '>')
        {
            Advance();
            _state = TokenizerState.Data;
            return EmitComment();
        }

        if (c == '!')
        {
            // Parse error: "--!" inside comment body.
            Advance();
            _buffer.Append("--!");
            _state = TokenizerState.Comment;
            return null;
        }

        if (c == '-')
        {
            // Stray extra dash — append one dash and stay in CommentEnd.
            _buffer.Append('-');
            Advance();
            return null;
        }

        // Not a comment-end sequence — append accumulated dashes and reconsume.
        _buffer.Append("--");
        _state = TokenizerState.Comment;
        return null;
    }

    // --- Doctype ---

    private HtmlToken? HandleDoctype(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            _state = TokenizerState.BeforeDocTypeName;
            return null;
        }

        if (c == '>')
        {
            // Parse error — missing DOCTYPE name.
            _doctypeForceQuirks = true;
            Advance();
            _state = TokenizerState.Data;
            return EmitDoctype();
        }

        // Parse error — missing whitespace; reconsume in BeforeDocTypeName.
        _state = TokenizerState.BeforeDocTypeName;
        return null;
    }

    // --- BeforeDocTypeName ---

    private HtmlToken? HandleBeforeDocTypeName(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            return null;
        }

        if (c == '>')
        {
            _doctypeForceQuirks = true;
            Advance();
            _state = TokenizerState.Data;
            return EmitDoctype();
        }

        _buffer.Clear();
        _buffer.Append(char.ToLowerInvariant(c));
        Advance();
        _state = TokenizerState.DocTypeName;
        return null;
    }

    // --- DocTypeName ---

    private HtmlToken? HandleDocTypeName(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            _doctypeName = _buffer.ToString();
            _buffer.Clear();
            Advance();
            _state = TokenizerState.AfterDocTypeName;
            return null;
        }

        if (c == '>')
        {
            _doctypeName = _buffer.ToString();
            _buffer.Clear();
            Advance();
            _state = TokenizerState.Data;
            return EmitDoctype();
        }

        _buffer.Append(char.ToLowerInvariant(c));
        Advance();
        return null;
    }

    // --- AfterDocTypeName ---

    private HtmlToken? HandleAfterDocTypeName(char c)
    {
        if (IsAsciiWhitespace(c))
        {
            Advance();
            return null;
        }

        if (c == '>')
        {
            Advance();
            _state = TokenizerState.Data;
            return EmitDoctype();
        }

        if (StartsWithIgnoreCase("PUBLIC"))
        {
            ConsumeChars(6);
            ConsumeDoctypeIdentifier(isPublic: true);
            // Optionally consume a system identifier that follows the public identifier.
            SkipAsciiWhitespace();
            if (_position < _source.Length && _source[_position] is '"' or '\'')
            {
                ConsumeDoctypeIdentifier(isPublic: false);
            }

            SkipAsciiWhitespace();
            ConsumeOptionalChar('>');
            _state = TokenizerState.Data;
            return EmitDoctype();
        }

        if (StartsWithIgnoreCase("SYSTEM"))
        {
            ConsumeChars(6);
            ConsumeDoctypeIdentifier(isPublic: false);
            SkipAsciiWhitespace();
            ConsumeOptionalChar('>');
            _state = TokenizerState.Data;
            return EmitDoctype();
        }

        // Unknown keyword: parse error — force quirks and fall through to bogus comment.
        _doctypeForceQuirks = true;
        _buffer.Clear();
        _state = TokenizerState.BogusComment;
        return null;
    }

    // --- BogusComment ---

    private HtmlToken? HandleBogusComment(char c)
    {
        if (c == '>')
        {
            Advance();
            _state = TokenizerState.Data;
            var text = _buffer.ToString();
            _buffer.Clear();
            return new CommentToken(text) { Line = _tokenLine, Column = _tokenColumn };
        }

        _buffer.Append(c);
        Advance();
        return null;
    }

    // --- CDATASection ---

    private HtmlToken? HandleCDATASection(char c)
    {
        if (c == ']')
        {
            Advance();
            _state = TokenizerState.CDATASectionBracket;
            return null;
        }

        _buffer.Append(c);
        Advance();
        return null;
    }

    // --- CDATASectionBracket ---

    private HtmlToken? HandleCDATASectionBracket(char c)
    {
        if (c == ']')
        {
            Advance();
            _state = TokenizerState.CDATASectionEnd;
            return null;
        }

        // Only one ']' found — not the end sequence; append it and reconsume.
        _buffer.Append(']');
        _state = TokenizerState.CDATASection;
        return null;
    }

    // --- CDATASectionEnd ---

    private HtmlToken? HandleCDATASectionEnd(char c)
    {
        if (c == '>')
        {
            Advance();
            _state = TokenizerState.Data;
            var cdataText = _buffer.ToString();
            _buffer.Clear();
            return new TextToken(cdataText) { Line = _tokenLine, Column = _tokenColumn };
        }

        if (c == ']')
        {
            // Yet another ']' — emit one and stay here.
            _buffer.Append(']');
            Advance();
            return null;
        }

        // Not ']' or '>' — the two preceding brackets were not the closing sequence.
        _buffer.Append("]]");
        _state = TokenizerState.CDATASection;
        return null;
    }

    // --- ScriptData ---

    private HtmlToken? HandleScriptData(char c)
    {
        if (c == '<')
        {
            Advance();
            _state = TokenizerState.ScriptDataEndTagOpen;
            return null;
        }

        _rawBuffer.Append(c);
        Advance();
        return null;
    }

    // --- ScriptDataEndTagOpen ---

    private HtmlToken? HandleScriptDataEndTagOpen(char c)
    {
        if (IsAsciiAlpha(c))
        {
            _tagNameBuffer.Clear();
            _state = TokenizerState.ScriptDataEndTagName;
            return null;
        }

        // Not a tag — revert the '<' back into raw content and reconsume in ScriptData.
        _rawBuffer.Append('<');
        _state = TokenizerState.ScriptData;
        return null;
    }

    // --- ScriptDataEndTagName ---

    private HtmlToken? HandleScriptDataEndTagName(char c)
    {
        if (IsAsciiAlpha(c))
        {
            _tagNameBuffer.Append(char.ToLowerInvariant(c));
            Advance();
            return null;
        }

        var tentative = _tagNameBuffer.ToString();
        if (string.Equals(tentative, _rawEndTagName, StringComparison.OrdinalIgnoreCase))
        {
            return FinishRawRegion(tentative);
        }

        // Not our end tag — dump into raw buffer and reconsume in ScriptData.
        _rawBuffer.Append("</");
        _rawBuffer.Append(_tagNameBuffer);
        _tagNameBuffer.Clear();
        _state = TokenizerState.ScriptData;
        return null;
    }

    // --- RawText ---

    private HtmlToken? HandleRawText(char c)
    {
        if (c == '<')
        {
            Advance();
            _state = TokenizerState.RawTextEndTagOpen;
            return null;
        }

        _rawBuffer.Append(c);
        Advance();
        return null;
    }

    // --- RawTextEndTagOpen ---

    private HtmlToken? HandleRawTextEndTagOpen(char c)
    {
        // Handle '/' for end tags like </title>
        if (c == '/')
        {
            Advance();
            return null; // Stay in RawTextEndTagOpen to read the tag name
        }

        if (IsAsciiAlpha(c))
        {
            _tagNameBuffer.Clear();
            _state = TokenizerState.RawTextEndTagName;
            return null;
        }

        // Not a tag.
        _rawBuffer.Append('<');
        _state = TokenizerState.RawText;
        return null;
    }

    // --- RawTextEndTagName ---

    private HtmlToken? HandleRawTextEndTagName(char c)
    {
        if (IsAsciiAlpha(c))
        {
            _tagNameBuffer.Append(char.ToLowerInvariant(c));
            Advance();
            return null;
        }

        var tentative = _tagNameBuffer.ToString();
        if (string.Equals(tentative, _rawEndTagName, StringComparison.OrdinalIgnoreCase))
        {
            return FinishRawRegion(tentative);
        }

        _rawBuffer.Append("</");
        _rawBuffer.Append(_tagNameBuffer);
        _tagNameBuffer.Clear();
        _state = TokenizerState.RawText;
        return null;
    }

    // -------------------------------------------------------------------------
    // Raw-region completion
    // -------------------------------------------------------------------------

    /// <summary>
    /// Called when the tokenizer has matched a confirmed end tag for the current raw-text or
    /// script region. Consumes any remaining tag syntax (whitespace, attributes, '/'), then
    /// emits the accumulated raw content as a <see cref="TextToken"/> and defers the
    /// <see cref="EndTagToken"/> for the next call.
    /// </summary>
    /// <param name="tagName">The lower-case verified end-tag name.</param>
    private HtmlToken? FinishRawRegion(string tagName)
    {
        _tagNameBuffer.Clear();

        // Consume any remaining tag content up to and including the closing '>'.
        // Raw-text end tags must not have attributes per the spec, but we skip gracefully.
        while (_position < _source.Length && _source[_position] != '>')
        {
            Advance();
        }

        if (_position < _source.Length)
        {
            Advance(); // consume '>'
        }

        _state = TokenizerState.Data;
        _rawEndTagName = string.Empty;

        var endTag = new EndTagToken(tagName) { Line = _tokenLine, Column = _tokenColumn };

        var rawContent = _rawBuffer.ToString();
        _rawBuffer.Clear();

        if (rawContent.Length > 0)
        {
            // Emit the raw-content text first; defer the end tag to the next call.
            _deferred = endTag;
            return new TextToken(rawContent) { Line = _tokenLine, Column = _tokenColumn };
        }

        return endTag;
    }

    // -------------------------------------------------------------------------
    // EOF flushing
    // -------------------------------------------------------------------------

    private HtmlToken? FlushAtEof()
    {
        _tokenLine = _line;
        _tokenColumn = _column;

        switch (_state)
        {
            case TokenizerState.TagName:
            {
                var name = _tagNameBuffer.ToString();
                _tagNameBuffer.Clear();
                _state = TokenizerState.Data;

                if (name.Length > 0)
                {
                    if (_isEndTag)
                    {
                        return new EndTagToken(name) { Line = _tokenLine, Column = _tokenColumn };
                    }

                    return new StartTagToken(name, BuildAttributeDictionary(), _isSelfClosing)
                    {
                        Line = _tokenLine,
                        Column = _tokenColumn,
                    };
                }

                return null;
            }

            case TokenizerState.Comment:
            case TokenizerState.CommentStart:
            case TokenizerState.CommentStartDash:
            case TokenizerState.CommentEndDash:
            case TokenizerState.CommentEnd:
            case TokenizerState.BogusComment:
            {
                var data = _buffer.ToString();
                _buffer.Clear();
                _state = TokenizerState.Data;
                return new CommentToken(data) { Line = _tokenLine, Column = _tokenColumn };
            }

            case TokenizerState.Doctype:
            case TokenizerState.BeforeDocTypeName:
            case TokenizerState.AfterDocTypeName:
            {
                _doctypeForceQuirks = true;
                _state = TokenizerState.Data;
                return EmitDoctype();
            }

            case TokenizerState.DocTypeName:
            {
                _doctypeName = _buffer.ToString();
                _buffer.Clear();
                _doctypeForceQuirks = true;
                _state = TokenizerState.Data;
                return EmitDoctype();
            }

            case TokenizerState.ScriptData:
            case TokenizerState.ScriptDataEndTagOpen:
            case TokenizerState.ScriptDataEndTagName:
            case TokenizerState.RawText:
            case TokenizerState.RawTextEndTagOpen:
            case TokenizerState.RawTextEndTagName:
            {
                // Flush any partial end-tag that was being scanned back into the raw buffer.
                if (_state is TokenizerState.ScriptDataEndTagName or TokenizerState.RawTextEndTagName)
                {
                    _rawBuffer.Append("</");
                    _rawBuffer.Append(_tagNameBuffer);
                    _tagNameBuffer.Clear();
                }
                else if (_state is TokenizerState.ScriptDataEndTagOpen or TokenizerState.RawTextEndTagOpen)
                {
                    _rawBuffer.Append('<');
                }

                var raw = _rawBuffer.ToString();
                _rawBuffer.Clear();
                _rawEndTagName = string.Empty;
                _state = TokenizerState.Data;

                return raw.Length > 0
                    ? new TextToken(raw) { Line = _tokenLine, Column = _tokenColumn }
                    : null;
            }

            case TokenizerState.CDATASection:
            case TokenizerState.CDATASectionBracket:
            case TokenizerState.CDATASectionEnd:
            {
                if (_state == TokenizerState.CDATASectionBracket)
                {
                    _buffer.Append(']');
                }
                else if (_state == TokenizerState.CDATASectionEnd)
                {
                    _buffer.Append("]]");
                }

                var cdataText = _buffer.ToString();
                _buffer.Clear();
                _state = TokenizerState.Data;

                return cdataText.Length > 0
                    ? new TextToken(cdataText) { Line = _tokenLine, Column = _tokenColumn }
                    : null;
            }

            case TokenizerState.TagOpen:
                _state = TokenizerState.Data;
                return new TextToken("<") { Line = _tokenLine, Column = _tokenColumn };

            default:
                return null;
        }
    }

    // -------------------------------------------------------------------------
    // Post-emit state switching
    // -------------------------------------------------------------------------

    /// <summary>
    /// After emitting a <see cref="StartTagToken"/> for a raw-text or script element, switches
    /// the tokenizer into the corresponding raw-content state so the next call consumes the
    /// element's verbatim body.
    /// </summary>
    private void ApplyPostEmitSwitch(HtmlToken token)
    {
        if (token is not StartTagToken startTag)
        {
            return;
        }

        if (string.Equals(startTag.TagName, "script", StringComparison.OrdinalIgnoreCase))
        {
            _rawEndTagName = "script";
            _rawBuffer.Clear();
            _state = TokenizerState.ScriptData;
        }
        else if (RawTextElements.Contains(startTag.TagName))
        {
            _rawEndTagName = startTag.TagName;
            _rawBuffer.Clear();
            _state = TokenizerState.RawText;
        }
    }

    // -------------------------------------------------------------------------
    // Token emission helpers
    // -------------------------------------------------------------------------

    private HtmlToken EmitCurrentTag()
    {
        var attrs = BuildAttributeDictionary();
        var name = _tagNameBuffer.ToString();
        _state = TokenizerState.Data;

        if (_isEndTag)
        {
            return new EndTagToken(name) { Line = _tokenLine, Column = _tokenColumn };
        }

        return new StartTagToken(name, attrs, _isSelfClosing) { Line = _tokenLine, Column = _tokenColumn };
    }

    private CommentToken EmitComment()
    {
        var data = _buffer.ToString();
        _buffer.Clear();
        return new CommentToken(data) { Line = _tokenLine, Column = _tokenColumn };
    }

    private DoctypeToken EmitDoctype() =>
        new(
            _doctypeName,
            _doctypePublicIdPresent ? _doctypePublicId : null,
            _doctypeSystemIdPresent ? _doctypeSystemId : null,
            _doctypeForceQuirks
        )
        {
            Line = _tokenLine,
            Column = _tokenColumn,
        };

    private TextToken MakeTextToken(string text, int line, int column)
    {
        if (_options.TrimWhitespace)
        {
            text = text.Trim();
        }

        return new TextToken(text) { Line = line, Column = column };
    }

    // -------------------------------------------------------------------------
    // Attribute management
    // -------------------------------------------------------------------------

    /// <summary>Resets all per-tag state in preparation for assembling a new tag.</summary>
    private void BeginTag(bool isEndTag)
    {
        _isEndTag = isEndTag;
        _isSelfClosing = false;
        _tagNameBuffer.Clear();
        _attrNameBuffer.Clear();
        _attrValueBuffer.Clear();
        _attributes.Clear();
        _tokenLine = _line;
        _tokenColumn = _column;
    }

    /// <summary>
    /// Transfers the current pending attribute name/value pair into <see cref="_attributes"/>,
    /// applying the first-wins duplicate rule from WHATWG HTML §13.2.5.
    /// </summary>
    private void FinalizeCurrentAttribute()
    {
        var name = _attrNameBuffer.ToString();
        if (name.Length == 0)
        {
            _attrValueBuffer.Clear();
            return;
        }

        foreach (var (existing, _) in _attributes)
        {
            if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
            {
                // Duplicate — drop silently.
                _attrNameBuffer.Clear();
                _attrValueBuffer.Clear();
                return;
            }
        }

        _attributes.Add((name, _attrValueBuffer.ToString()));
        _attrNameBuffer.Clear();
        _attrValueBuffer.Clear();
    }

    private IReadOnlyDictionary<string, string> BuildAttributeDictionary()
    {
        FinalizeCurrentAttribute();

        if (_attributes.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var dict = new Dictionary<string, string>(_attributes.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in _attributes)
        {
            dict.TryAdd(name, value);
        }

        return dict;
    }

    // -------------------------------------------------------------------------
    // DOCTYPE helpers
    // -------------------------------------------------------------------------

    private void ResetDoctypeFields()
    {
        _doctypeName = null;
        _doctypePublicId = null;
        _doctypeSystemId = null;
        _doctypeForceQuirks = false;
        _doctypePublicIdPresent = false;
        _doctypeSystemIdPresent = false;
        _buffer.Clear();
    }

    /// <summary>
    /// Reads an optional whitespace-surrounded quoted identifier (public or system) and stores
    /// it in the appropriate DOCTYPE field.
    /// </summary>
    private void ConsumeDoctypeIdentifier(bool isPublic)
    {
        SkipAsciiWhitespace();

        if (_position >= _source.Length)
        {
            return;
        }

        char q = _source[_position];
        if (q is not '"' and not '\'')
        {
            return;
        }

        Advance(); // opening quote

        var sb = new StringBuilder();
        while (_position < _source.Length && _source[_position] != q)
        {
            sb.Append(_source[_position]);
            Advance();
        }

        if (_position < _source.Length)
        {
            Advance(); // closing quote
        }

        if (isPublic)
        {
            _doctypePublicId = sb.ToString();
            _doctypePublicIdPresent = true;
        }
        else
        {
            _doctypeSystemId = sb.ToString();
            _doctypeSystemIdPresent = true;
        }
    }

    // -------------------------------------------------------------------------
    // Entity decoding
    // -------------------------------------------------------------------------

    /// <summary>
    /// Consumes a character reference starting immediately after the already-consumed <c>&amp;</c>.
    /// Returns the decoded replacement string, or a literal <c>&amp;</c> on failure.
    /// </summary>
    private string ConsumeCharacterReference()
    {
        if (_position >= _source.Length)
        {
            return "&";
        }

        char c = _source[_position];

        if (c == '#')
        {
            Advance(); // consume '#'
            return ConsumeNumericCharacterReference();
        }

        // Named character reference: collect ASCII alphanumeric characters.
        int savedPosition = _position;
        var name = new StringBuilder();

        while (_position < _source.Length && IsAsciiAlphanumeric(_source[_position]))
        {
            name.Append(_source[_position]);
            _position++;
            _column++;
        }

        bool hasSemicolon = _position < _source.Length && _source[_position] == ';';
        if (hasSemicolon)
        {
            _position++;
            _column++;
        }

        var nameStr = name.ToString();
        if (nameStr.Length > 0 && HtmlConstants.NamedEntities.TryGetValue(nameStr, out var replacement))
        {
            return replacement;
        }

        // Unrecognised — rewind and return the literal '&'.
        _column -= _position - savedPosition;
        if (_column < 1)
        {
            _column = 1;
        }

        _position = savedPosition;
        return "&";
    }

    private string ConsumeNumericCharacterReference()
    {
        if (_position >= _source.Length)
        {
            return "&#";
        }

        bool isHex = _source[_position] is 'x' or 'X';
        if (isHex)
        {
            Advance(); // consume 'x'/'X'
        }

        var digits = new StringBuilder();
        while (_position < _source.Length)
        {
            char d = _source[_position];
            bool valid = isHex ? IsHexDigit(d) : char.IsAsciiDigit(d);
            if (!valid)
            {
                break;
            }

            digits.Append(d);
            _position++;
            _column++;
        }

        // Optional trailing semicolon.
        if (_position < _source.Length && _source[_position] == ';')
        {
            _position++;
            _column++;
        }

        if (digits.Length == 0)
        {
            return isHex ? "&#x" : "&#";
        }

        try
        {
            int codePoint = Convert.ToInt32(digits.ToString(), isHex ? 16 : 10);
            codePoint = MapLegacyCodePoint(codePoint);

            if (codePoint is <= 0 or > 0x10FFFF || IsSurrogate(codePoint))
            {
                return "\uFFFD";
            }

            return char.ConvertFromUtf32(codePoint);
        }
        catch
        {
            return isHex ? "&#x" : "&#";
        }
    }

    // -------------------------------------------------------------------------
    // Character navigation helpers
    // -------------------------------------------------------------------------

    private void Advance()
    {
        if (_position >= _source.Length)
        {
            return;
        }

        if (_source[_position] == '\n')
        {
            _line++;
            _column = 1;
        }
        else
        {
            _column++;
        }

        _position++;
    }

    private void SkipAsciiWhitespace()
    {
        while (_position < _source.Length && IsAsciiWhitespace(_source[_position]))
        {
            Advance();
        }
    }

    private void ConsumeChars(int count)
    {
        for (int i = 0; i < count && _position < _source.Length; i++)
        {
            Advance();
        }
    }

    private void ConsumeOptionalChar(char expected)
    {
        if (_position < _source.Length && _source[_position] == expected)
        {
            Advance();
        }
    }

    private HtmlToken? SkipUnknownState()
    {
        Advance();
        return null;
    }

    // -------------------------------------------------------------------------
    // Lookahead helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns <see langword="true"/> when the remaining input at <see cref="_position"/> starts
    /// with <paramref name="value"/> using an exact case-sensitive match.
    /// </summary>
    private bool StartsWithExact(string value)
    {
        if (_position + value.Length > _source.Length)
        {
            return false;
        }

        return _source.AsSpan(_position, value.Length).SequenceEqual(value.AsSpan());
    }

    /// <summary>
    /// Returns <see langword="true"/> when the remaining input at <see cref="_position"/> starts
    /// with <paramref name="value"/> using an ASCII case-insensitive comparison.
    /// </summary>
    private bool StartsWithIgnoreCase(string value)
    {
        if (_position + value.Length > _source.Length)
        {
            return false;
        }

        return _source.AsSpan(_position, value.Length).Equals(value.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    // -------------------------------------------------------------------------
    // Character classification helpers
    // -------------------------------------------------------------------------

    private static bool IsAsciiWhitespace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    private static bool IsAsciiAlpha(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsAsciiAlphanumeric(char c) => IsAsciiAlpha(c) || char.IsAsciiDigit(c);

    private static bool IsHexDigit(char c) =>
        char.IsAsciiDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    private static bool IsSurrogate(int codePoint) => codePoint is >= 0xD800 and <= 0xDFFF;

    // -------------------------------------------------------------------------
    // WHATWG numeric character-reference legacy code-point mapping table
    // https://html.spec.whatwg.org/multipage/parsing.html#numeric-character-reference-end-state
    // -------------------------------------------------------------------------

    private static int MapLegacyCodePoint(int cp) =>
        cp switch
        {
            0x80 => 0x20AC,
            0x82 => 0x201A,
            0x83 => 0x0192,
            0x84 => 0x201E,
            0x85 => 0x2026,
            0x86 => 0x2020,
            0x87 => 0x2021,
            0x88 => 0x02C6,
            0x89 => 0x2030,
            0x8A => 0x0160,
            0x8B => 0x2039,
            0x8C => 0x0152,
            0x8E => 0x017D,
            0x91 => 0x2018,
            0x92 => 0x2019,
            0x93 => 0x201C,
            0x94 => 0x201D,
            0x95 => 0x2022,
            0x96 => 0x2013,
            0x97 => 0x2014,
            0x98 => 0x02DC,
            0x99 => 0x2122,
            0x9A => 0x0161,
            0x9B => 0x203A,
            0x9C => 0x0153,
            0x9E => 0x017E,
            0x9F => 0x0178,
            _ => cp,
        };
}

/// <summary>
/// A sentinel token emitted at the end of the input stream.
/// </summary>
internal sealed class EndOfFileToken : HtmlToken
{
    /// <inheritdoc/>
    public override TokenType Type => TokenType.EndOfFile;
}
