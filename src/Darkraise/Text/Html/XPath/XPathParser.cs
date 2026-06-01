using Darkraise.Text.Html.XPath.Expressions;

namespace Darkraise.Text.Html.XPath;

/// <summary>
/// A recursive-descent parser for XPath 1.0 expressions.
/// </summary>
/// <remarks>
/// <para>
/// The parser accepts a flat token sequence produced by <see cref="XPathLexer"/> and builds
/// an abstract syntax tree (AST) composed of <see cref="XPathExpression"/> subclasses.
/// </para>
/// <para>
/// Grammar (subset of XPath 1.0 — https://www.w3.org/TR/xpath-10/#NT-Expr):
/// </para>
/// <code>
/// Expr               ::= OrExpr
/// OrExpr             ::= AndExpr ( 'or' AndExpr )*
/// AndExpr            ::= EqualityExpr ( 'and' EqualityExpr )*
/// EqualityExpr       ::= RelationalExpr ( ('=' | '!=') RelationalExpr )*
/// RelationalExpr     ::= AdditiveExpr ( ('&lt;' | '&lt;=' | '&gt;' | '&gt;=') AdditiveExpr )*
/// AdditiveExpr       ::= MultiplicativeExpr ( ('+' | '-') MultiplicativeExpr )*
/// MultiplicativeExpr ::= UnaryExpr ( ('*' | 'div' | 'mod') UnaryExpr )*
/// UnaryExpr          ::= '-' UnaryExpr | UnionExpr
/// UnionExpr          ::= PathExpr ( '|' PathExpr )*
/// PathExpr           ::= LocationPath | FilterExpr ( ('/' | '//') RelativeLocationPath )?
/// FilterExpr         ::= PrimaryExpr Predicate*
/// PrimaryExpr        ::= '$' Name | '(' Expr ')' | StringLiteral | NumberLiteral | FunctionCall
/// FunctionCall       ::= Name '(' ( Expr ( ',' Expr )* )? ')'
/// LocationPath       ::= RelativeLocationPath | AbsoluteLocationPath
/// AbsoluteLocationPath ::= '/' RelativeLocationPath? | '//' RelativeLocationPath
/// RelativeLocationPath ::= Step ( ('/' | '//') Step )*
/// Step               ::= AxisSpecifier NodeTest Predicate* | AbbreviatedStep
/// AbbreviatedStep    ::= '.' | '..'
/// AxisSpecifier      ::= AxisName '::' | '@' | (implicit child::)
/// NodeTest           ::= NameTest | NodeType '(' ')' | 'processing-instruction' '(' StringLiteral? ')'
/// NameTest           ::= '*' | Name
/// Predicate          ::= '[' Expr ']'
/// </code>
/// <para>
/// Abbreviated syntax is desugared into canonical form during parsing:
/// </para>
/// <list type="bullet">
///   <item><description><c>.</c> becomes <c>self::node()</c></description></item>
///   <item><description><c>..</c> becomes <c>parent::node()</c></description></item>
///   <item><description><c>//</c> inserts an interleaved <c>descendant-or-self::node()</c> step</description></item>
///   <item><description><c>@attr</c> becomes <c>attribute::attr</c></description></item>
///   <item><description>bare <c>name</c> becomes <c>child::name</c></description></item>
/// </list>
/// </remarks>
internal sealed class XPathParser
{
    // -------------------------------------------------------------------------
    // State
    // -------------------------------------------------------------------------

    private readonly IReadOnlyList<XPathToken> _tokens;
    private int _index;

    // -------------------------------------------------------------------------
    // Construction
    // -------------------------------------------------------------------------

    private XPathParser(IReadOnlyList<XPathToken> tokens)
    {
        _tokens = tokens;
        _index = 0;
    }

    // -------------------------------------------------------------------------
    // Public entry point
    // -------------------------------------------------------------------------

