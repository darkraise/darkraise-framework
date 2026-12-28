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
        _exportNames = new HashSet<string>(StringComparer.Ordinal);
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

    // The names a module exports, each once.
    private HashSet<string>? _exportNames;

    private void AddExport(string name, Node at)
    {
        if (!_exportNames!.Add(name))
            throw Error($"Duplicate export of '{name}'", at);
    }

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
                AddExport("default", Finish(new EmptyStatement(), _token));
                Next();
                body.Add(ParseExportDefault());
                return;
            case TokenKind.Var or TokenKind.Const or TokenKind.Class or TokenKind.Function:
            case TokenKind.Identifier when _token.Value is "let" or "async" && !_token.Escaped:
                int declared = _scope.Bindings.Count;
                Statement declaration = ParseStatementListItem();
                body.Add(declaration);
                foreach (Binding binding in _scope.Bindings.Skip(declared))
                    AddExport(binding.Name, declaration);
                return;
            default:
                throw Error("Unexpected token 'export'", start.Start);
        }
    }

    // { a, b as c }: `from` after it makes it an import.
    private void ParseExportNames(in Token start, List<Identifier> exported)
    {
        Token? reserved = null;
        Next();
        while (!Eat(TokenKind.RightBrace))
        {
            Token name = _token;
            if (name.Kind != TokenKind.Identifier)
                reserved ??= name;
            string local = ParseModuleExportName();
            Identifier reference = Finish(new Identifier(local), name);
            exported.Add(reference);
            if (IsContextual("as"))
            {
                Next();
                local = ParseModuleExportName();
            }
            AddExport(local, reference);
            if (_token.Kind != TokenKind.RightBrace)
                Expect(TokenKind.Comma);
        }
        if (IsContextual("from"))
            throw ImportError(start);
        if (reserved is { } word)
        {
            throw Error(
                word.Kind == TokenKind.String
                    ? "String literal module export names must be followed by a 'from' clause"
                    : "Unexpected reserved word",
                word.Start
            );
        }
        ConsumeSemicolon();
    }

    private string ParseModuleExportName()
    {
        if (_token.Kind != TokenKind.String)
            return ParseIdentifierName();
        string name = _token.Value!;
        Next();
        return name;
    }

    private Statement ParseExportDefault()
    {
        Token start = _token;
        Lexer.State state = _lexer.Save();
        Token next = _lexer.Next();
        bool isDeclaration = _token.Kind is TokenKind.Function or TokenKind.Class;
        if (IsContextual("async") && next is { Kind: TokenKind.Function, NewlineBefore: false })
        {
            isDeclaration = true;
            next = _lexer.Next();
        }
        _lexer.Restore(state);
        if (isDeclaration && next.Kind == TokenKind.Identifier)
            return ParseStatementListItem();
        // Without a name it is a declaration still: a parenthesis after it is no call of it.
        Expression value = isDeclaration ? ParsePrimary() : ParseAssignment();
        if (!isDeclaration)
            ConsumeSemicolon();
        return Finish(new ExpressionStatement(value), start);
    }
}
