namespace Darkraise.Scripting.Parsing;

// Modules without imports: an inline script of type module, whose exports nobody can read.
internal sealed partial class Parser
{
    // The function's parameter that holds import.meta, under a name no script can write.
    private const string ImportMeta = "import.meta";

    private ScriptProgram ParseModuleProgram()
    {
        _scope = new Scope(ScopeKind.Program, null, null);
        _function.Strict = true;
        _lexer.SkipHashbang();
        Next();
        Token start = _token;
        var function = new FunctionNode(null, FunctionKind.Normal, isAsync: true) { IsModule = true };
        FunctionState outer = EnterFunction(function, allowSuperProperty: false, allowSuperCall: false, allowNewTarget: false);
        function.Parameters.Add(Finish(new Identifier(ImportMeta), start));
        DeclareParameters(function, strictDuplicates: true);
        List<Statement> body = [];
        List<Identifier> exported = [];
        while (_token.Kind != TokenKind.EndOfInput)
        {
            switch (_token.Kind)
            {
                case TokenKind.Import when PeekToken().Kind is not (TokenKind.LeftParen or TokenKind.Dot):
                    throw ImportError(_token);
                case TokenKind.Export:
                    ParseExport(body, exported);
                    break;
                default:
                    body.Add(ParseStatementListItem());
                    break;
            }
        }
        foreach (Identifier name in exported)
        {
            if (function.Scope.Find(name.Name) is null)
                throw Error($"Export '{name.Name}' is not defined in module", name);
        }
        function.Body = Finish(new BlockStatement(body, null), start);
        LeaveFunction(function, outer);
        Finish(function, start);
        Statement statement = Finish(new ExpressionStatement(Finish(new FunctionExpression(function), start)), start);
        return Finish(new ScriptProgram([statement], strict: true, _scope), start);
    }

    private static ScriptSyntaxException ImportError(in Token at) =>
        new(ScriptErrorKind.Syntax, "Modules are not imported, so the module script does not run.", at.Line, at.Column)
        {
            IsImport = true,
        };

    // What is exported is declared or evaluated, and no more.
    private void ParseExport(List<Statement> body, List<Identifier> exported)
    {
        Token start = _token;
        Next();
        switch (_token.Kind)
        {
            case TokenKind.Star:
                throw ImportError(start);
            case TokenKind.LeftBrace:
                ParseExportNames(start, exported);
                return;
            case TokenKind.Default:
                Next();
                body.Add(ParseExportDefault());
                return;
            case TokenKind.Var or TokenKind.Const or TokenKind.Class or TokenKind.Function:
            case TokenKind.Identifier when _token.Value is "let" or "async" && !_token.Escaped:
                body.Add(ParseStatementListItem());
                return;
            default:
                throw Error("Unexpected token 'export'", start.Start);
        }
    }

    // { a, b as c }: `from` after it makes it an import.
    private void ParseExportNames(in Token start, List<Identifier> exported)
    {
        Next();
        while (!Eat(TokenKind.RightBrace))
        {
            Token name = _token;
            ParseModuleExportName();
            exported.Add(Finish(new Identifier(name.Value!), name));
            if (IsContextual("as"))
            {
                Next();
                ParseModuleExportName();
            }
            if (_token.Kind != TokenKind.RightBrace)
                Expect(TokenKind.Comma);
        }
        if (IsContextual("from"))
            throw ImportError(start);
        ConsumeSemicolon();
    }

    private void ParseModuleExportName()
    {
        if (_token.Kind == TokenKind.String)
            Next();
        else
            ParseIdentifierName();
    }

    private Statement ParseExportDefault()
    {
        Token start = _token;
        Token next = PeekToken();
        bool isDeclaration = _token.Kind switch
        {
            TokenKind.Function or TokenKind.Class => next.Kind == TokenKind.Identifier,
            TokenKind.Identifier => _token.Value == "async" && !_token.Escaped && IsNamedAsyncFunction(),
            _ => false,
        };
        if (isDeclaration)
            return ParseStatementListItem();
        bool isExpression = _token.Kind is not (TokenKind.Function or TokenKind.Class);
        Expression value = ParseAssignment();
        if (isExpression)
            ConsumeSemicolon();
        return Finish(new ExpressionStatement(value), start);
    }

    private bool IsNamedAsyncFunction()
    {
        Lexer.State state = _lexer.Save();
        Token next = _lexer.Next();
        bool named = next.Kind == TokenKind.Function && !next.NewlineBefore && _lexer.Next().Kind == TokenKind.Identifier;
        _lexer.Restore(state);
        return named;
    }
}
