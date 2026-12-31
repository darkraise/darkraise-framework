using Darkraise.Css.Cascade;

namespace Darkraise.Css.Syntax;

/// <summary>
/// The parser of CSS Syntax Level 3 (§5) with nesting: a block's contents are declarations and rules interleaved, a
/// declaration is tried first and the input read again as a rule when it fails.
/// </summary>
internal sealed class CssParser
{
    private const int CancellationInterval = 4096;

    private readonly CssTokenStream _stream;
    private readonly List<CssToken> _tokens;
    private readonly CssLimits _limits;
    private readonly CancellationToken _cancellationToken;
    private readonly CssBudget? _budget;
    private int _index;
    private int _depth;
    private int _rules;
    private int _steps;
    private bool _stopped;
    private CssLimitHits _hits;

    private CssParser(
        CssTokenStream stream,
        CssLimits limits,
        CssLimitHits hits,
        CancellationToken cancellationToken,
        CssBudget? budget = null
    )
    {
        _budget = budget;
        _stream = stream;
        _tokens = stream.Tokens;
        _limits = limits;
        _hits = hits;
        _cancellationToken = cancellationToken;
    }

    internal static StyleSheet ParseStyleSheet(
        string css,
        CssLimits limits,
        CancellationToken cancellationToken,
        CssBudget? budget = null
    )
    {
        var hits = CssLimitHits.None;
        long before = budget?.Taken ?? 0;
        budget?.Take(CssMemory.Of(css));
        if (css.Length > limits.MaxSheetLength)
        {
            css = css[..limits.MaxSheetLength];
            hits |= CssLimitHits.SheetLength;
        }
        CssTokenStream stream = CssTokenizer.Tokenize(css, cancellationToken, budget);
        if (budget?.IsSpent == true)
            hits |= CssLimitHits.Memory;
        return Parse(stream, limits, hits, cancellationToken, budget, before);
    }

    internal static StyleSheet Parse(
        CssTokenStream stream,
        CssLimits limits,
        CssLimitHits hits,
        CancellationToken cancellationToken,
        CssBudget? budget = null,
        long before = 0
    )
    {
        var parser = new CssParser(stream, limits, hits, cancellationToken, budget);
        List<CssRule> rules = parser.ConsumeStyleSheetContents();
        return new StyleSheet(rules, parser._hits) { Bytes = (budget?.Taken ?? 0) - before };
    }

    // §5.3.10: a value's text as component values, as the initial values and var() substitution need it.
    internal static List<CssComponentValue> ParseComponentValues(
        string text,
        CssLimits limits,
        CancellationToken cancellationToken
    )
    {
        var parser = new CssParser(CssTokenizer.Tokenize(text, cancellationToken), limits, CssLimitHits.None, cancellationToken);
        var values = new List<CssComponentValue>();
        while (!parser.AtEnd)
            values.Add(parser.ConsumeComponentValue());
        return values;
    }

    // A style attribute's text (CSS Style Attributes §3): its declarations; nested rules are read and dropped.
    internal static List<CssDeclaration> ParseDeclarationList(string text, CssLimits limits, CancellationToken cancellationToken)
    {
        var parser = new CssParser(CssTokenizer.Tokenize(text, cancellationToken), limits, CssLimitHits.None, cancellationToken);
        return parser.ConsumeDeclarationList();
    }

    private List<CssDeclaration> ConsumeDeclarationList()
    {
        var declarations = new List<CssDeclaration>();
        while (!_stopped && !AtEnd)
        {
            Step();
            CssToken token = Peek;
            if (token.Kind is CssTokenKind.Whitespace or CssTokenKind.Semicolon or CssTokenKind.CloseBrace)
            {
                _index++;
                continue;
            }
            if (token.Kind == CssTokenKind.AtKeyword)
            {
                ConsumeAtRule(nested: true);
                continue;
            }
            int mark = _index;
            if (ConsumeDeclaration() is { } declaration)
            {
                declarations.Add(declaration);
                continue;
            }
            _index = mark;
            ConsumeQualifiedRule(nested: true, stopAtSemicolon: true);
        }
        return declarations;
    }

    private bool AtEnd => _index >= _tokens.Count;

    private CssToken Peek => _tokens[_index];

    private void Step()
    {
        _budget?.Step(1);
        if (++_steps % CancellationInterval == 0)
            _cancellationToken.ThrowIfCancellationRequested();
    }