    /// <summary>
    /// Parses the given XPath 1.0 expression string and returns the root AST node.
    /// </summary>
    /// <param name="expression">
    /// The XPath expression to parse. Must not be <see langword="null"/>.
    /// </param>
    /// <returns>
    /// An <see cref="XPathExpression"/> that is the root of the parsed AST.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="expression"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="XPathParseException">
    /// Thrown when the expression cannot be parsed because it violates the XPath 1.0 grammar
    /// or contains an unexpected token.
    /// </exception>
    internal static XPathExpression Parse(string expression)
    {
        if (expression is null)
        {
            throw new ArgumentNullException(nameof(expression));
        }

        var lexer = new XPathLexer(expression);
        var tokens = lexer.Tokenize();
        var parser = new XPathParser(tokens);
        var result = parser.ParseExpr();
        parser.ExpectEndOfInput();
        return result;
    }

    // -------------------------------------------------------------------------
    // Expr  ->  OrExpr
    // -------------------------------------------------------------------------

    private XPathExpression ParseExpr() => ParseOrExpr();

    // -------------------------------------------------------------------------
    // OrExpr  ->  AndExpr ( 'or' AndExpr )*
    // -------------------------------------------------------------------------

    private XPathExpression ParseOrExpr()
    {
        var left = ParseAndExpr();

        while (Current.Type is XPathTokenType.Or)
        {
            Advance();
            var right = ParseAndExpr();
            left = new BinaryExpression(left, BinaryOperator.Or, right);
        }

        return left;
    }

    // -------------------------------------------------------------------------
    // AndExpr  ->  EqualityExpr ( 'and' EqualityExpr )*
    // -------------------------------------------------------------------------

    private XPathExpression ParseAndExpr()
    {
        var left = ParseEqualityExpr();

        while (Current.Type is XPathTokenType.And)
        {
            Advance();
            var right = ParseEqualityExpr();
            left = new BinaryExpression(left, BinaryOperator.And, right);
        }

        return left;
    }

    // -------------------------------------------------------------------------
    // EqualityExpr  ->  RelationalExpr ( ('=' | '!=') RelationalExpr )*
    // -------------------------------------------------------------------------

    private XPathExpression ParseEqualityExpr()
    {
        var left = ParseRelationalExpr();

        while (Current.Type is XPathTokenType.Equals or XPathTokenType.NotEquals)
        {
            var op = Current.Type is XPathTokenType.Equals ? BinaryOperator.Equal : BinaryOperator.NotEqual;

            Advance();
            var right = ParseRelationalExpr();
            left = new BinaryExpression(left, op, right);
        }

        return left;
    }

    // -------------------------------------------------------------------------
    // RelationalExpr  ->  AdditiveExpr ( ('<' | '<=' | '>' | '>=') AdditiveExpr )*
    // -------------------------------------------------------------------------

    private XPathExpression ParseRelationalExpr()
    {
        var left = ParseAdditiveExpr();

        while (
            Current.Type
                is XPathTokenType.LessThan
                    or XPathTokenType.LessThanOrEqual
                    or XPathTokenType.GreaterThan
                    or XPathTokenType.GreaterThanOrEqual
        )
        {
            var op = Current.Type switch
            {
                XPathTokenType.LessThan => BinaryOperator.LessThan,
                XPathTokenType.LessThanOrEqual => BinaryOperator.LessThanOrEqual,
                XPathTokenType.GreaterThan => BinaryOperator.GreaterThan,
                _ => BinaryOperator.GreaterThanOrEqual,
            };

            Advance();
            var right = ParseAdditiveExpr();
            left = new BinaryExpression(left, op, right);
        }

        return left;
    }

    // -------------------------------------------------------------------------
    // AdditiveExpr  ->  MultiplicativeExpr ( ('+' | '-') MultiplicativeExpr )*
    // -------------------------------------------------------------------------

