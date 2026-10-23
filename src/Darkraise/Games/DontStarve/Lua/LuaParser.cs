namespace Darkraise.Games.DontStarve.Lua;

/// <summary>
/// Recursive-descent Lua 5.1 parser that never throws. A statement that fails becomes a <see cref="LuaErrorStatement"/>
/// and parsing resumes, from the token after the statement's first, at the first statement keyword, block end that
/// balances an open block, ';', or name that is the first token on its line — so a broken line cannot swallow the
/// calls below it. When a block ran to the end of the text, the text is parsed again with every open block closed at
/// the next statement start in column 0, so an unclosed function cannot pull the rest of the file into its body.
/// Syntax errors travel as <see cref="FormatException"/> inside the parser only.
/// </summary>
internal sealed class LuaParser
{
    private const int UnaryPriority = 8;

    // Lua 5.1's LUAI_MAXCCALLS: the game refuses deeper code too, and a bound here keeps hostile mod files from
    // overflowing the stack, which no catch can stop.
    private const int MaxNesting = 200;

    private readonly List<LuaToken> _tokens;
    private readonly bool _columnZeroCloses;
    private readonly List<LuaErrorStatement> _errors = [];
    private int _index;
    private int _depth;
    private int _nesting;
    private bool _sawUnclosedAtEnd;
    private bool _unclosedPending;

    private LuaParser(List<LuaToken> tokens, bool columnZeroCloses)
    {
        _tokens = tokens;
        _columnZeroCloses = columnZeroCloses;
    }

    public static LuaChunk Parse(string text, int lineOffset = 0, int columnOffset = 0)
    {
        var lexed = LuaLexer.Lex(text, lineOffset, columnOffset);
        var first = new LuaParser(lexed.Tokens, columnZeroCloses: false);
        var chunk = first.ParseChunk(lexed);
        return first._sawUnclosedAtEnd ? new LuaParser(lexed.Tokens, columnZeroCloses: true).ParseChunk(lexed) : chunk;
    }

    private LuaToken Current => _tokens[_index];

    private LuaTokenKind Kind => _tokens[_index].Kind;

    private LuaToken PeekToken(int ahead) => _tokens[Math.Min(_index + ahead, _tokens.Count - 1)];

    private LuaToken Previous => _tokens[Math.Max(0, _index - 1)];

    private LuaToken Next()
    {
        var token = _tokens[_index];
        if (token.Kind != LuaTokenKind.Eof)
            _index++;
        return token;
    }

    private bool Accept(LuaTokenKind kind)
    {
        if (Kind != kind)
            return false;
        _index++;
        return true;
    }

    private LuaToken Expect(LuaTokenKind kind, string what) =>
        Kind == kind ? Next() : throw new FormatException($"'{what}' expected");

    private T End<T>(T node)
        where T : LuaNode
    {
        node.EndLine = Previous.EndLine;
        node.EndColumn = Previous.EndColumn;
        return node;
    }

    private static bool IsBlockEnd(LuaTokenKind kind) =>
        kind is LuaTokenKind.Eof or LuaTokenKind.End or LuaTokenKind.Else or LuaTokenKind.Elseif or LuaTokenKind.Until;

    private static bool IsStatementStart(LuaTokenKind kind) =>
        kind
            is LuaTokenKind.Local
                or LuaTokenKind.Function
                or LuaTokenKind.If
                or LuaTokenKind.For
                or LuaTokenKind.While
                or LuaTokenKind.Repeat
                or LuaTokenKind.Return
                or LuaTokenKind.Do
                or LuaTokenKind.Break;

    private LuaChunk ParseChunk(LuaLexResult lexed)
    {
        var body = ParseBlock();
        return new LuaChunk
        {
            Body = body,
            Comments = lexed.Comments,
            Errors = _errors,
            UnfinishedLongBracket = lexed.UnfinishedLongBracket,
        };
    }

