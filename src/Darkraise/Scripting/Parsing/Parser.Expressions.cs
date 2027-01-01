using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Parsing;

internal sealed partial class Parser
{
    // Expression, the comma operator included. With cover, a `{a = 1}` initializer is left for the caller to take into
    // a pattern or to refuse.
    private Expression ParseExpression(bool cover = false)
    {
        Token start = _token;
        Expression first = ParseAssignment(cover);
        if (_token.Kind != TokenKind.Comma)
            return first;
        List<Expression> expressions = [first];
        while (Eat(TokenKind.Comma))
            expressions.Add(ParseAssignment(cover));
        return Finish(new SequenceExpression(expressions), start);
    }

    private Expression ParseAssignment(bool cover = false)
    {
        Enter();
        Token start = _token;
        if (_function.InGenerator && IsContextual("yield"))
        {
            Expression yield = ParseYield();
            Leave();
            return yield;
        }
        CoverError? outerCover = _coverError;
        _coverError = null;
        Expression left = ParseConditional();
        if (!IsBareArrow(left) && IsAssignmentOperator(_token.Kind))
        {
            TokenKind operatorKind = _token.Kind;
            Expression target;
            if (operatorKind == TokenKind.Assign)
            {
                target = ToAssignmentTarget(left, inPattern: false, forLoop: false);
                _coverError = null;
            }
            else
            {
                if (left is not (Identifier or MemberExpression))
                    throw Error("Invalid left-hand side in assignment", left);
                CheckAssignableIdentifier(left);
                target = left;
            }
            Next();
            Expression value = ParseAssignment();
            left = Finish(
                new AssignmentExpression(CompoundOperator(operatorKind), target, value)
                {
                    Logical = AssignedLogical(operatorKind),
                    IsParenthesized = left is Identifier && left.IsInParentheses,
                },
                start
            );
        }
        if (!cover)
            RefuseCover();
        _coverError = outerCover ?? _coverError;
        Leave();
        return left;
    }

    private YieldExpression ParseYield()
    {
        Token start = _token;
        _function.Yield ??= start.Start;
        Next();
        bool delegates = false;
        Expression? argument = null;
        if (!_token.NewlineBefore)
        {
            delegates = Eat(TokenKind.Star);
            bool ends =
                _token.Kind
                is TokenKind.EndOfInput
                    or TokenKind.Semicolon
                    or TokenKind.RightBrace
                    or TokenKind.RightBracket
                    or TokenKind.RightParen
                    or TokenKind.Colon
                    or TokenKind.Comma
                    or TokenKind.In;
            if (delegates || !ends)
                argument = ParseAssignment();
        }
        return Finish(new YieldExpression(argument, delegates), start);
    }

    // What was read is an expression after all.
    private void RefuseCover()
    {
        if (_coverError is { } error)
            throw Error(error.Message, error.Offset);
    }

    private static bool IsAssignmentOperator(TokenKind kind) =>
        kind is >= TokenKind.Assign and <= TokenKind.QuestionQuestionAssign;

    private static BinaryOperator? CompoundOperator(TokenKind kind) =>
        kind switch
        {
            TokenKind.PlusAssign => BinaryOperator.Add,
            TokenKind.MinusAssign => BinaryOperator.Subtract,
            TokenKind.StarAssign => BinaryOperator.Multiply,
            TokenKind.SlashAssign => BinaryOperator.Divide,
            TokenKind.PercentAssign => BinaryOperator.Remainder,
            TokenKind.StarStarAssign => BinaryOperator.Exponent,
            TokenKind.ShiftLeftAssign => BinaryOperator.ShiftLeft,
            TokenKind.ShiftRightAssign => BinaryOperator.ShiftRight,
            TokenKind.UnsignedShiftRightAssign => BinaryOperator.UnsignedShiftRight,
            TokenKind.AmpAssign => BinaryOperator.BitwiseAnd,
            TokenKind.PipeAssign => BinaryOperator.BitwiseOr,
            TokenKind.CaretAssign => BinaryOperator.BitwiseXor,
            _ => null,
        };

    private static LogicalOperator? AssignedLogical(TokenKind kind) =>
        kind switch
        {
            TokenKind.AmpAmpAssign => LogicalOperator.And,
            TokenKind.PipePipeAssign => LogicalOperator.Or,
            TokenKind.QuestionQuestionAssign => LogicalOperator.Coalesce,
            _ => null,
        };

    // An arrow function not in parentheses ends its expression: it is no operand.
    private static bool IsBareArrow(Expression expression) =>
        expression is FunctionExpression { Function.IsArrow: true } && !expression.IsInParentheses;