    private XPathExpression ParseAdditiveExpr()
    {
        var left = ParseMultiplicativeExpr();

        while (Current.Type is XPathTokenType.Plus or XPathTokenType.Minus)
        {
            var op = Current.Type is XPathTokenType.Plus ? BinaryOperator.Add : BinaryOperator.Subtract;

            Advance();
            var right = ParseMultiplicativeExpr();
            left = new BinaryExpression(left, op, right);
        }

        return left;
    }

    // -------------------------------------------------------------------------
    // MultiplicativeExpr  ->  UnaryExpr ( ('*' | 'div' | 'mod') UnaryExpr )*
    //
    // Note: '*' is only a multiply operator here when it follows a complete expression
    // (i.e. it cannot begin a new path step). The disambiguation is handled by
    // IsMultiplicativeOperator() which always returns true for Star at this level;
    // the grammar structure ensures that UnaryExpr cannot start with Star in an
    // arithmetic context because the location-path branch is entered first.
    // -------------------------------------------------------------------------

    private XPathExpression ParseMultiplicativeExpr()
    {
        var left = ParseUnaryExpr();

        while (IsMultiplicativeOperator())
        {
            var op = Current.Type switch
            {
                XPathTokenType.Star => BinaryOperator.Multiply,
                XPathTokenType.Div => BinaryOperator.Divide,
                _ => BinaryOperator.Modulo,
            };

            Advance();
            var right = ParseUnaryExpr();
            left = new BinaryExpression(left, op, right);
        }

        return left;
    }

    // -------------------------------------------------------------------------
    // UnaryExpr  ->  '-' UnaryExpr | UnionExpr
    // -------------------------------------------------------------------------

    private XPathExpression ParseUnaryExpr()
    {
        if (Current.Type is not XPathTokenType.Minus)
        {
            return ParseUnionExpr();
        }

        Advance();
        var operand = ParseUnaryExpr();
        return new UnaryExpression(operand);
    }

    // -------------------------------------------------------------------------
    // UnionExpr  ->  PathExpr ( '|' PathExpr )*
    // -------------------------------------------------------------------------

    private XPathExpression ParseUnionExpr()
    {
        var left = ParsePathExpr();

        while (Current.Type is XPathTokenType.Pipe)
        {
            Advance();
            var right = ParsePathExpr();
            left = new UnionExpression(left, right);
        }

        return left;
    }

    // -------------------------------------------------------------------------
    // PathExpr  ->  LocationPath
    //             | FilterExpr
    //             | FilterExpr '/' RelativeLocationPath
    //             | FilterExpr '//' RelativeLocationPath
    //
    // Disambiguation rules:
    //   A PathExpr routes to LocationPath when the current token is any of:
    //     '/'  '//'  '.'  '..'  '@'
    //     a '*' (wildcard — not multiply because no preceding expression)
    //     a Name followed by '::'  (explicit axis specifier)
    //     a Name NOT followed by '(' (node name in path, not function call)
    //   Otherwise it routes to FilterExpr.
    // -------------------------------------------------------------------------

    private XPathExpression ParsePathExpr()
    {
        // Absolute location paths always start with '/' or '//'.
        if (Current.Type is XPathTokenType.Slash or XPathTokenType.DoubleSlash)
        {
            return ParseAbsoluteLocationPath();
        }

        // Abbreviated self/parent steps.
        if (Current.Type is XPathTokenType.Dot or XPathTokenType.DoubleDot)
        {
            return ParseRelativeLocationPath();
        }

        // Abbreviated attribute axis shorthand '@'.
        if (Current.Type is XPathTokenType.At)
        {
            return ParseRelativeLocationPath();
        }

        // '*' at the start of a path expression is always a wildcard, not multiply.
        if (Current.Type is XPathTokenType.Star)
        {
            return ParseRelativeLocationPath();
        }

        // Name token: decide between location path and filter/function call.
        if (Current.Type is XPathTokenType.Name or XPathTokenType.Div)
        {
            // Explicit axis:  name followed by '::'
            if (Peek(1).Type is XPathTokenType.DoubleColon)
            {
                return ParseRelativeLocationPath();
            }

            // Name not followed by '(' is a node name in a path.
            if (Peek(1).Type is not XPathTokenType.LeftParen)
            {
                return ParseRelativeLocationPath();
            }

            // Name followed by '(' could be:
            //   - A node-type test: node(), text(), comment(), processing-instruction()
            //   - A function call used as a filter expression
            // Node-type tests appearing as the sole step of a path are also location paths.
            if (IsNodeTypeName(Current.Value))
            {
                return ParseRelativeLocationPath();
            }

            // Anything else (real function call) is a FilterExpr.
        }

        // Parse as FilterExpr, then optionally continue with a path.
        return ParseFilterExprWithPathContinuation();
    }