    private LuaBlock ParseNestedBlock()
    {
        EnterLevel();
        _depth++;
        try
        {
            return ParseBlock();
        }
        finally
        {
            _depth--;
            _nesting--;
        }
    }

    private void EnterLevel()
    {
        if (_nesting >= MaxNesting)
            throw new FormatException("chunk has too many syntax levels");
        _nesting++;
    }

    private LuaBlock ParseBlock()
    {
        var block = new LuaBlock { Line = Current.Line, Column = Current.Column };
        while (true)
        {
            if (Kind == LuaTokenKind.Eof)
                break;
            if (IsBlockEnd(Kind))
            {
                if (_depth > 0)
                    break;
                var stray = Next();
                AddError(block, stray, stray, $"unexpected '{stray.Text}'");
                continue;
            }
            if (_columnZeroCloses && _depth > 0 && Current.Column == 0 && IsStatementStart(Kind))
            {
                block.Unclosed = true;
                break;
            }
            if (Accept(LuaTokenKind.Semicolon))
                continue;
            int start = _index;
            try
            {
                _unclosedPending = false;
                block.Statements.Add(ParseStatement());
                if (_unclosedPending)
                {
                    _unclosedPending = false;
                    AddError(block, _tokens[start], Previous, "'end' expected");
                }
            }
            catch (FormatException ex)
            {
                _unclosedPending = false;
                Recover(block, start, ex.Message);
            }
        }
        block.ReachesEnd = Kind == LuaTokenKind.Eof;
        End(block);
        return block;
    }

    private void Recover(LuaBlock block, int start, string message)
    {
        _index = Math.Min(start + 1, _tokens.Count - 1);
        while (true)
        {
            var token = Current;
            if (token.Kind == LuaTokenKind.Eof || IsStatementStart(token.Kind))
                break;
            if (IsBlockEnd(token.Kind) && _depth > 0)
                break;
            if (token.Kind == LuaTokenKind.Semicolon)
            {
                _index++;
                break;
            }
            if (token.Kind == LuaTokenKind.Name && token.FirstOnLine)
                break;
            _index++;
        }
        AddError(block, _tokens[start], _tokens[Math.Max(start, _index - 1)], message);
    }

    private void AddError(LuaBlock block, LuaToken from, LuaToken to, string message)
    {
        var error = new LuaErrorStatement
        {
            Line = from.Line,
            Column = from.Column,
            EndLine = to.EndLine,
            EndColumn = to.EndColumn,
            Message = message,
        };
        block.Statements.Add(error);
        _errors.Add(error);
    }

    // A missing closer is tolerated when the body already ended without one; the enclosing block records the error.
    private void ExpectClose(LuaTokenKind closer, string text, LuaBlock body)
    {
        if (Accept(closer))
            return;
        if (body.Unclosed || Kind == LuaTokenKind.Eof)
        {
            body.Unclosed = true;
            if (Kind == LuaTokenKind.Eof)
                _sawUnclosedAtEnd = true;
            _unclosedPending = true;
            return;
        }
        throw new FormatException($"'{text}' expected");
    }

    private LuaStatement ParseStatement()
    {
        var start = Current;
        return Kind switch
        {
            LuaTokenKind.If => ParseIf(start),
            LuaTokenKind.While => ParseWhile(start),
            LuaTokenKind.Do => ParseDo(start),
            LuaTokenKind.For => ParseFor(start),
            LuaTokenKind.Repeat => ParseRepeat(start),
            LuaTokenKind.Function => ParseFunctionStatement(start),
            LuaTokenKind.Local => ParseLocal(start),
            LuaTokenKind.Return => ParseReturn(start),
            LuaTokenKind.Break => ParseBreak(start),
            _ => ParseExpressionStatement(start),
        };
    }