    private Expression ParseConditional()
    {
        Token start = _token;
        Expression test = ParseBinary(0);
        if (_token.Kind != TokenKind.Question || IsBareArrow(test))
            return test;
        Next();
        bool allowIn = _allowIn;
        _allowIn = true;
        Expression consequent = ParseAssignment();
        _allowIn = allowIn;
        Expect(TokenKind.Colon);
        Expression alternate = ParseAssignment();
        return Finish(new ConditionalExpression(test, consequent, alternate), start);
    }

    private int Precedence(TokenKind kind) =>
        kind switch
        {
            TokenKind.QuestionQuestion or TokenKind.PipePipe => 1,
            TokenKind.AmpAmp => 2,
            TokenKind.Pipe => 3,
            TokenKind.Caret => 4,
            TokenKind.Amp => 5,
            TokenKind.Equal or TokenKind.NotEqual or TokenKind.StrictEqual or TokenKind.StrictNotEqual => 6,
            TokenKind.Less or TokenKind.Greater or TokenKind.LessEqual or TokenKind.GreaterEqual or TokenKind.Instanceof => 7,
            TokenKind.In => _allowIn ? 7 : 0,
            TokenKind.ShiftLeft or TokenKind.ShiftRight or TokenKind.UnsignedShiftRight => 8,
            TokenKind.Plus or TokenKind.Minus => 9,
            TokenKind.Star or TokenKind.Slash or TokenKind.Percent => 10,
            TokenKind.StarStar => 11,
            _ => 0,
        };

    // Precedence climbing: operators binding tighter than minimum, left to right except the right-associative **.
    private Expression ParseBinary(int minimum)
    {
        Token start = _token;
        Expression left = _token.Kind == TokenKind.PrivateName ? ParsePrivateIn(minimum) : ParseUnary();
        while (!IsBareArrow(left))
        {
            TokenKind kind = _token.Kind;
            int precedence = Precedence(kind);
            if (precedence <= minimum)
                break;
            if (kind == TokenKind.StarStar && left is UnaryExpression or AwaitExpression && !left.IsInParentheses)
                throw Error(
                    "Unary operator used immediately before exponentiation expression. Parenthesis must be used to disambiguate operator precedence",
                    _token.Start
                );
            int operatorStart = _token.Start;
            Next();
            Enter();
            Expression right = ParseBinary(kind == TokenKind.StarStar ? precedence - 1 : precedence);
            Leave();
            CheckOperand(right, operatorStart);
            left = Finish(MakeBinary(kind, left, right), start);
        }
        return left;
    }

    // #x in o, the one expression that starts with a private name.
    private PrivateInExpression ParsePrivateIn(int minimum)
    {
        Token start = _token;
        int precedence = Precedence(TokenKind.In);
        if (precedence <= minimum || PeekToken().Kind != TokenKind.In)
            throw Unexpected(_token);
        Next();
        Identifier name = Finish(new Identifier(start.Value!), start);
        int operatorStart = _token.Start;
        Next();
        Enter();
        Expression target = ParseBinary(precedence);
        Leave();
        CheckOperand(target, operatorStart);
        return Finish(new PrivateInExpression(name, target), start);
    }

    private static Expression MakeBinary(TokenKind kind, Expression left, Expression right)
    {
        if (kind is TokenKind.AmpAmp or TokenKind.PipePipe or TokenKind.QuestionQuestion)
        {
            LogicalOperator op = kind switch
            {
                TokenKind.AmpAmp => LogicalOperator.And,
                TokenKind.PipePipe => LogicalOperator.Or,
                _ => LogicalOperator.Coalesce,
            };
            // ?? does not mix with && or || unless parenthesized.
            if (IsMixedCoalesce(op, left) || IsMixedCoalesce(op, right))
                throw Error("Unexpected token '??'", right);
            return new LogicalExpression(op, left, right);
        }
        BinaryOperator binary = kind switch
        {
            TokenKind.Plus => BinaryOperator.Add,
            TokenKind.Minus => BinaryOperator.Subtract,
            TokenKind.Star => BinaryOperator.Multiply,
            TokenKind.Slash => BinaryOperator.Divide,
            TokenKind.Percent => BinaryOperator.Remainder,
            TokenKind.StarStar => BinaryOperator.Exponent,
            TokenKind.ShiftLeft => BinaryOperator.ShiftLeft,
            TokenKind.ShiftRight => BinaryOperator.ShiftRight,
            TokenKind.UnsignedShiftRight => BinaryOperator.UnsignedShiftRight,
            TokenKind.Amp => BinaryOperator.BitwiseAnd,
            TokenKind.Pipe => BinaryOperator.BitwiseOr,
            TokenKind.Caret => BinaryOperator.BitwiseXor,
            TokenKind.Equal => BinaryOperator.Equal,
            TokenKind.NotEqual => BinaryOperator.NotEqual,
            TokenKind.StrictEqual => BinaryOperator.StrictEqual,
            TokenKind.StrictNotEqual => BinaryOperator.StrictNotEqual,
            TokenKind.Less => BinaryOperator.Less,
            TokenKind.Greater => BinaryOperator.Greater,
            TokenKind.LessEqual => BinaryOperator.LessEqual,
            TokenKind.GreaterEqual => BinaryOperator.GreaterEqual,
            TokenKind.In => BinaryOperator.In,
            _ => BinaryOperator.Instanceof,
        };
        return new BinaryExpression(binary, left, right);
    }