    // -------------------------------------------------------------------------
    // FilterExpr  ->  PrimaryExpr Predicate*
    // Optionally followed by '/' or '//' and a RelativeLocationPath.
    // -------------------------------------------------------------------------

    private XPathExpression ParseFilterExprWithPathContinuation()
    {
        var primary = ParsePrimaryExpr();
        var predicates = ParsePredicates();

        XPathExpression filterResult = predicates.Count > 0 ? new PathExpression(primary, predicates) : primary;

        // Continue with '/' or '//' path separator.
        if (Current.Type is not (XPathTokenType.Slash or XPathTokenType.DoubleSlash))
        {
            return filterResult;
        }

        // Build the path steps that follow the filter.
        var steps = new List<LocationStep>();

        if (Current.Type is XPathTokenType.DoubleSlash)
        {
            // '//' expands to descendant-or-self::node() step.
            Advance();
            steps.Add(LocationStep.WithoutPredicates(XPathAxis.DescendantOrSelf, NodeTest.AnyNode));
        }
        else
        {
            Advance(); // consume '/'
        }

        steps.AddRange(ParseRelativeLocationPathSteps());

        // Wrap: PathExpression(filterResult, steps-as-location-path-predicates) is not the right
        // model.  Instead we produce a LocationPath rooted at the filter result.  The cleanest
        // representation that the existing AST supports is a PathExpression whose inner expression
        // is the filter, with the continuation wrapped as a relative LocationPath predicate list.
        // We represent this as a PathExpression that filters the continuation location path.
        var continuation = new LocationPath(isAbsolute: false, steps);
        return new PathExpression(filterResult, [continuation]);
    }

    // -------------------------------------------------------------------------
    // PrimaryExpr  ->  '$' Name
    //               |  '(' Expr ')'
    //               |  StringLiteral
    //               |  NumberLiteral
    //               |  FunctionCall
    // -------------------------------------------------------------------------

    private XPathExpression ParsePrimaryExpr()
    {
        return Current.Type switch
        {
            XPathTokenType.Dollar => ParseVariableReference(),
            XPathTokenType.LeftParen => ParseParenthesisedExpr(),
            XPathTokenType.StringLiteral => ParseStringLiteral(),
            XPathTokenType.NumberLiteral => ParseNumberLiteral(),
            XPathTokenType.Name or XPathTokenType.Div or XPathTokenType.Mod => ParseFunctionCall(),
            _ => throw ParseError(
                $"Unexpected token '{Current.Value}' ({Current.Type}) where a primary expression was expected."
            ),
        };
    }

    // -------------------------------------------------------------------------
    // VariableReference  ->  '$' Name
    // -------------------------------------------------------------------------

    private VariableReference ParseVariableReference()
    {
        Expect(XPathTokenType.Dollar);
        var name = ExpectName("variable name after '$'");
        return new VariableReference(name);
    }

    // -------------------------------------------------------------------------
    // Parenthesised expression  ->  '(' Expr ')'
    // -------------------------------------------------------------------------

    private XPathExpression ParseParenthesisedExpr()
    {
        Expect(XPathTokenType.LeftParen);
        var inner = ParseExpr();
        Expect(XPathTokenType.RightParen, "closing ')' after parenthesised expression");
        return inner;
    }