    private IfStatement ParseIf(LuaToken start)
    {
        Next();
        var clauses = new List<IfClause>();
        var condition = ParseExpression();
        Expect(LuaTokenKind.Then, "then");
        clauses.Add(new IfClause { Condition = condition, Body = ParseNestedBlock() });
        LuaBlock? elseBlock = null;
        while (Kind == LuaTokenKind.Elseif)
        {
            Next();
            var next = ParseExpression();
            Expect(LuaTokenKind.Then, "then");
            clauses.Add(new IfClause { Condition = next, Body = ParseNestedBlock() });
        }
        if (Accept(LuaTokenKind.Else))
            elseBlock = ParseNestedBlock();
        ExpectClose(LuaTokenKind.End, "end", elseBlock ?? clauses[^1].Body);
        return End(
            new IfStatement
            {
                Line = start.Line,
                Column = start.Column,
                Clauses = clauses,
                Else = elseBlock,
            }
        );
    }

    private WhileStatement ParseWhile(LuaToken start)
    {
        Next();
        var condition = ParseExpression();
        Expect(LuaTokenKind.Do, "do");
        var body = ParseNestedBlock();
        ExpectClose(LuaTokenKind.End, "end", body);
        return End(
            new WhileStatement
            {
                Line = start.Line,
                Column = start.Column,
                Condition = condition,
                Body = body,
            }
        );
    }

    private DoStatement ParseDo(LuaToken start)
    {
        Next();
        var body = ParseNestedBlock();
        ExpectClose(LuaTokenKind.End, "end", body);
        return End(
            new DoStatement
            {
                Line = start.Line,
                Column = start.Column,
                Body = body,
            }
        );
    }

    private RepeatStatement ParseRepeat(LuaToken start)
    {
        Next();
        var body = ParseNestedBlock();
        LuaExpression condition;
        if (Accept(LuaTokenKind.Until))
        {
            condition = ParseExpression();
        }
        else
        {
            ExpectClose(LuaTokenKind.Until, "until", body);
            condition = new NilExpression { Line = Current.Line, Column = Current.Column };
        }
        return End(
            new RepeatStatement
            {
                Line = start.Line,
                Column = start.Column,
                Body = body,
                Condition = condition,
            }
        );
    }

    private LuaStatement ParseFor(LuaToken start)
    {
        Next();
        string first = Expect(LuaTokenKind.Name, "<name>").Text;
        if (Accept(LuaTokenKind.Assign))
        {
            var from = ParseExpression();
            Expect(LuaTokenKind.Comma, ",");
            var limit = ParseExpression();
            LuaExpression? step = Accept(LuaTokenKind.Comma) ? ParseExpression() : null;
            Expect(LuaTokenKind.Do, "do");
            var body = ParseNestedBlock();
            ExpectClose(LuaTokenKind.End, "end", body);
            return End(
                new NumericForStatement
                {
                    Line = start.Line,
                    Column = start.Column,
                    Variable = first,
                    Start = from,
                    Limit = limit,
                    Step = step,
                    Body = body,
                }
            );
        }
        var names = new List<string> { first };
        while (Accept(LuaTokenKind.Comma))
            names.Add(Expect(LuaTokenKind.Name, "<name>").Text);
        Expect(LuaTokenKind.In, "in");
        var iterators = ParseExpressionList();
        Expect(LuaTokenKind.Do, "do");
        var loopBody = ParseNestedBlock();
        ExpectClose(LuaTokenKind.End, "end", loopBody);
        return End(
            new GenericForStatement
            {
                Line = start.Line,
                Column = start.Column,
                Names = names,
                Iterators = iterators,
                Body = loopBody,
            }
        );
    }

    private FunctionStatement ParseFunctionStatement(LuaToken start)
    {
        Next();
        var path = new List<string> { Expect(LuaTokenKind.Name, "<name>").Text };
        while (Accept(LuaTokenKind.Dot))
            path.Add(Expect(LuaTokenKind.Name, "<name>").Text);
        bool isMethod = false;
        if (Accept(LuaTokenKind.Colon))
        {
            path.Add(Expect(LuaTokenKind.Name, "<name>").Text);
            isMethod = true;
        }
        var function = ParseFunctionBody(start, isMethod);
        return End(
            new FunctionStatement
            {
                Line = start.Line,
                Column = start.Column,
                NamePath = path,
                IsMethod = isMethod,
                Function = function,
            }
        );
    }