    private static bool IsMixedCoalesce(LogicalOperator op, Expression operand) =>
        operand is LogicalExpression logical
        && !operand.IsInParentheses
        && (op == LogicalOperator.Coalesce) != (logical.Operator == LogicalOperator.Coalesce);

    private Expression ParseUnary()
    {
        if (ParsePrefix() is { } prefix)
            return prefix;
        Token start = _token;
        Expression expression = ParseLeftHandSide();
        if (_token.Kind is TokenKind.PlusPlus or TokenKind.MinusMinus && !_token.NewlineBefore && !IsBareArrow(expression))
        {
            bool increment = _token.Kind == TokenKind.PlusPlus;
            CheckUpdateTarget(expression, "Invalid left-hand side expression in postfix operation");
            Next();
            return Finish(new UpdateExpression(increment, prefix: false, expression), start);
        }
        return expression;
    }

    // The expression of a prefix operator, or null before any other token. Apart from ParseUnary, which is on the stack for
    // every level of brackets: unoptimized code keeps a place in the frame for each local of each branch.
    private Expression? ParsePrefix()
    {
        Token start = _token;
        UnaryOperator? op = _token.Kind switch
        {
            TokenKind.Bang => UnaryOperator.Not,
            TokenKind.Tilde => UnaryOperator.BitwiseNot,
            TokenKind.Plus => UnaryOperator.Plus,
            TokenKind.Minus => UnaryOperator.Minus,
            TokenKind.Typeof => UnaryOperator.Typeof,
            TokenKind.Void => UnaryOperator.Void,
            TokenKind.Delete => UnaryOperator.Delete,
            _ => null,
        };
        if (op is not null)
        {
            Next();
            Expression argument = ParseOperand(start);
            if (op == UnaryOperator.Delete && _function.Strict && argument is Identifier)
                throw Error("Delete of an unqualified identifier in strict mode.", argument);
            Expression deleted = argument is ChainExpression chain ? chain.Expression : argument;
            if (op == UnaryOperator.Delete && deleted is MemberExpression { PrivateName: { } name } member)
                throw Error("Private fields can not be deleted", member.End - name.Name.Length);
            return Finish(new UnaryExpression(op.Value, argument), start);
        }
        if (_token.Kind is TokenKind.PlusPlus or TokenKind.MinusMinus)
        {
            bool increment = _token.Kind == TokenKind.PlusPlus;
            Next();
            Expression argument = ParseOperand(start);
            CheckUpdateTarget(argument, "Invalid left-hand side expression in prefix operation");
            return Finish(new UpdateExpression(increment, prefix: true, argument), start);
        }
        if (_function.InAsync && IsContextual("await"))
        {
            NoteAwait(start.Start);
            Next();
            Expression argument = ParseOperand(start);
            return Finish(new AwaitExpression(argument), start);
        }

        return null;
    }

    private const string MalformedArrow = "Malformed arrow function parameter list";

    // An arrow function is an assignment expression, so no operator's operand unless in parentheses.
    private void CheckOperand(Expression operand, int operatorStart)
    {
        if (IsBareArrow(operand))
            throw Error(MalformedArrow, operatorStart);
    }

    // What a unary operator applies to.
    private Expression ParseOperand(in Token start)
    {
        Enter();
        Expression argument = ParseUnary();
        Leave();
        CheckOperand(argument, start.Start);
        return argument;
    }

    private void CheckUpdateTarget(Expression target, string message)
    {
        if (target is not (Identifier or MemberExpression))
            throw Error(message, target);
        CheckAssignableIdentifier(target);
    }

    // In strict code, eval and arguments are never assigned.
    private void CheckAssignableIdentifier(Expression target)
    {
        if (_function.Strict && target is Identifier { Name: "eval" or "arguments" })
            throw Error("Unexpected eval or arguments in strict mode", target);
    }

    private Expression ParseLeftHandSide()
    {
        Token start = _token;
        Expression expression = _token.Kind switch
        {
            TokenKind.New => ParseNew(),
            TokenKind.Super => ParseSuper(),
            _ => ParsePrimary(),
        };
        return ParseCallTail(expression, start, allowCalls: true);
    }