    // -------------------------------------------------------------------------
    // String literal
    // -------------------------------------------------------------------------

    private LiteralExpression ParseStringLiteral()
    {
        var token = Current;
        Expect(XPathTokenType.StringLiteral);
        return new LiteralExpression(token.Value);
    }

    // -------------------------------------------------------------------------
    // Number literal
    // -------------------------------------------------------------------------

    private LiteralExpression ParseNumberLiteral()
    {
        var token = Current;
        Expect(XPathTokenType.NumberLiteral);

        if (
            !double.TryParse(
                token.Value,
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number
            )
        )
        {
            throw ParseError($"Invalid numeric literal '{token.Value}'.", token.Position);
        }

        return new LiteralExpression(number);
    }

    // -------------------------------------------------------------------------
    // FunctionCall  ->  Name '(' ( Expr ( ',' Expr )* )? ')'
    // -------------------------------------------------------------------------

    private FunctionCallExpression ParseFunctionCall()
    {
        var name = Current.Value;
        Advance(); // consume the function name

        Expect(XPathTokenType.LeftParen, $"'(' after function name '{name}'");

        var arguments = new List<XPathExpression>();

        if (Current.Type is not XPathTokenType.RightParen)
        {
            arguments.Add(ParseExpr());

            while (Current.Type is XPathTokenType.Comma)
            {
                Advance();
                arguments.Add(ParseExpr());
            }
        }

        Expect(XPathTokenType.RightParen, $"closing ')' in call to '{name}'");

        return new FunctionCallExpression(name, arguments);
    }

    // -------------------------------------------------------------------------
    // AbsoluteLocationPath  ->  '/' RelativeLocationPath?
    //                         | '//' RelativeLocationPath
    // -------------------------------------------------------------------------

    private LocationPath ParseAbsoluteLocationPath()
    {
        var steps = new List<LocationStep>();

        if (Current.Type is XPathTokenType.DoubleSlash)
        {
            // '//' at the start expands to: root / descendant-or-self::node() / …
            Advance();
            steps.Add(LocationStep.WithoutPredicates(XPathAxis.DescendantOrSelf, NodeTest.AnyNode));
            steps.AddRange(ParseRelativeLocationPathSteps());
        }
        else
        {
            Expect(XPathTokenType.Slash);

            // '/' alone selects the document root; optionally followed by a relative path.
            if (CanBeginStep())
            {
                steps.AddRange(ParseRelativeLocationPathSteps());
            }
        }

        return new LocationPath(isAbsolute: true, steps);
    }

    // -------------------------------------------------------------------------
    // RelativeLocationPath  ->  Step ( ('/' | '//') Step )*
    // -------------------------------------------------------------------------

    private LocationPath ParseRelativeLocationPath()
    {
        var steps = ParseRelativeLocationPathSteps();
        return new LocationPath(isAbsolute: false, steps);
    }

    private IReadOnlyList<LocationStep> ParseRelativeLocationPathSteps()
    {
        var steps = new List<LocationStep>();
        steps.Add(ParseStep());

        while (Current.Type is XPathTokenType.Slash or XPathTokenType.DoubleSlash)
        {
            if (Current.Type is XPathTokenType.DoubleSlash)
            {
                // '//' is shorthand for '/descendant-or-self::node()/'
                Advance();
                steps.Add(LocationStep.WithoutPredicates(XPathAxis.DescendantOrSelf, NodeTest.AnyNode));
            }
            else
            {
                Advance(); // consume '/'
            }

            steps.Add(ParseStep());
        }

        return steps;
    }

    // -------------------------------------------------------------------------
    // Step  ->  AxisSpecifier NodeTest Predicate*
    //         | AbbreviatedStep
    //
    // AbbreviatedStep  ->  '.'  |  '..'
    // -------------------------------------------------------------------------