    private LuaStatement ParseLocal(LuaToken start)
    {
        Next();
        if (Accept(LuaTokenKind.Function))
        {
            string name = Expect(LuaTokenKind.Name, "<name>").Text;
            var function = ParseFunctionBody(start, isMethod: false);
            return End(
                new LocalFunctionStatement
                {
                    Line = start.Line,
                    Column = start.Column,
                    Name = name,
                    Function = function,
                }
            );
        }
        var names = new List<string> { Expect(LuaTokenKind.Name, "<name>").Text };
        while (Accept(LuaTokenKind.Comma))
            names.Add(Expect(LuaTokenKind.Name, "<name>").Text);
        var values = Accept(LuaTokenKind.Assign) ? ParseExpressionList() : [];
        return End(
            new LocalStatement
            {
                Line = start.Line,
                Column = start.Column,
                Names = names,
                Values = values,
            }
        );
    }

    private ReturnStatement ParseReturn(LuaToken start)
    {
        Next();
        var values = IsBlockEnd(Kind) || Kind == LuaTokenKind.Semicolon ? [] : ParseExpressionList();
        Accept(LuaTokenKind.Semicolon);
        return End(
            new ReturnStatement
            {
                Line = start.Line,
                Column = start.Column,
                Values = values,
            }
        );
    }

    private BreakStatement ParseBreak(LuaToken start)
    {
        Next();
        return End(new BreakStatement { Line = start.Line, Column = start.Column });
    }

    private LuaStatement ParseExpressionStatement(LuaToken start)
    {
        var first = ParseSuffixedExpression();
        if (Kind is LuaTokenKind.Assign or LuaTokenKind.Comma)
        {
            var targets = new List<LuaExpression> { Assignable(first) };
            while (Accept(LuaTokenKind.Comma))
                targets.Add(Assignable(ParseSuffixedExpression()));
            Expect(LuaTokenKind.Assign, "=");
            var values = ParseExpressionList();
            return End(
                new AssignStatement
                {
                    Line = start.Line,
                    Column = start.Column,
                    Targets = targets,
                    Values = values,
                }
            );
        }
        if (first is CallExpression or MethodCallExpression)
            return End(
                new CallStatement
                {
                    Line = start.Line,
                    Column = start.Column,
                    Call = first,
                }
            );
        throw new FormatException("syntax error");
    }

    private static LuaExpression Assignable(LuaExpression expression) =>
        expression is NameExpression or MemberExpression or IndexExpression
            ? expression
            : throw new FormatException("cannot assign");

    private FunctionExpression ParseFunctionBody(LuaToken start, bool isMethod)
    {
        Expect(LuaTokenKind.LeftParen, "(");
        var parameters = new List<string>();
        if (isMethod)
            parameters.Add("self");
        bool vararg = false;
        if (Kind != LuaTokenKind.RightParen)
        {
            while (true)
            {
                if (Accept(LuaTokenKind.Ellipsis))
                {
                    vararg = true;
                    break;
                }
                parameters.Add(Expect(LuaTokenKind.Name, "<name>").Text);
                if (!Accept(LuaTokenKind.Comma))
                    break;
            }
        }
        var close = Expect(LuaTokenKind.RightParen, ")");
        var body = ParseNestedBlock();
        ExpectClose(LuaTokenKind.End, "end", body);
        return End(
            new FunctionExpression
            {
                Line = start.Line,
                Column = start.Column,
                Parameters = parameters,
                IsVararg = vararg,
                Body = body,
                BodyLine = close.EndLine,
                BodyColumn = close.EndColumn,
            }
        );
    }

    private List<LuaExpression> ParseExpressionList()
    {
        var list = new List<LuaExpression> { ParseExpression() };
        while (Accept(LuaTokenKind.Comma))
            list.Add(ParseExpression());
        return list;
    }