    // §5.5.1 at the top level.
    private List<CssRule> ConsumeStyleSheetContents()
    {
        var rules = new List<CssRule>();
        while (!_stopped && !AtEnd)
        {
            Step();
            CssRule? rule;
            switch (Peek.Kind)
            {
                case CssTokenKind.Whitespace or CssTokenKind.Cdo or CssTokenKind.Cdc:
                    _index++;
                    continue;
                case CssTokenKind.AtKeyword:
                    rule = ConsumeAtRule(nested: false);
                    break;
                default:
                    rule = ConsumeQualifiedRule(nested: false, stopAtSemicolon: false);
                    break;
            }
            if (rule is not null)
                rules.Add(rule);
        }
        return rules;
    }

    // §5.5.2.
    private CssAtRule? ConsumeAtRule(bool nested)
    {
        int start = _index;
        string name = AsciiLower(_tokens[_index++].Value);
        var prelude = new List<CssComponentValue>();
        while (!AtEnd)
        {
            Step();
            CssToken token = Peek;
            if (token.Kind == CssTokenKind.Semicolon)
            {
                _index++;
                break;
            }
            if (token.Kind == CssTokenKind.CloseBrace)
            {
                if (nested)
                    break;
                prelude.Add(token);
                _index++;
                continue;
            }
            if (token.Kind == CssTokenKind.OpenBrace)
            {
                if (!EnterRuleBlock())
                    return null;
                (IReadOnlyList<CssDeclaration> declarations, IReadOnlyList<CssRule> rules) = ConsumeBlock();
                return new CssAtRule(name, prelude, hasBlock: true, declarations, rules, _stream.PositionOf(start));
            }
            prelude.Add(ConsumeComponentValue());
        }
        return ReserveRule() ? new CssAtRule(name, prelude, hasBlock: false, [], [], _stream.PositionOf(start)) : null;
    }

    // §5.5.3.
    private CssStyleRule? ConsumeQualifiedRule(bool nested, bool stopAtSemicolon)
    {
        int start = _index;
        var prelude = new List<CssComponentValue>();
        while (!AtEnd)
        {
            Step();
            CssToken token = Peek;
            if (stopAtSemicolon && token.Kind == CssTokenKind.Semicolon)
                return null;
            if (token.Kind == CssTokenKind.CloseBrace)
            {
                if (nested)
                    return null;
                prelude.Add(token);
                _index++;
                continue;
            }
            if (token.Kind == CssTokenKind.OpenBrace)
            {
                if (StartsLikeCustomProperty(prelude))
                {
                    if (nested)
                        ConsumeBadDeclarationRemnants();
                    else
                        SkipBlock();
                    return null;
                }
                if (!EnterRuleBlock())
                    return null;
                (IReadOnlyList<CssDeclaration> declarations, IReadOnlyList<CssRule> rules) = ConsumeBlock();
                return new CssStyleRule(prelude, declarations, rules, _stream.PositionOf(start));
            }
            prelude.Add(ConsumeComponentValue());
        }
        return null;
    }

    // At a rule's opening brace: false, with the block skipped or the parse stopped, when a cap leaves the rule out.
    private bool EnterRuleBlock()
    {
        if (_depth >= _limits.MaxNesting)
        {
            _hits |= CssLimitHits.Nesting;
            SkipBlock();
            return false;
        }
        return ReserveRule();
    }

    private bool ReserveRule()
    {
        if (_rules >= _limits.MaxRules)
        {
            _hits |= CssLimitHits.Rules;
            _stopped = true;
            return false;
        }
        _rules++;
        return true;
    }

    // §5.5.5 and §5.5.4: the opening brace is next; the first run of declarations becomes the rule's own, later runs
    // nested declarations rules.
    private (IReadOnlyList<CssDeclaration> Declarations, IReadOnlyList<CssRule> Rules) ConsumeBlock()
    {
        _index++;
        _depth++;
        IReadOnlyList<CssDeclaration> leading = [];
        var rules = new List<CssRule>();
        var pending = new List<CssDeclaration>();
        bool started = false;

        void Flush()
        {
            if (pending.Count == 0)
                return;
            if (!started)
            {
                leading = pending;
                started = true;
            }
            else if (ReserveRule())
            {
                rules.Add(new CssNestedDeclarations(pending, pending[0].Position));
            }
            pending = [];
        }

        void Add(CssRule rule)
        {
            Flush();
            started = true;
            rules.Add(rule);
        }

        while (!_stopped && !AtEnd)
        {
            Step();
            CssToken token = Peek;
            if (token.Kind == CssTokenKind.CloseBrace)
                break;
            if (token.Kind is CssTokenKind.Whitespace or CssTokenKind.Semicolon)
            {
                _index++;
                continue;
            }
            if (token.Kind == CssTokenKind.AtKeyword)
            {
                Flush();
                CssAtRule? atRule = ConsumeAtRule(nested: true);
                if (atRule is not null)
                    Add(atRule);
                continue;
            }
            int mark = _index;
            CssDeclaration? declaration = ConsumeDeclaration();
            if (declaration is not null)
            {
                pending.Add(declaration);
                continue;
            }
            _index = mark;
            CssStyleRule? rule = ConsumeQualifiedRule(nested: true, stopAtSemicolon: true);
            if (rule is not null)
                Add(rule);
        }
        Flush();
        if (!AtEnd && Peek.Kind == CssTokenKind.CloseBrace)
            _index++;
        _depth--;
        return (leading, rules);
    }