    private LocationStep ParseStep()
    {
        // '.' — self::node()
        if (Current.Type is XPathTokenType.Dot)
        {
            Advance();
            return new LocationStep(XPathAxis.Self, NodeTest.AnyNode, []);
        }

        // '..' — parent::node()
        if (Current.Type is XPathTokenType.DoubleDot)
        {
            Advance();
            return new LocationStep(XPathAxis.Parent, NodeTest.AnyNode, []);
        }

        // '@' — attribute:: axis
        if (Current.Type is XPathTokenType.At)
        {
            Advance();
            var nodeTest = ParseNameOrWildcardNodeTest();
            var predicates = ParsePredicates();
            return new LocationStep(XPathAxis.Attribute, nodeTest, predicates);
        }

        // '*' — wildcard on the default child axis
        if (Current.Type is XPathTokenType.Star)
        {
            Advance();
            var predicates = ParsePredicates();
            return new LocationStep(XPathAxis.Child, NodeTest.Wildcard, predicates);
        }

        // Name or keyword that begins a named step (axis:: or name-test or node-type-test)
        if (Current.Type is XPathTokenType.Name or XPathTokenType.Div)
        {
            return ParseNamedStep();
        }

        throw ParseError($"Unexpected token '{Current.Value}' ({Current.Type}) where a location step was expected.");
    }

    // -------------------------------------------------------------------------
    // Named step disambiguation:
    //   Name '::' NodeTest Predicate*   — explicit axis
    //   Name '(' ... ')'  Predicate*   — node-type test on implicit child::
    //   Name Predicate*                — name test on implicit child::
    // -------------------------------------------------------------------------

    private LocationStep ParseNamedStep()
    {
        var name = Current.Value;
        var namePos = Current.Position;
        Advance();

        // Explicit axis specifier: name '::'
        if (Current.Type is XPathTokenType.DoubleColon)
        {
            Advance();

            if (!XPathAxisExtensions.TryParseAxis(name, out var axis))
            {
                throw ParseError(
                    $"'{name}' is not a recognised XPath axis name. "
                        + "Valid axes are: ancestor, ancestor-or-self, attribute, child, descendant, "
                        + "descendant-or-self, following, following-sibling, namespace, parent, "
                        + "preceding, preceding-sibling, self.",
                    namePos
                );
            }

            var nodeTest = ParseNodeTest(axis);
            var predicates = ParsePredicates();
            return new LocationStep(axis, nodeTest, predicates);
        }

        // Node-type test: node(), text(), comment(), processing-instruction()
        if (Current.Type is XPathTokenType.LeftParen)
        {
            var typeTest = ParseNodeTypeTest(name, namePos);
            var predicates = ParsePredicates();
            return new LocationStep(XPathAxis.Child, typeTest, predicates);
        }

        // Plain name — implicit child:: axis with a name test.
        var nameNodeTest = new NodeTest(NodeTestKind.Name, name);
        var namePredicates = ParsePredicates();
        return new LocationStep(XPathAxis.Child, nameNodeTest, namePredicates);
    }

    // -------------------------------------------------------------------------
    // NodeTest  ->  '*' | Name | NodeType '(' ')' | 'processing-instruction' '(' StringLiteral? ')'
    // -------------------------------------------------------------------------

    private NodeTest ParseNodeTest(XPathAxis axis)
    {
        // Wildcard '*'
        if (Current.Type is XPathTokenType.Star)
        {
            Advance();
            return NodeTest.Wildcard;
        }

        // Name or node-type test keyword
        // Note: 'div' and 'mod' are valid element names but are lexed as operator tokens.
        // In node-test context, they should be treated as names.
        if (
            Current.Type
            is XPathTokenType.Name
                or XPathTokenType.Div
                or XPathTokenType.Mod
                or XPathTokenType.And
                or XPathTokenType.Or
        )
        {
            var name = Current.Value;
            var namePos = Current.Position;
            Advance();

            if (Current.Type is XPathTokenType.LeftParen)
            {
                return ParseNodeTypeTest(name, namePos);
            }

            return new NodeTest(NodeTestKind.Name, name);
        }

        _ = axis; // axis value is available if context-specific error messages are ever needed
        throw ParseError(
            $"Expected a node test (element name, '*', or type test such as 'node()') "
                + $"but found '{Current.Value}' ({Current.Type})."
        );
    }