    private static (int Left, int Right)? BinaryPriority(LuaTokenKind kind) =>
        kind switch
        {
            LuaTokenKind.Plus or LuaTokenKind.Minus => (6, 6),
            LuaTokenKind.Star or LuaTokenKind.Slash or LuaTokenKind.Percent => (7, 7),
            LuaTokenKind.Caret => (10, 9),
            LuaTokenKind.Concat => (5, 4),
            LuaTokenKind.Equal
            or LuaTokenKind.NotEqual
            or LuaTokenKind.Less
            or LuaTokenKind.LessEqual
            or LuaTokenKind.Greater
            or LuaTokenKind.GreaterEqual => (3, 3),
            LuaTokenKind.And => (2, 2),
            LuaTokenKind.Or => (1, 1),
            _ => null,
        };

    private LuaExpression ParseExpression(int limit = 0)
    {
        EnterLevel();
        try
        {
            return ParseExpressionLevel(limit);
        }
        finally
        {
            _nesting--;
        }
    }

    private LuaExpression ParseExpressionLevel(int limit)
    {
        var start = Current;
        LuaExpression left;
        if (Kind is LuaTokenKind.Not or LuaTokenKind.Minus or LuaTokenKind.Hash)
        {
            var op = Next().Kind;
            var operand = ParseExpression(UnaryPriority);
            left = End(
                new UnaryExpression
                {
                    Line = start.Line,
                    Column = start.Column,
                    Operator = op,
                    Operand = operand,
                }
            );
        }
        else
        {
            left = ParseSimpleExpression();
        }
        while (BinaryPriority(Kind) is { } priority && priority.Left > limit)
        {
            var op = Next().Kind;
            var right = ParseExpression(priority.Right);
            left = End(
                new BinaryExpression
                {
                    Line = start.Line,
                    Column = start.Column,
                    Operator = op,
                    Left = left,
                    Right = right,
                }
            );
        }
        return left;
    }

    private LuaExpression ParseSimpleExpression()
    {
        var token = Current;
        switch (token.Kind)
        {
            case LuaTokenKind.NumberLiteral:
                Next();
                return End(
                    new NumberExpression
                    {
                        Line = token.Line,
                        Column = token.Column,
                        Text = token.Text,
                    }
                );
            case LuaTokenKind.StringLiteral:
                Next();
                return End(
                    new StringExpression
                    {
                        Line = token.Line,
                        Column = token.Column,
                        Value = token.Text,
                    }
                );
            case LuaTokenKind.Nil:
                Next();
                return End(new NilExpression { Line = token.Line, Column = token.Column });
            case LuaTokenKind.True:
                Next();
                return End(new TrueExpression { Line = token.Line, Column = token.Column });
            case LuaTokenKind.False:
                Next();
                return End(new FalseExpression { Line = token.Line, Column = token.Column });
            case LuaTokenKind.Ellipsis:
                Next();
                return End(new VarargExpression { Line = token.Line, Column = token.Column });
            case LuaTokenKind.LeftBrace:
                return ParseTable();
            case LuaTokenKind.Function:
                Next();
                return ParseFunctionBody(token, isMethod: false);
            default:
                return ParseSuffixedExpression();
        }
    }

    private LuaExpression ParsePrimaryExpression()
    {
        var token = Current;
        if (token.Kind == LuaTokenKind.Name)
        {
            Next();
            return End(
                new NameExpression
                {
                    Line = token.Line,
                    Column = token.Column,
                    Name = token.Text,
                }
            );
        }
        if (token.Kind == LuaTokenKind.LeftParen)
        {
            Next();
            var inner = ParseExpression();
            Expect(LuaTokenKind.RightParen, ")");
            return End(
                new ParenExpression
                {
                    Line = token.Line,
                    Column = token.Column,
                    Inner = inner,
                }
            );
        }
        throw new FormatException("unexpected symbol");
    }