    // §5.5.6 inside a block: null when the input is not a declaration, so the caller reads it again as a rule.
    private CssDeclaration? ConsumeDeclaration()
    {
        int start = _index;
        CssToken nameToken = Peek;
        if (nameToken.Kind != CssTokenKind.Ident)
            return null;
        _index++;
        SkipWhitespace();
        if (AtEnd || Peek.Kind != CssTokenKind.Colon)
            return null;
        _index++;
        SkipWhitespace();

        bool custom = nameToken.Value.StartsWith("--", StringComparison.Ordinal);
        var value = new List<CssComponentValue>();
        bool sawBrace = false;
        bool sawOther = false;
        while (!AtEnd)
        {
            Step();
            CssToken token = Peek;
            if (token.Kind is CssTokenKind.Semicolon or CssTokenKind.CloseBrace)
                break;
            if (!custom)
            {
                // A {}-block may only be the whole value of a property. One after anything else fails at once, so
                // `a:hover { … }` is read again as a rule without reading its block twice.
                if (token.Kind == CssTokenKind.OpenBrace)
                {
                    // Only a block that is the whole value is built; any other one fails before its contents are
                    // read, since the rule read next reads them again (once per enclosing block, otherwise).
                    if (sawBrace || sawOther || !OnlyImportantFollows(_stream.EndOf(_index)))
                        return null;
                    sawBrace = true;
                }
                else if (token.Kind != CssTokenKind.Whitespace)
                {
                    sawOther = true;
                }
            }
            value.Add(ConsumeComponentValue());
        }

        bool important = RemoveImportant(value);
        while (value.Count > 0 && value[^1] is CssToken { Kind: CssTokenKind.Whitespace })
            value.RemoveAt(value.Count - 1);
        if (
            !custom
            && sawBrace
            && value.Exists(v => v is not CssSimpleBlock { Opening: CssTokenKind.OpenBrace } && !IsWhitespace(v))
        )
            return null;

        string name = custom ? nameToken.Value : AsciiLower(nameToken.Value);
        return new CssDeclaration(name, value, important, _stream.PositionOf(start));
    }

    // Whether the tokens from index to the declaration's end are whitespace with at most one `!important`.
    private bool OnlyImportantFollows(int index)
    {
        index = SkipWhitespaceFrom(index);
        if (index < _tokens.Count && _tokens[index] is { Kind: CssTokenKind.Delim, Value: "!" })
        {
            index = SkipWhitespaceFrom(index + 1);
            if (
                index >= _tokens.Count
                || _tokens[index] is not { Kind: CssTokenKind.Ident } ident
                || !ident.Value.Equals("important", StringComparison.OrdinalIgnoreCase)
            )
                return false;
            index = SkipWhitespaceFrom(index + 1);
        }
        return index >= _tokens.Count || _tokens[index].Kind is CssTokenKind.Semicolon or CssTokenKind.CloseBrace;
    }

    private int SkipWhitespaceFrom(int index)
    {
        while (index < _tokens.Count && _tokens[index].Kind == CssTokenKind.Whitespace)
            index++;
        return index;
    }

    internal static bool RemoveImportant(List<CssComponentValue> value)
    {
        int last = LastNonWhitespace(value, value.Count - 1);
        if (last < 0 || value[last] is not CssToken { Kind: CssTokenKind.Ident } ident)
            return false;
        if (!ident.Value.Equals("important", StringComparison.OrdinalIgnoreCase))
            return false;
        int bang = LastNonWhitespace(value, last - 1);
        if (bang < 0 || value[bang] is not CssToken { Kind: CssTokenKind.Delim, Value: "!" })
            return false;
        value.RemoveRange(bang, value.Count - bang);
        return true;
    }