    // -------------------------------------------------------------------------
    // Parses a node-type test after consuming the name and seeing '('.
    // name must be: node | text | comment | processing-instruction
    // -------------------------------------------------------------------------

    private NodeTest ParseNodeTypeTest(string name, int namePos)
    {
        Expect(XPathTokenType.LeftParen, $"'(' after node-type test name '{name}'");

        switch (name)
        {
            case "node":
                Expect(XPathTokenType.RightParen, "closing ')' after 'node('");
                return NodeTest.AnyNode;

            case "text":
                Expect(XPathTokenType.RightParen, "closing ')' after 'text('");
                return NodeTest.TextNode;

            case "comment":
                Expect(XPathTokenType.RightParen, "closing ')' after 'comment('");
                return NodeTest.CommentNode;

            case "processing-instruction":
            {
                string? target = null;

                if (Current.Type is XPathTokenType.StringLiteral)
                {
                    target = Current.Value;
                    Advance();
                }

                Expect(XPathTokenType.RightParen, "closing ')' after 'processing-instruction('");
                return NodeTest.ForProcessingInstruction(target);
            }

            default:
                throw ParseError(
                    $"'{name}' is not a valid node-type test name. "
                        + "Expected one of: node, text, comment, processing-instruction.",
                    namePos
                );
        }
    }

    // -------------------------------------------------------------------------
    // NameOrWildcardNodeTest — used after '@' where only a name or '*' is valid.
    // -------------------------------------------------------------------------

    private NodeTest ParseNameOrWildcardNodeTest()
    {
        if (Current.Type is XPathTokenType.Star)
        {
            Advance();
            return NodeTest.Wildcard;
        }

        // A keyword such as 'div' or 'mod' can be a valid attribute name.
        if (
            Current.Type
            is XPathTokenType.Name
                or XPathTokenType.Div
                or XPathTokenType.Mod
                or XPathTokenType.And
                or XPathTokenType.Or
        )
        {
            var name = Current.Value;
            Advance();
            return new NodeTest(NodeTestKind.Name, name);
        }

        throw ParseError($"Expected an attribute name or '*' after '@' but found '{Current.Value}' ({Current.Type}).");
    }

    // -------------------------------------------------------------------------
    // Predicates  ->  ( '[' Expr ']' )*
    // -------------------------------------------------------------------------

    private IReadOnlyList<XPathExpression> ParsePredicates()
    {
        if (Current.Type is not XPathTokenType.LeftBracket)
        {
            return [];
        }

        var predicates = new List<XPathExpression>();

        while (Current.Type is XPathTokenType.LeftBracket)
        {
            Advance(); // consume '['
            var expr = ParseExpr();
            Expect(XPathTokenType.RightBracket, "closing ']' to end predicate");
            predicates.Add(expr);
        }

        return predicates;
    }

    // -------------------------------------------------------------------------
    // Disambiguation helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns <see langword="true"/> when the current token is a <c>Star</c>, <c>Div</c>, or
    /// <c>Mod</c> that should be treated as a multiplicative operator in an arithmetic expression
    /// rather than as a wildcard or path element.
    /// </summary>
    /// <remarks>
    /// At the <c>MultiplicativeExpr</c> level the left-hand operand has already been parsed,
    /// so <c>*</c> can only be the multiply operator — not a wildcard — at this point.
    /// </remarks>
    private bool IsMultiplicativeOperator()
    {
        return Current.Type is XPathTokenType.Star or XPathTokenType.Div or XPathTokenType.Mod;
    }