    // Member accesses, calls and optional chains after an expression; without allowCalls, only what may follow new.
    private Expression ParseCallTail(Expression expression, Token start, bool allowCalls)
    {
        if (IsBareArrow(expression))
            return expression;
        bool chain = false;
        // async(...) => is read as a call first; the arrow takes its arguments.
        bool asyncCall =
            allowCalls
            && expression is Identifier { Name: "async" }
            && start.Kind == TokenKind.Identifier
            && !start.Escaped
            && start.End == expression.End
            && !expression.IsInParentheses;
        while (true)
        {
            switch (_token.Kind)
            {
                case TokenKind.Dot:
                {
                    Token dot = _token;
                    Next();
                    expression = ParseNamedMember(expression, dot, start, optional: false);
                    break;
                }
                case TokenKind.QuestionDot:
                {
                    if (!allowCalls)
                        throw Error("Invalid optional chain from new expression", _token.Start);
                    chain = true;
                    Token dot = _token;
                    Next();
                    if (_token.Kind == TokenKind.LeftParen)
                    {
                        List<Expression> arguments = ParseArguments(cover: false);
                        expression = Finish(new CallExpression(expression, arguments, optional: true), start);
                    }
                    else if (Eat(TokenKind.LeftBracket))
                    {
                        Expression property = ParseBracketed();
                        expression = Finish(new MemberExpression(expression, null, property, optional: true), start);
                    }
                    else if (_token.Kind == TokenKind.Template)
                        throw Error("Invalid tagged template on optional chain", _token.Start);
                    else
                        expression = ParseNamedMember(expression, dot, start, optional: true);
                    break;
                }
                case TokenKind.LeftBracket:
                {
                    Next();
                    Expression property = ParseBracketed();
                    expression = Finish(new MemberExpression(expression, null, property, optional: false), start);
                    break;
                }
                case TokenKind.LeftParen when allowCalls:
                {
                    bool asyncArrow = asyncCall && !_token.NewlineBefore;
                    CoverError? outerCover = _coverError;
                    (int?, int?) outerSuspensions = TakeSuspensions();
                    _coverError = null;
                    List<Expression> arguments = ParseArguments(cover: asyncArrow);
                    if (asyncArrow && _token.Kind == TokenKind.Arrow)
                    {
                        if (_token.NewlineBefore)
                            throw Unexpected(_token);
                        _coverError = outerCover;
                        (int?, int?) suspensions = TakeSuspensions();
                        RestoreSuspensions(outerSuspensions, keep: false);
                        return ParseArrowFromArguments(arguments, start, suspensions);
                    }
                    RefuseCover();
                    _coverError = outerCover;
                    RestoreSuspensions(outerSuspensions, keep: true);
                    EvalSyntax? eval = expression is Identifier { Name: "eval" } ? EvalHere() : null;
                    expression = Finish(new CallExpression(expression, arguments, optional: false) { Eval = eval }, start);
                    break;
                }
                case TokenKind.Template:
                    if (chain)
                        throw Error("Invalid tagged template on optional chain", _token.Start);
                    expression = ParseTaggedTemplate(expression, start);
                    break;
                default:
                    return chain ? Finish(new ChainExpression(expression), start) : expression;
            }
            asyncCall = false;
        }
    }

    // After the dot: a name, or a private one, whose errors V8 places at the dot.
    private MemberExpression ParseNamedMember(Expression target, in Token dot, in Token start, bool optional)
    {
        if (_token.Kind != TokenKind.PrivateName)
            return Finish(new MemberExpression(target, ParseIdentifierName(), null, optional), start);
        if (target is SuperExpression)
            throw Error("Unexpected private field", _token.Start);
        string name = _token.Value!;
        Next();
        Identifier privateName = Finish(new Identifier(name), dot);
        return Finish(new MemberExpression(target, name, null, optional) { PrivateName = privateName }, start);
    }

    private Expression ParseBracketed()
    {
        bool allowIn = _allowIn;
        _allowIn = true;
        Expression property = ParseExpression();
        _allowIn = allowIn;
        Expect(TokenKind.RightBracket);
        return property;
    }

    private List<Expression> ParseArguments(bool cover)
    {
        Expect(TokenKind.LeftParen);
        bool allowIn = _allowIn;
        _allowIn = true;
        List<Expression> arguments = [];
        while (_token.Kind != TokenKind.RightParen)
        {
            if (_token.Kind == TokenKind.Ellipsis)
            {
                Token spreadStart = _token;
                Next();
                Expression argument = ParseAssignment(cover);
                arguments.Add(Finish(new SpreadElement(argument), spreadStart));
                if (cover && _token.Kind == TokenKind.Comma)
                    arguments[^1].HasComma = true;
            }
            else
                arguments.Add(ParseAssignment(cover));
            if (_token.Kind != TokenKind.RightParen)
            {
                if (_token.Kind != TokenKind.Comma)
                    throw _token.Kind == TokenKind.EndOfInput
                        ? Unexpected(_token)
                        : Error("missing ) after argument list", _token.Start);
                Next();
            }
        }
        Next();
        _allowIn = allowIn;
        return arguments;
    }