    private static int LastNonWhitespace(List<CssComponentValue> value, int from)
    {
        int i = from;
        while (i >= 0 && IsWhitespace(value[i]))
            i--;
        return i;
    }

    private static bool IsWhitespace(CssComponentValue value) => value is CssToken { Kind: CssTokenKind.Whitespace };

    // §5.5.3's test that keeps `--x: {…}` from being read as a rule.
    private static bool StartsLikeCustomProperty(List<CssComponentValue> prelude)
    {
        int i = 0;
        while (i < prelude.Count && IsWhitespace(prelude[i]))
            i++;
        if (i >= prelude.Count || prelude[i] is not CssToken { Kind: CssTokenKind.Ident } ident)
            return false;
        if (!ident.Value.StartsWith("--", StringComparison.Ordinal))
            return false;
        i++;
        while (i < prelude.Count && IsWhitespace(prelude[i]))
            i++;
        return i < prelude.Count && prelude[i] is CssToken { Kind: CssTokenKind.Colon };
    }

    // §5.5.7, nested: up to and including the next semicolon, or up to the closing brace of the enclosing block.
    private void ConsumeBadDeclarationRemnants()
    {
        while (!AtEnd)
        {
            Step();
            CssTokenKind kind = Peek.Kind;
            if (kind == CssTokenKind.Semicolon)
            {
                _index++;
                return;
            }
            if (kind == CssTokenKind.CloseBrace)
                return;
            SkipComponentValue();
        }
    }

    // §5.5.8.
    private CssComponentValue ConsumeComponentValue()
    {
        Step();
        CssToken token = _tokens[_index++];
        return token.Kind switch
        {
            CssTokenKind.OpenParenthesis or CssTokenKind.OpenBracket or CssTokenKind.OpenBrace => new CssSimpleBlock(
                token.Kind,
                ConsumeUntil(Closing(token.Kind))
            ),
            CssTokenKind.Function => new CssFunction(token.Value, ConsumeUntil(CssTokenKind.CloseParenthesis)),
            _ => token,
        };
    }

    // §5.5.9 and §5.5.10 after the opening token: a block past the nesting cap keeps no contents.
    private List<CssComponentValue> ConsumeUntil(CssTokenKind closing)
    {
        if (_depth >= _limits.MaxNesting)
        {
            _hits |= CssLimitHits.Nesting;
            SkipUntil(closing);
            return [];
        }
        _depth++;
        var contents = new List<CssComponentValue>();
        while (!AtEnd)
        {
            Step();
            if (Peek.Kind == closing)
            {
                _index++;
                break;
            }
            contents.Add(ConsumeComponentValue());
        }
        _depth--;
        return contents;
    }

    private void SkipComponentValue()
    {
        CssTokenKind kind = _tokens[_index++].Kind;
        CssTokenKind? closing = Opens(kind);
        if (closing is { } close)
            SkipUntil(close);
    }

    // The opening brace is next.
    private void SkipBlock()
    {
        _index++;
        SkipUntil(CssTokenKind.CloseBrace);
    }

    // Without recursion, so input nested past any cap is skipped in constant stack.
    private void SkipUntil(CssTokenKind closing)
    {
        var expected = new Stack<CssTokenKind>();
        expected.Push(closing);
        while (!AtEnd && expected.Count > 0)
        {
            Step();
            CssTokenKind kind = _tokens[_index++].Kind;
            if (kind == expected.Peek())
                expected.Pop();
            else if (Opens(kind) is { } inner)
                expected.Push(inner);
        }
    }

    private void SkipWhitespace()
    {
        while (!AtEnd && Peek.Kind == CssTokenKind.Whitespace)
            _index++;
    }

    private static CssTokenKind? Opens(CssTokenKind kind) =>
        kind switch
        {
            CssTokenKind.OpenParenthesis or CssTokenKind.Function => CssTokenKind.CloseParenthesis,
            CssTokenKind.OpenBracket => CssTokenKind.CloseBracket,
            CssTokenKind.OpenBrace => CssTokenKind.CloseBrace,
            _ => null,
        };

    private static CssTokenKind Closing(CssTokenKind opening) => Opens(opening)!.Value;

    private static string AsciiLower(string value)
    {
        foreach (char c in value)
        {
            if (char.IsAsciiLetterUpper(c))
                return string.Create(
                    value.Length,
                    value,
                    (span, source) =>
                    {
                        for (int i = 0; i < source.Length; i++)
                            span[i] = char.IsAsciiLetterUpper(source[i]) ? (char)(source[i] | 0x20) : source[i];
                    }
                );
        }
        return value;
    }
}
