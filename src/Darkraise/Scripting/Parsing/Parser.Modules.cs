namespace Darkraise.Scripting.Parsing;

// Modules: the text is the body of a function, async when `await` stands at its top level, whose scope holds the module's
// bindings; its imports and exports are listed apart (ModuleSyntax).
internal sealed partial class Parser
{
    // The function's parameter that holds import.meta, under a name no script can write.
    private const string ImportMeta = "import.meta";

    private readonly record struct NamedExport(string Name, string Local, Node At);

    private ModuleSyntax _module = null!;
    private readonly Dictionary<(string, string?), int> _moduleRequests = [];

    // The names the module exports, each once.
    private readonly HashSet<string> _exportNames = new(StringComparer.Ordinal);

    // `export { a }`, whose binding may be declared further down.
    private readonly List<NamedExport> _namedExports = [];

    private ScriptProgram ParseModuleProgram()
    {
        _module = new ModuleSyntax();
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
        while (_token.Kind != TokenKind.EndOfInput)
        {
            switch (_token.Kind)
            {
                case TokenKind.Import when PeekToken().Kind is not (TokenKind.LeftParen or TokenKind.Dot):
                    ParseImportDeclaration();
                    break;
                case TokenKind.Export:
                    ParseExport(body);
                    break;
                default:
                    body.Add(ParseStatementListItem());
                    break;
            }
        }
        foreach (NamedExport export in _namedExports)
        {
            Binding local = function.Scope.Find(export.Local) is { Kind: not BindingKind.Parameter } found
                ? found
                : throw Error($"Export '{export.Local}' is not defined in module", export.At);
            AddLocalExport(export.Name, local, export.At);
        }
        function.Body = Finish(new BlockStatement(body, null), start);
        function.IsAsync = _module.HasAwait;
        LeaveFunction(function, outer);
        Finish(function, start);
        Statement statement = Finish(new ExpressionStatement(Finish(new FunctionExpression(function), start)), start);
        return Finish(new ScriptProgram([statement], strict: true, _scope) { Module = _module }, start);
    }

    // Import declarations.

    private void ParseImportDeclaration()
    {
        Token start = _token;
        Next();
        if (_token.Kind == TokenKind.String)
        {
            ParseModuleRequest(start.Start);
            return;
        }
        var bindings = new List<(string? Name, Identifier Local)>();
        bool more = true;
        if (_token.Kind == TokenKind.Identifier)
        {
            bindings.Add(("default", ParseBindingIdentifier(lexical: true, inAsync: true)));
            more = Eat(TokenKind.Comma);
        }
        if (more && Eat(TokenKind.Star))
        {
            ExpectContextual("as");
            bindings.Add((null, ParseBindingIdentifier(lexical: true, inAsync: true)));
        }
        else if (more)
            ParseImportNames(bindings);
        ExpectContextual("from");
        int request = ParseModuleRequest(start.Start);
        foreach ((string? name, Identifier local) in bindings)
        {
            DeclareLexical(local.Name, BindingKind.Import, local);
            _scope.Find(local.Name)!.ImportIndex = _module.Imports.Count;
            _module.Imports.Add(new ImportSyntax(request, name, local.Start));
        }
    }

    // { a, b as c, "d" as e }
    private void ParseImportNames(List<(string? Name, Identifier Local)> bindings)
    {
        Expect(TokenKind.LeftBrace);
        while (!Eat(TokenKind.RightBrace))
        {
            Token at = _token;
            string name = ParseModuleExportName();
            Identifier local;
            if (IsContextual("as"))
            {
                Next();
                local = ParseBindingIdentifier(lexical: true, inAsync: true);
            }
            else
            {
                if (at.Kind != TokenKind.Identifier)
                    throw Error("Unexpected reserved word", at.Start);
                local = Finish(new Identifier(name), at);
                CheckBindingIdentifier(local, lexical: true, inAsync: true);
            }
            bindings.Add((name, local));
            if (_token.Kind != TokenKind.RightBrace)
                Expect(TokenKind.Comma);
        }
    }