    // Any identifier name, keywords included: after a dot, and as a property key.
    private string ParseIdentifierName()
    {
        if (_token.Kind != TokenKind.Identifier && !_token.IsKeyword)
            throw Unexpected(_token);
        string name = _token.Value!;
        Next();
        return name;
    }

    private Expression ParseNew()
    {
        Token start = _token;
        Next();
        if (Eat(TokenKind.Dot))
        {
            if (!IsContextual("target"))
                throw Unexpected(_token);
            if (!_function.AllowNewTarget)
                throw Error("new.target expression is not allowed here", start.Start);
            Next();
            return Finish(new NewTargetExpression(), start);
        }
        Enter();
        Token calleeStart = _token;
        Expression callee = _token.Kind switch
        {
            TokenKind.New => ParseNew(),
            TokenKind.Super => ParseSuper(allowCall: false),
            TokenKind.Import when PeekToken().Kind == TokenKind.LeftParen => throw Error(
                "Cannot use new with import",
                _token.Start
            ),
            _ => ParsePrimary(),
        };
        if (IsBareArrow(callee))
            throw Error(MalformedArrow, start.Start);
        callee = ParseCallTail(callee, calleeStart, allowCalls: false);
        Leave();
        List<Expression> arguments = _token.Kind == TokenKind.LeftParen ? ParseArguments(cover: false) : [];
        return Finish(new NewExpression(callee, arguments), start);
    }

    private SuperExpression ParseSuper(bool allowCall = true)
    {
        Token start = _token;
        Next();
        switch (_token.Kind)
        {
            case TokenKind.Dot or TokenKind.LeftBracket when _function.AllowSuperProperty:
            case TokenKind.LeftParen when allowCall && _function.AllowSuperCall:
                return Finish(new SuperExpression(), start);
            default:
                throw Error("'super' keyword unexpected here", start.Start);
        }
    }

    private Expression ParsePrimary()
    {
        Token start = _token;
        switch (_token.Kind)
        {
            case TokenKind.Identifier:
                return ParseIdentifierExpression();
            case TokenKind.Template:
                return ParseTemplate();
            case TokenKind.LeftParen:
                return ParseParenthesized();
            case TokenKind.LeftBracket:
                return ParseArrayLiteral();
            case TokenKind.LeftBrace:
                return ParseObjectLiteral();
            case TokenKind.Function:
            {
                Next();
                return Finish(new FunctionExpression(ParseFunction(start, isAsync: false, isExpression: true)), start);
            }
            case TokenKind.Class:
                return Finish(new ClassExpression(ParseClass(isExpression: true)), start);
            case TokenKind.Import:
                return ParseImport();
            default:
                return ParseLeaf();
        }
    }

    // An expression of one token. Apart from ParsePrimary for the reason ParsePrefix is apart from ParseUnary.
    private Expression ParseLeaf()
    {
        Token start = _token;
        switch (_token.Kind)
        {
            case TokenKind.This:
                Next();
                return Finish(new ThisExpression(), start);
            case TokenKind.Number:
                if (_token.LegacyOctal && _function.Strict)
                    throw Error(
                        _source[_token.Start + 1] is >= '0' and <= '7'
                        && !_source.AsSpan(_token.Start, _token.End - _token.Start).ContainsAny("89.eE")
                            ? "Octal literals are not allowed in strict mode."
                            : "Decimals with leading zeros are not allowed in strict mode.",
                        _token.Start
                    );
                Next();
                return _previous.BigInt is { } big
                    ? Finish(new BigIntLiteral(ParseBigInt(big, _previous.Start)), start)
                    : Finish(new NumberLiteral(_previous.Number), start);
            case TokenKind.String:
                if (_token.LegacyOctal && _function.Strict)
                    throw Error("Octal escape sequences are not allowed in strict mode.", _token.Start);
                Next();
                return Finish(new StringLiteral(_previous.Value!), start);
            case TokenKind.Slash or TokenKind.SlashAssign:
                _token = _lexer.RescanRegExp(_token);
                Next();
                return Finish(new RegExpLiteral(_previous.Value!, _previous.Flags!), start);
            case TokenKind.True or TokenKind.False:
                Next();
                return Finish(new BooleanLiteral(_previous.Kind == TokenKind.True), start);
            case TokenKind.Null:
                Next();
                return Finish(new NullLiteral(), start);
            default:
                throw Unexpected(_token);
        }
    }

    private void NoteAwait(int at)
    {
        _function.Await ??= at;
        if (_function.Function is { IsModule: true })
            _module.HasAwait = true;
    }