    /// <summary>
    /// Returns <see langword="true"/> when the current token can begin a new location step.
    /// Used to determine whether a <c>/</c> starting an absolute path is followed by a
    /// relative sub-path or stands alone as the root node selector.
    /// </summary>
    private bool CanBeginStep()
    {
        return Current.Type switch
        {
            XPathTokenType.Name => true,
            XPathTokenType.Star => true,
            XPathTokenType.At => true,
            XPathTokenType.Dot => true,
            XPathTokenType.DoubleDot => true,
            XPathTokenType.Div => true, // 'div' can be an element name
            _ => false,
        };
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="name"/> is a node-type test keyword
    /// that, when followed by <c>(</c>, introduces a node-type test rather than a function call
    /// that would be evaluated as a filter expression.
    /// </summary>
    private static bool IsNodeTypeName(string name) => name is "node" or "text" or "comment" or "processing-instruction";

    // -------------------------------------------------------------------------
    // Token stream primitives
    // -------------------------------------------------------------------------

    /// <summary>Gets the token at the current read position without consuming it.</summary>
    private XPathToken Current => _tokens[_index];

    /// <summary>
    /// Returns the token at <c>_index + offset</c> without advancing.
    /// When the offset reaches beyond the end of the token list the last
    /// <see cref="XPathTokenType.EndOfInput"/> sentinel is returned.
    /// </summary>
    private XPathToken Peek(int offset)
    {
        var i = _index + offset;
        return i < _tokens.Count ? _tokens[i] : _tokens[^1];
    }

    /// <summary>
    /// Consumes the current token and advances the read position.
    /// Returns the token that was current before advancing.
    /// </summary>
    private XPathToken Advance()
    {
        var token = _tokens[_index];

        if (_index < _tokens.Count - 1)
        {
            _index++;
        }

        return token;
    }

    /// <summary>
    /// Asserts that the current token has type <paramref name="expected"/>, then advances.
    /// </summary>
    /// <param name="expected">The token type that must be present.</param>
    /// <param name="description">
    /// Human-readable description of what was expected, used in the error message.
    /// When <see langword="null"/> the token type name is used.
    /// </param>
    /// <exception cref="XPathParseException">
    /// Thrown when the current token does not match <paramref name="expected"/>.
    /// </exception>
    private void Expect(XPathTokenType expected, string? description = null)
    {
        if (Current.Type != expected)
        {
            var expectedDesc = description ?? expected.ToString();
            throw ParseError($"Expected {expectedDesc} but found '{Current.Value}' ({Current.Type}).");
        }

        Advance();
    }

    /// <summary>
    /// Asserts that the current token is a <see cref="XPathTokenType.Name"/>, consumes it,
    /// and returns its string value.
    /// </summary>
    private string ExpectName(string? description = null)
    {
        if (Current.Type is not XPathTokenType.Name)
        {
            var expectedDesc = description ?? "an identifier";
            throw ParseError($"Expected {expectedDesc} but found '{Current.Value}' ({Current.Type}).");
        }

        var value = Current.Value;
        Advance();
        return value;
    }

    /// <summary>
    /// Verifies that all input tokens have been consumed, i.e. the only remaining token
    /// is the <see cref="XPathTokenType.EndOfInput"/> sentinel.
    /// </summary>
    /// <exception cref="XPathParseException">
    /// Thrown when there are unconsumed tokens remaining.
    /// </exception>
    private void ExpectEndOfInput()
    {
        if (Current.Type is not XPathTokenType.EndOfInput)
        {
            throw ParseError($"Unexpected token '{Current.Value}' ({Current.Type}) after end of expression.");
        }
    }

    // -------------------------------------------------------------------------
    // Error factory
    // -------------------------------------------------------------------------

    /// <summary>
    /// Creates a <see cref="XPathParseException"/> incorporating the given message and
    /// (optionally overridden) source position.
    /// </summary>
    private XPathParseException ParseError(string message, int? position = null)
    {
        var pos = position ?? Current.Position;
        return new XPathParseException($"{message} (at position {pos})", pos);
    }
}