    // The specifier with its attributes and the end of the statement: the request's index.
    private int ParseModuleRequest(int offset)
    {
        if (_token.Kind != TokenKind.String)
            throw Unexpected(_token);
        string specifier = _token.Value!;
        Next();
        (string? type, string? unknown) = Eat(TokenKind.With) ? ParseImportAttributes() : default;
        ConsumeSemicolon();
        if (!_moduleRequests.TryGetValue((specifier, type), out int index) || unknown is not null)
        {
            _moduleRequests[(specifier, type)] = index = _module.Requests.Count;
            _module.Requests.Add(new ModuleRequestSyntax(specifier, type, unknown, offset));
        }
        return index;
    }

    // { type: "json" }: the type, the only attribute there is, and the first other key.
    private (string? Type, string? Unknown) ParseImportAttributes()
    {
        string? type = null;
        HashSet<string> keys = new(StringComparer.Ordinal);
        string? unknown = null;
        Expect(TokenKind.LeftBrace);
        while (!Eat(TokenKind.RightBrace))
        {
            Token at = _token;
            string key = ParseModuleExportName();
            Expect(TokenKind.Colon);
            if (_token.Kind != TokenKind.String)
                throw Unexpected(_token);
            if (!keys.Add(key))
                throw Error($"Import attribute has duplicate key '{key}'", at.Start);
            if (key == "type")
                type = _token.Value;
            else
                unknown ??= key;
            Next();
            if (_token.Kind != TokenKind.RightBrace)
                Expect(TokenKind.Comma);
        }
        return (type, unknown);
    }

    private void ExpectContextual(string word)
    {
        if (!IsContextual(word))
            throw Unexpected(_token);
        Next();
    }

    // Export declarations.

    private void AddExportName(string name, Node at)
    {
        if (!_exportNames.Add(name))
            throw Error($"Duplicate export of '{name}'", at);
    }

    private void AddLocalExport(string name, Binding local, Node at)
    {
        // What was imported is handed on from where it comes.
        if (local.Kind == BindingKind.Import)
        {
            ImportSyntax import = _module.Imports[local.ImportIndex];
            _module.IndirectExports.Add(new IndirectExportSyntax(name, import.Request, import.Name, at.Start));
            return;
        }
        // It outlives the module's frame.
        local.Captured = true;
        _module.LocalExports.Add((name, local));
    }

    private void ParseExport(List<Statement> body)
    {
        Token start = _token;
        Next();
        switch (_token.Kind)
        {
            case TokenKind.Star:
                ParseExportStar(start);
                return;
            case TokenKind.LeftBrace:
                ParseExportNames(start);
                return;
            case TokenKind.Default:
                Node at = Finish(new EmptyStatement(), _token);
                AddExportName("default", at);
                Next();
                body.Add(ParseExportDefault(at));
                return;
            case TokenKind.Var or TokenKind.Const or TokenKind.Class or TokenKind.Function:
            case TokenKind.Identifier when _token.Value is "let" or "async" && !_token.Escaped:
                List<Identifier> names = [];
                Statement declaration = ParseStatementListItem();
                body.Add(declaration);
                switch (declaration)
                {
                    case VariableDeclaration variables:
                        foreach (VariableDeclarator declarator in variables.Declarations)
                            CollectNames(declarator.Target, names);
                        break;
                    case FunctionDeclaration function:
                        names.Add(function.Function.Name!);
                        break;
                    case ClassDeclaration @class:
                        names.Add(@class.Class.Name!);
                        break;
                    default:
                        throw Error("Unexpected token 'export'", start.Start);
                }
                foreach (Identifier name in names)
                {
                    AddExportName(name.Name, name);
                    AddLocalExport(name.Name, _scope.Find(name.Name)!, name);
                }
                return;
            default:
                throw Error("Unexpected token 'export'", start.Start);
        }
    }