    // import(…) or import.meta.
    private Expression ParseImport()
    {
        Token start = _token;
        Next();
        if (Eat(TokenKind.Dot))
        {
            if (!IsContextual("meta"))
                throw Unexpected(_token);
            if (!_isModule)
                throw Error("Cannot use 'import.meta' outside a module", _token.Start);
            Next();
            return Finish(new ImportMetaExpression(Finish(new Identifier(ImportMeta), start)), start);
        }
        Expect(TokenKind.LeftParen);
        if (_token.Kind == TokenKind.RightParen)
            throw Error("import() requires a specifier", _token.Start);
        bool allowIn = _allowIn;
        _allowIn = true;
        Expression specifier = ParseAssignment();
        Expression? options = Eat(TokenKind.Comma) && _token.Kind != TokenKind.RightParen ? ParseAssignment() : null;
        if (options is not null)
            Eat(TokenKind.Comma);
        _allowIn = allowIn;
        Expect(TokenKind.RightParen);
        return Finish(new ImportCall(specifier, options), start);
    }

    // An identifier reference, or the arrow function or async function it starts.
    private Expression ParseIdentifierExpression()
    {
        Token start = _token;
        if (IsContextual("async"))
        {
            Token next = PeekToken();
            if (next.Kind == TokenKind.Function && !next.NewlineBefore)
            {
                Next();
                Next();
                return Finish(new FunctionExpression(ParseFunction(start, isAsync: true, isExpression: true)), start);
            }
            if (next.Kind == TokenKind.Identifier && !next.NewlineBefore && !IsLoopOver(next))
            {
                Next();
                Identifier parameter = ParseBindingIdentifier(lexical: false, inAsync: true);
                if (_token.Kind != TokenKind.Arrow || _token.NewlineBefore)
                    throw Unexpected(_token);
                return ParseArrowFunction([parameter], null, isAsync: true, start);
            }
        }

        Identifier identifier = ParseIdentifierReference();
        if (_token.Kind == TokenKind.Arrow)
        {
            if (_token.NewlineBefore)
                throw Unexpected(_token);
            CheckBindingIdentifier(identifier, lexical: false, inAsync: false);
            return ParseArrowFunction([identifier], null, isAsync: false, start);
        }
        return identifier;
    }

    // `for await (async of values)`: `of` is no parameter unless an arrow follows it.
    private bool IsLoopOver(in Token next)
    {
        if (next.Value != "of" || next.Escaped)
            return false;
        Lexer.State state = _lexer.Save();
        _lexer.Next();
        Token after = _lexer.Next();
        _lexer.Restore(state);
        return after.Kind != TokenKind.Arrow;
    }

    private const string ArgumentsInInitializer =
        "'arguments' is not allowed in class field initializer or static initialization block";

    private Identifier ParseIdentifierReference()
    {
        Token start = _token;
        if (_token.Kind != TokenKind.Identifier)
            throw Unexpected(_token);
        string name = _token.Value!;
        if (_function.Strict && IsStrictReserved(name))
            throw Error("Unexpected strict mode reserved word", _token.Start);
        if (name == "await")
        {
            if (_function.InAsync || _function.InStaticBlock || _isModule)
                throw Error("Unexpected reserved word", _token.Start);
            _function.Await ??= _token.Start;
        }
        RefuseYieldName(_token);
        if (name == "arguments" && _function.InClassInitializer)
            throw Error(ArgumentsInInitializer, _token.Start);
        Next();
        return Finish(new Identifier(name), start);
    }

    // In a generator `yield` names nothing.
    private void RefuseYieldName(in Token token)
    {
        if (_function.InGenerator && token.Value == "yield")
            throw token.Escaped ? Error("Keyword must not contain escaped characters", token.Start) : Unexpected(token);
    }

    private TemplateLiteral ParseTemplate()
    {
        Token start = _token;
        List<string> quasis = [];
        List<Expression> expressions = [];
        ParseTemplateParts(part => quasis.Add(part.Value ?? throw part.TemplateError!), expressions);
        return Finish(new TemplateLiteral(quasis, expressions), start);
    }

    // tag`…`: a call of the tag with the template's texts and its values.
    private CallExpression ParseTaggedTemplate(Expression tag, in Token start)
    {
        Token template = _token;
        List<string?> cooked = [];
        List<string> raw = [];
        List<Expression> expressions = [];
        ParseTemplateParts(
            part =>
            {
                Heap.Allocate(Heap.StringBytes(part.End - part.Start));
                cooked.Add(part.Value);
                raw.Add(_lexer.RawTemplate(part));
            },
            expressions
        );
        expressions.Insert(0, Finish(new TemplateObjectExpression(cooked, raw), template));
        return Finish(new CallExpression(tag, expressions, optional: false), start);
    }

    private void ParseTemplateParts(Action<Token> addPart, List<Expression> expressions)
    {
        Token start = _token;
        addPart(_token);
        bool tail = _token.TemplateTail;
        Next();
        bool allowIn = _allowIn;
        _allowIn = true;
        while (!tail)
        {
            Enter();
            expressions.Add(ParseExpression());
            Leave();
            if (_token.Kind != TokenKind.RightBrace)
                throw _token.Kind == TokenKind.EndOfInput
                    ? Error("Unterminated template literal", start.Start)
                    : Unexpected(_token);
            _token = _lexer.RescanTemplate(_token);
            addPart(_token);
            tail = _token.TemplateTail;
            Next();
        }
        _allowIn = allowIn;
    }