    // A member name on a later line than its '.' or ':' is read as half-typed code, not as a continuation: the
    // corpus never splits a member access across lines, and a typist mid-line always leaves one.
    private string MemberName()
    {
        var name = Expect(LuaTokenKind.Name, "<name>");
        if (name.FirstOnLine)
            throw new FormatException("<name> expected");
        return name.Text;
    }

    private LuaExpression ParseSuffixedExpression()
    {
        var start = Current;
        var expression = ParsePrimaryExpression();
        while (true)
        {
            switch (Kind)
            {
                case LuaTokenKind.Dot:
                {
                    Next();
                    string name = MemberName();
                    expression = End(
                        new MemberExpression
                        {
                            Line = start.Line,
                            Column = start.Column,
                            Target = expression,
                            Name = name,
                        }
                    );
                    break;
                }
                case LuaTokenKind.LeftBracket:
                {
                    Next();
                    var key = ParseExpression();
                    Expect(LuaTokenKind.RightBracket, "]");
                    expression = End(
                        new IndexExpression
                        {
                            Line = start.Line,
                            Column = start.Column,
                            Target = expression,
                            Key = key,
                        }
                    );
                    break;
                }
                case LuaTokenKind.Colon:
                {
                    Next();
                    string method = MemberName();
                    var arguments = ParseCallArguments();
                    expression = End(
                        new MethodCallExpression
                        {
                            Line = start.Line,
                            Column = start.Column,
                            Receiver = expression,
                            Method = method,
                            Arguments = arguments,
                        }
                    );
                    break;
                }
                case LuaTokenKind.LeftParen or LuaTokenKind.LeftBrace or LuaTokenKind.StringLiteral:
                {
                    // Lua 5.1 refuses a call whose '(' starts a new line: "ambiguous syntax".
                    if (Kind == LuaTokenKind.LeftParen && Current.Line != Previous.EndLine)
                        throw new FormatException("ambiguous syntax (function call x new statement)");
                    var arguments = ParseCallArguments();
                    expression = End(
                        new CallExpression
                        {
                            Line = start.Line,
                            Column = start.Column,
                            Callee = expression,
                            Arguments = arguments,
                        }
                    );
                    break;
                }
                default:
                    return expression;
            }
        }
    }

    private List<LuaExpression> ParseCallArguments()
    {
        var token = Current;
        if (token.Kind == LuaTokenKind.StringLiteral)
        {
            Next();
            return
            [
                End(
                    new StringExpression
                    {
                        Line = token.Line,
                        Column = token.Column,
                        Value = token.Text,
                    }
                ),
            ];
        }
        if (token.Kind == LuaTokenKind.LeftBrace)
            return [ParseTable()];
        Expect(LuaTokenKind.LeftParen, "(");
        if (Accept(LuaTokenKind.RightParen))
            return [];
        var arguments = ParseExpressionList();
        Expect(LuaTokenKind.RightParen, ")");
        return arguments;
    }

    private TableExpression ParseTable()
    {
        var start = Expect(LuaTokenKind.LeftBrace, "{");
        var fields = new List<TableField>();
        while (Kind != LuaTokenKind.RightBrace)
        {
            if (Kind == LuaTokenKind.LeftBracket)
            {
                Next();
                var key = ParseExpression();
                Expect(LuaTokenKind.RightBracket, "]");
                Expect(LuaTokenKind.Assign, "=");
                fields.Add(new TableField { Key = key, Value = ParseExpression() });
            }
            else if (Kind == LuaTokenKind.Name && PeekToken(1).Kind == LuaTokenKind.Assign)
            {
                string name = Next().Text;
                Next();
                fields.Add(new TableField { Name = name, Value = ParseExpression() });
            }
            else
            {
                fields.Add(new TableField { Value = ParseExpression() });
            }
            if (!Accept(LuaTokenKind.Comma) && !Accept(LuaTokenKind.Semicolon))
                break;
        }
        Expect(LuaTokenKind.RightBrace, "}");
        return End(
            new TableExpression
            {
                Line = start.Line,
                Column = start.Column,
                Fields = fields,
            }
        );
    }
}