    // * from, * as name from
    private void ParseExportStar(in Token start)
    {
        Next();
        string? name = null;
        Token at = _token;
        if (IsContextual("as"))
        {
            Next();
            at = _token;
            name = ParseModuleExportName();
            AddExportName(name, Finish(new EmptyStatement(), at));
        }
        ExpectContextual("from");
        int request = ParseModuleRequest(start.Start);
        if (name is null)
            _module.StarExports.Add(request);
        else
            _module.IndirectExports.Add(new IndirectExportSyntax(name, request, null, at.Start));
    }

    // { a, b as c }, with or without from
    private void ParseExportNames(in Token start)
    {
        Token? reserved = null;
        List<NamedExport> names = [];
        Next();
        while (!Eat(TokenKind.RightBrace))
        {
            Token at = _token;
            if (at.Kind != TokenKind.Identifier || IsStrictReserved(at.Value!) || at.Value == "await")
                reserved ??= at;
            string local = ParseModuleExportName();
            Node reference = Finish(new EmptyStatement(), at);
            string name = local;
            if (IsContextual("as"))
            {
                Next();
                name = ParseModuleExportName();
            }
            AddExportName(name, reference);
            names.Add(new NamedExport(name, local, reference));
            if (_token.Kind != TokenKind.RightBrace)
                Expect(TokenKind.Comma);
        }
        if (IsContextual("from"))
        {
            Next();
            int request = ParseModuleRequest(start.Start);
            foreach (NamedExport name in names)
                _module.IndirectExports.Add(new IndirectExportSyntax(name.Name, request, name.Local, name.At.Start));
            return;
        }
        if (reserved is { } word)
        {
            throw Error(
                word.Kind == TokenKind.String
                    ? "String literal module export names must be followed by a 'from' clause"
                    : "Unexpected reserved word",
                word.Start
            );
        }
        _namedExports.AddRange(names);
        ConsumeSemicolon();
    }

    private string ParseModuleExportName()
    {
        if (_token.Kind != TokenKind.String)
            return ParseIdentifierName();
        string name = _token.Value!;
        if (!IsWellFormed(name))
            throw Error("Invalid module export name: contains unpaired surrogate character", _token.Start);
        Next();
        return name;
    }

    private static bool IsWellFormed(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i]))
                continue;
            if (i + 1 >= text.Length || !char.IsSurrogatePair(text[i], text[i + 1]))
                return false;
            i++;
        }
        return true;
    }

    private Statement ParseExportDefault(Node at)
    {
        Token start = _token;
        Lexer.State state = _lexer.Save();
        Token next = _lexer.Next();
        TokenKind kind = _token.Kind;
        if (IsContextual("async") && next is { Kind: TokenKind.Function, NewlineBefore: false })
        {
            kind = TokenKind.Function;
            next = _lexer.Next();
        }
        if (kind == TokenKind.Function && next.Kind == TokenKind.Star)
            next = _lexer.Next();
        _lexer.Restore(state);
        bool isDeclaration = kind is TokenKind.Function or TokenKind.Class;
        if (isDeclaration && next.Kind == TokenKind.Identifier)
        {
            Statement declaration = ParseStatementListItem();
            Identifier name = declaration is ClassDeclaration @class
                ? @class.Class.Name!
                : ((FunctionDeclaration)declaration).Function.Name!;
            AddLocalExport("default", _scope.Find(name.Name)!, name);
            return declaration;
        }
        // Without a name it is a declaration still: a parenthesis after it is no call of it.
        Expression value = isDeclaration ? ParsePrimary() : ParseAssignment();
        if (!isDeclaration)
            ConsumeSemicolon();
        var target = Finish(new Identifier(ModuleSyntax.DefaultBinding), start);
        if (kind == TokenKind.Function)
        {
            FunctionNode function = ((FunctionExpression)value).Function;
            function.Name = target;
            _scope.HoistedFunctions.Add(function);
            AddLocalExport("default", _scope.Add(target.Name, BindingKind.Function), at);
            return Finish(new FunctionDeclaration(function), start);
        }
        AddLocalExport("default", _scope.Add(target.Name, BindingKind.Const), at);
        return Finish(new ExportDefaultStatement(value, target), start);
    }
}