    // ( expression ), or an arrow function's parameters.
    private Expression ParseParenthesized()
    {
        Token start = _token;
        Next();
        bool allowIn = _allowIn;
        _allowIn = true;
        CoverError? outerCover = _coverError;
        (int?, int?) outerSuspensions = TakeSuspensions();
        _coverError = null;
        List<Expression> items = [];
        Expression? rest = null;
        int trailingComma = -1;
        while (_token.Kind != TokenKind.RightParen)
        {
            if (_token.Kind == TokenKind.Ellipsis)
            {
                Next();
                rest = ParseBindingTarget(lexical: false);
                if (_token.Kind == TokenKind.Assign)
                    throw Error("Rest parameter may not have a default initializer", _token.Start);
                if (_token.Kind == TokenKind.Comma)
                    throw Error("Rest parameter must be last formal parameter", _token.Start);
                if (_token.Kind != TokenKind.RightParen)
                    throw Unexpected(_token);
                break;
            }
            items.Add(ParseAssignment(cover: true));
            if (_token.Kind == TokenKind.RightParen)
                break;
            if (_token.Kind != TokenKind.Comma)
                throw Unexpected(_token);
            Next();
            if (_token.Kind == TokenKind.RightParen)
                trailingComma = _previous.Start;
        }
        Token close = _token;
        Next();
        _allowIn = allowIn;

        if (_token.Kind == TokenKind.Arrow && !_token.NewlineBefore)
        {
            _coverError = outerCover;
            (int?, int?) suspensions = TakeSuspensions();
            RestoreSuspensions(outerSuspensions, keep: false);
            return ParseArrowFunction(items, rest, isAsync: false, start, suspensions);
        }
        if (items.Count == 0 || rest is not null)
            throw Unexpected(rest is null ? close : _token);
        if (trailingComma >= 0)
            throw Unexpected(close);
        RefuseCover();
        _coverError = outerCover;
        RestoreSuspensions(outerSuspensions, keep: true);
        Expression expression = items.Count == 1 ? items[0] : FinishSequence(items);
        expression.IsInParentheses = true;
        return expression;
    }

    private SequenceExpression FinishSequence(List<Expression> items)
    {
        var sequence = new SequenceExpression(items);
        sequence.Start = items[0].Start;
        sequence.Line = items[0].Line;
        sequence.Column = items[0].Column;
        sequence.End = items[^1].End;
        SetHeight(sequence);
        return sequence;
    }

    private ArrayExpression ParseArrayLiteral()
    {
        Token start = _token;
        Next();
        bool allowIn = _allowIn;
        _allowIn = true;
        List<Expression?> elements = [];
        while (_token.Kind != TokenKind.RightBracket)
        {
            if (_token.Kind == TokenKind.Comma)
            {
                Next();
                elements.Add(null);
                continue;
            }
            Expression element;
            if (_token.Kind == TokenKind.Ellipsis)
            {
                Token spreadStart = _token;
                Next();
                element = Finish(new SpreadElement(ParseAssignment(cover: true)), spreadStart);
            }
            else
                element = ParseAssignment(cover: true);
            elements.Add(element);
            if (_token.Kind == TokenKind.RightBracket)
                break;
            if (_token.Kind != TokenKind.Comma)
                throw Unexpected(_token);
            Next();
            if (element is SpreadElement)
                element.HasComma = true;
        }
        Next();
        _allowIn = allowIn;
        return Finish(new ArrayExpression(elements), start);
    }

    private ObjectExpression ParseObjectLiteral()
    {
        Token start = _token;
        Next();
        bool allowIn = _allowIn;
        _allowIn = true;
        List<Node> properties = [];
        bool prototype = false;
        while (_token.Kind != TokenKind.RightBrace)
        {
            Node member = ParseObjectMember();
            properties.Add(member);
            if (SetsPrototype(member))
            {
                if (prototype)
                    _coverError ??= new CoverError(member.Start, "Duplicate __proto__ fields are not allowed in object literals");
                prototype = true;
            }
            if (_token.Kind == TokenKind.RightBrace)
                break;
            if (_token.Kind != TokenKind.Comma)
                throw Unexpected(_token);
            Next();
            if (member is SpreadElement)
                member.HasComma = true;
        }
        Next();
        _allowIn = allowIn;
        return Finish(new ObjectExpression(properties), start);
    }

    // `__proto__: value`, the one form that sets the prototype and may stand only once.
    private static bool SetsPrototype(Node member) =>
        member
            is Property
            {
                Kind: PropertyKind.Init,
                Computed: false,
                Shorthand: false,
                Method: false,
                Key: StringLiteral { Value: "__proto__" }
            };

    private Node ParseObjectMember()
    {
        Token start = _token;
        if (_token.Kind == TokenKind.Ellipsis)
        {
            Next();
            return Finish(new SpreadElement(ParseAssignment(cover: true)), start);
        }
        bool isGenerator = Eat(TokenKind.Star);
        bool isAsync = false;
        PropertyKind kind = PropertyKind.Init;
        if (!isGenerator && _token.Kind == TokenKind.Identifier && !_token.Escaped && _token.Value is "get" or "set" or "async")
        {
            Token next = PeekToken();
            bool modifier =
                next.Kind
                    is not (TokenKind.LeftParen or TokenKind.Comma or TokenKind.Colon or TokenKind.RightBrace or TokenKind.Assign)
                && !(_token.Value == "async" && next.NewlineBefore);
            if (modifier)
            {
                if (_token.Value == "async")
                    isAsync = true;
                else
                    kind = _token.Value == "get" ? PropertyKind.Get : PropertyKind.Set;
                Next();
                isGenerator = isAsync && Eat(TokenKind.Star);
            }
        }

        Token keyToken = _token;
        (Expression key, bool computed) = ParsePropertyKey();
        if (kind != PropertyKind.Init || isAsync || isGenerator || _token.Kind == TokenKind.LeftParen)
        {
            FunctionKind functionKind = kind switch
            {
                PropertyKind.Get => FunctionKind.Getter,
                PropertyKind.Set => FunctionKind.Setter,
                _ => FunctionKind.Method,
            };
            FunctionNode method = ParseMethod(start, functionKind, isAsync, isGenerator, allowSuperCall: false);
            Expression value = FinishLike(new FunctionExpression(method), method);
            return Finish(new Property(key, computed, value, kind) { Method = kind == PropertyKind.Init }, start);
        }
        if (Eat(TokenKind.Colon))
        {
            Expression value = ParseAssignment(cover: true);
            return Finish(new Property(key, computed, value, PropertyKind.Init), start);
        }

        // Shorthand: {a} or, as a pattern only, {a = 1}.
        if (computed || keyToken.Kind != TokenKind.Identifier)
            throw Unexpected(keyToken.Kind == TokenKind.EscapedKeyword ? keyToken : _token);
        if (_function.Strict && IsStrictReserved(keyToken.Value!))
            throw Error("Unexpected strict mode reserved word", keyToken.Start);
        if ((_function.InAsync || _function.InStaticBlock || _isModule) && keyToken.Value == "await")
            throw Error("Unexpected reserved word", keyToken.Start);
        RefuseYieldName(keyToken);
        if (_function.InClassInitializer && keyToken.Value == "arguments")
            throw Error(ArgumentsInInitializer, keyToken.Start);
        var reference = new Identifier(keyToken.Value!);
        FinishLike(reference, key);
        if (_token.Kind == TokenKind.Assign)
        {
            CheckAssignableIdentifier(reference);
            _coverError ??= new CoverError(_token.Start, "Invalid shorthand property initializer");
            Next();
            Expression defaultValue = ParseAssignment();
            Expression pattern = FinishLike(new AssignmentPattern(reference, defaultValue), reference);
            pattern.End = defaultValue.End;
            return Finish(new Property(key, false, pattern, PropertyKind.Init) { Shorthand = true }, start);
        }
        return Finish(new Property(key, false, reference, PropertyKind.Init) { Shorthand = true }, start);
    }

    // A property key: an identifier name (as a string), a string, a number or [computed].
    private (Expression Key, bool Computed) ParsePropertyKey()
    {
        Token start = _token;
        switch (_token.Kind)
        {
            case TokenKind.String:
                if (_token.LegacyOctal && _function.Strict)
                    throw Error("Octal escape sequences are not allowed in strict mode.", _token.Start);
                Next();
                return (Finish(new StringLiteral(_previous.Value!), start), false);
            case TokenKind.Number:
                if (_token.LegacyOctal && _function.Strict)
                    throw Error("Octal literals are not allowed in strict mode.", _token.Start);
                Next();
                return _previous.BigInt is { } big
                    ? (Finish(new StringLiteral(JsBigInt.Text(ParseBigInt(big, _previous.Start))), start), false)
                    : (Finish(new NumberLiteral(_previous.Number), start), false);
            case TokenKind.LeftBracket:
            {
                Next();
                Enter();
                Expression key = ParseBracketed();
                Leave();
                return (key, true);
            }
            default:
                string name = ParseIdentifierName();
                return (Finish(new StringLiteral(name), start), false);
        }
    }

    private System.Numerics.BigInteger ParseBigInt(string text, int start) =>
        text.Length <= JsBigInt.MaxBits / 4 && JsBigInt.Parse(text) is { } value
            ? value
            : throw Error("Maximum BigInt size exceeded", start);
}
