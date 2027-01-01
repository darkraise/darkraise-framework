using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Parsing;

/// <summary>
/// A recursive-descent parser for the language the module's README lists. It stops at the first error.
/// </summary>
/// <remarks>
/// Binary operators are read by precedence climbing, so one nesting level costs a handful of frames. Every recursive
/// entry counts against <see cref="ScriptLimits.MaxNesting"/>, and every node's height is checked against the same
/// cap, so the parser and every later walk over the tree stay within a bounded stack.
/// </remarks>
internal sealed partial class Parser
{
    private readonly string _source;
    private readonly Lexer _lexer;
    private readonly ScriptLimits _limits;
    private readonly int _mostNesting;
    private readonly bool _isModule;
    private readonly HeightVisitor _heights = new();
    private Token _token;
    private Token _previous;
    private int _depth;
    private Scope _scope = null!;
    private FunctionState _function;
    private bool _allowIn = true;

    // The first thing read that only a pattern may hold, or more than once, not yet taken into one: a `{a = 1}`
    // shorthand initializer, or a second `__proto__: value`.
    private CoverError? _coverError;

    // The labels that apply to the statement being read, when it follows them directly.
    private List<Label>? _labelChain;

    private Parser(string source, ScriptLimits limits, CancellationToken cancellationToken, bool isModule = false)
    {
        _source = source;
        _limits = limits;
        _mostNesting = DeepCode.MostNesting(limits);
        _lexer = new Lexer(source, cancellationToken) { IsModule = isModule };
        _isModule = isModule;
    }

    private sealed record CoverError(int Offset, string Message);

    private sealed class Label(string name)
    {
        public string Name { get; } = name;

        public bool IsLoop { get; set; }
    }

    // What the code being read may contain; saved and replaced at each function.
    private struct FunctionState
    {
        // The functions declared in blocks of it, which may become variables of its own; null for none.
        public List<(FunctionDeclaration Declaration, Scope Block)>? InBlocks;

        public FunctionNode? Function;
        public bool Strict;
        public bool InAsync;
        public bool InGenerator;
        public bool AllowSuperProperty;
        public bool AllowSuperCall;
        public bool AllowNewTarget;
        public bool InIteration;
        public bool InSwitch;
        public List<Label>? Labels;

        // A field's initializer or a static block, and the arrow functions in it.
        public bool InClassInitializer;

        // A static block, and the parameters of the arrow functions in it.
        public bool InStaticBlock;

        // A call that may be a direct eval was read in it.
        public bool CallsEval;

        // Where `await` was read in what may turn out to be an arrow function's parameters, or is an async function's.
        public int? Await;

        // The same for `yield`.
        public int? Yield;
    }

    public static ScriptProgram Parse(string source, ScriptLimits limits, CancellationToken cancellationToken)
    {
        var parser = new Parser(source, limits, cancellationToken);
        ScriptProgram program = parser.ParseProgram();
        ScopeResolver.Resolve(program);
        return program;
    }

    // An event handler attribute's text as the body of a function of these parameters: a program whose only statement
    // is the function. The text cannot leave the body, as it could if a function's text were written around it.
    public static ScriptProgram ParseHandler(
        string source,
        string name,
        IReadOnlyList<string> parameters,
        ScriptLimits limits,
        CancellationToken cancellationToken
    )
    {
        var parser = new Parser(source, limits, cancellationToken);
        ScriptProgram program = parser.ParseHandlerProgram(name, parameters);
        ScopeResolver.Resolve(program);
        return program;
    }

    // A module's text as a function of import.meta: a program whose only statement is the function.
    public static ScriptProgram ParseModule(string source, ScriptLimits limits, CancellationToken cancellationToken)
    {
        var parser = new Parser(source, limits, cancellationToken, isModule: true);
        ScriptProgram program = parser.ParseModuleProgram();
        ScopeResolver.Resolve(program);
        return program;
    }

    private ScriptProgram ParseHandlerProgram(string name, IReadOnlyList<string> parameters)
    {
        _scope = new Scope(ScopeKind.Program, null, null);
        Next();
        Token start = _token;
        var function = new FunctionNode(Finish(new Identifier(name), start), FunctionKind.Normal, isAsync: false);
        FunctionState outer = EnterFunction(function, allowSuperProperty: false, allowSuperCall: false, allowNewTarget: true);
        foreach (string parameter in parameters)
            function.Parameters.Add(Finish(new Identifier(parameter), start));
        DeclareParameters(function, strictDuplicates: false);
        List<Statement> body = [];
        ParseDirectivesAndBody(body, TokenKind.EndOfInput, onStrict: directive => OnFunctionStrict(function, directive));
        function.Body = Finish(new BlockStatement(body, null), start);
        LeaveFunction(function, outer);
        Finish(function, start);
        Statement statement = Finish(new ExpressionStatement(Finish(new FunctionExpression(function), start)), start);
        return Finish(new ScriptProgram([statement], strict: false, _scope), start);
    }

    private ScriptProgram ParseProgram()
    {
        _scope = new Scope(ScopeKind.Program, null, null);
        _lexer.SkipHashbang();
        Next();
        List<Statement> body = [];
        ParseDirectivesAndBody(body, TokenKind.EndOfInput, onStrict: null);
        var program = new ScriptProgram(body, _function.Strict, _scope);
        program.Start = 0;
        program.Line = 1;
        program.Column = 1;
        program.End = _source.Length;
        SetHeight(program);
        return program;
    }

    // The statements of a program or function body up to `end`, reading its directive prologue: "use strict" makes
    // the rest strict, and onStrict re-checks what was read before it.
    private void ParseDirectivesAndBody(List<Statement> body, TokenKind end, Action<int>? onStrict)
    {
        bool prologue = true;
        bool strictSeen = false;
        int octalDirective = -1;
        while (_token.Kind != end)
        {
            if (_token.Kind == TokenKind.EndOfInput)
                throw Unexpected(_token);
            Token first = _token;
            Statement statement = ParseStatementListItem();
            body.Add(statement);
            if (!prologue)
                continue;
            if (
                statement is ExpressionStatement { Expression: StringLiteral literal }
                && first.Kind == TokenKind.String
                && !literal.IsInParentheses
                && literal.End == first.End
            )
            {
                if (first.LegacyOctal && octalDirective < 0)
                    octalDirective = first.Start;
                string raw = _source[(first.Start + 1)..(first.End - 1)];
                if (raw == "use strict" && !strictSeen)
                {
                    strictSeen = true;
                    if (octalDirective >= 0)
                        throw Error("Octal escape sequences are not allowed in strict mode.", octalDirective);
                    _function.Strict = true;
                    onStrict?.Invoke(first.Start);
                }
            }
            else
                prologue = false;
        }
        HoistFromBlocks();
    }

    // Tokens.

    private void Next()
    {
        _previous.Follow(in _token);
        _lexer.Read(out _token);
    }

    private Token PeekToken()
    {
        Lexer.State state = _lexer.Save();
        Token next = _lexer.Next();
        _lexer.Restore(state);
        return next;
    }

    private void Expect(TokenKind kind)
    {
        if (_token.Kind != kind)
            throw Unexpected(_token);
        Next();
    }

    private bool Eat(TokenKind kind)
    {
        if (_token.Kind != kind)
            return false;
        Next();
        return true;
    }

    private bool IsContextual(string word) => _token.Kind == TokenKind.Identifier && !_token.Escaped && _token.Value == word;

    // A statement ends at ";", or where automatic semicolon insertion puts one: before "}", at the end, or before a
    // token on a new line.
    private void ConsumeSemicolon()
    {
        if (Eat(TokenKind.Semicolon))
            return;
        if (_token.Kind is TokenKind.RightBrace or TokenKind.EndOfInput || _token.NewlineBefore)
            return;
        if (_previous is { Kind: TokenKind.Identifier, Escaped: false, Value: "await" } && !_function.InAsync)
            throw Error("await is only valid in async functions and the top level bodies of modules", _previous.Start);
        throw Unexpected(_token);
    }

    private bool CanInsertSemicolon() =>
        _token.Kind is TokenKind.Semicolon or TokenKind.RightBrace or TokenKind.EndOfInput || _token.NewlineBefore;

    // Nesting.

    private void Enter()
    {
        if (++_depth > _mostNesting)
            throw NestingError(_token.Start);
        Interpreter.EnsureStack();
    }

    private void Leave() => _depth--;

    private T Finish<T>(T node, in Token start)
        where T : Node
    {
        node.Start = start.Start;
        node.Line = start.Line;
        node.Column = start.Column;
        node.End = Math.Max(_previous.End, start.End);
        SetHeight(node);
        return node;
    }

    // A node made from another, as a pattern is from the expression it was read as.
    private T FinishLike<T>(T node, Node like)
        where T : Node
    {
        node.Start = like.Start;
        node.Line = like.Line;
        node.Column = like.Column;
        node.End = like.End;
        SetHeight(node);
        return node;
    }

    // About what a node takes, its lists and its place in its parent among it.
    private const int NodeBytes = 96;

    private sealed class HeightVisitor : NodeVisitor
    {
        internal int Tallest { get; set; }

        public override void Take(Node? child)
        {
            if (child is not null && child.Height > Tallest)
                Tallest = child.Height;
        }
    }

    private void SetHeight(Node node)
    {
        Heap.Allocate(NodeBytes);
        _heights.Tallest = 0;
        node.ShowChildren(_heights);
        node.Height = _heights.Tallest + 1;
        if (node.Height > _mostNesting)
            throw NestingError(node.Start);
    }

    // Errors.

    private ScriptSyntaxException Error(string message, int offset) => _lexer.Error(message, offset);

    private static ScriptSyntaxException Error(string message, Node node) =>
        new(ScriptErrorKind.Syntax, message, node.Line, node.Column);

    private Exception NestingError(int offset)
    {
        if (_mostNesting < _limits.MaxNesting)
            return new DeepCodeException();
        (int line, int column) = _lexer.PositionOf(offset);
        return new ScriptSyntaxException(
            ScriptErrorKind.Limit,
            $"The script nests deeper than {_limits.MaxNesting} levels",
            line,
            column
        );
    }

    // V8's wording for the token the grammar did not expect.
    private ScriptSyntaxException Unexpected(in Token token)
    {
        string message = token.Kind switch
        {
            TokenKind.EndOfInput => "Unexpected end of input",
            TokenKind.Identifier when _function.Strict && IsStrictReserved(token.Value!) =>
                "Unexpected strict mode reserved word",
            TokenKind.Identifier or TokenKind.PrivateName => $"Unexpected identifier '{token.Value}'",
            TokenKind.Number => "Unexpected number",
            TokenKind.String => "Unexpected string",
            TokenKind.Template => "Unexpected template string",
            TokenKind.Enum => "Unexpected reserved word",
            TokenKind.EscapedKeyword => "Keyword must not contain escaped characters",
            _ => $"Unexpected token '{Text(token)}'",
        };
        return Error(message, token.Start);
    }

    private string Text(in Token token)
    {
        int length = Math.Min(token.End - token.Start, 40);
        return _source.Substring(token.Start, length);
    }

    private static bool IsStrictReserved(string name) =>
        name is "implements" or "interface" or "let" or "package" or "private" or "protected" or "public" or "static" or "yield";

    // Scopes and declarations.

    private Scope PushScope(ScopeKind kind)
    {
        _scope = new Scope(kind, _scope, _function.Function);
        return _scope;
    }

    private void PopScope(Scope scope) => _scope = scope.Parent!;

    // A var declaration, or a function declaration at a function's or the program's top level, hoists to the var
    // scope; it may not pass a lexical declaration of the same name on its way.
    private Binding DeclareVar(string name, BindingKind kind, Node at)
    {
        Scope scope = _scope;
        while (!scope.IsVarScope)
        {
            Binding? found = scope.Find(name);
            // Annex B: `catch (e) { var e; }` is allowed when the parameter is a plain identifier.
            if (found is not null && !(found.Kind == BindingKind.CatchParameter && scope.SimpleCatchParameter))
                throw Error($"Identifier '{name}' has already been declared", at);
            scope.AddVarName(name);
            scope = scope.Parent!;
        }
        scope.AddVarName(name);
        Binding? existing = scope.Find(name);
        if (existing is null)
            return scope.Add(name, kind);
        // A module's own functions are lexical declarations: a second one, or a var, of the name is refused.
        bool redeclared =
            scope.Function is { IsModule: true } && (kind == BindingKind.Function || existing.Kind == BindingKind.Function);
        if (existing.IsLexical || existing.Kind == BindingKind.Import || redeclared)
            throw Error($"Identifier '{name}' has already been declared", at);
        if (kind == BindingKind.Function && existing.Kind == BindingKind.Var)
            existing.Kind = BindingKind.Function;
        return existing;
    }

    private Binding DeclareLexical(string name, BindingKind kind, Node at, bool plainFunction = false)
    {
        if (name == "let" && kind is BindingKind.Let or BindingKind.Const or BindingKind.Class)
            throw Error("let is disallowed as a lexically bound name", at);
        Binding? existing = _scope.Find(name);
        if (existing is not null)
        {
            // Annex B: sloppy blocks may declare a function twice, but not an async function or a generator.
            bool sloppyFunctions = !_function.Strict && plainFunction && existing.IsPlainFunction && !_scope.IsVarScope;
            if (!sloppyFunctions)
                throw Error($"Identifier '{name}' has already been declared", at);
            return existing;
        }
        if (_scope.HasVarName(name) || _scope.Kind == ScopeKind.FunctionBody && _scope.Parent!.Find(name) is not null)
            throw Error($"Identifier '{name}' has already been declared", at);
        return _scope.Add(name, kind, plainFunction: plainFunction);
    }

    // Declares every identifier of a binding pattern.
    private void DeclarePattern(Expression pattern, BindingKind kind)
    {
        switch (pattern)
        {
            case Identifier identifier:
                if (kind is BindingKind.Var)
                    DeclareVar(identifier.Name, kind, identifier);
                else
                    DeclareLexical(identifier.Name, kind, identifier);
                break;
            case AssignmentPattern assignment:
                DeclarePattern(assignment.Target, kind);
                break;
            case ArrayPattern array:
                foreach (Expression? element in array.Elements)
                {
                    if (element is not null)
                        DeclarePattern(element, kind);
                }
                if (array.Rest is not null)
                    DeclarePattern(array.Rest, kind);
                break;
            case ObjectPattern obj:
                foreach (PatternProperty property in obj.Properties)
                    DeclarePattern(property.Value, kind);
                if (obj.Rest is not null)
                    DeclarePattern(obj.Rest, kind);
                break;
        }
    }

    private static bool HasExpressions(Expression pattern) =>
        pattern switch
        {
            AssignmentPattern => true,
            ArrayPattern array => array.Elements.Exists(e => e is not null && HasExpressions(e))
                || array.Rest is not null && HasExpressions(array.Rest),
            ObjectPattern obj => obj.Properties.Exists(p => p.Computed || HasExpressions(p.Value)),
            _ => false,
        };

    private static void CollectNames(Expression pattern, List<Identifier> names)
    {
        switch (pattern)
        {
            case Identifier identifier:
                names.Add(identifier);
                break;
            case AssignmentPattern assignment:
                CollectNames(assignment.Target, names);
                break;
            case ArrayPattern array:
                foreach (Expression? element in array.Elements)
                {
                    if (element is not null)
                        CollectNames(element, names);
                }
                if (array.Rest is not null)
                    CollectNames(array.Rest, names);
                break;
            case ObjectPattern obj:
                foreach (PatternProperty property in obj.Properties)
                    CollectNames(property.Value, names);
                if (obj.Rest is not null)
                    CollectNames(obj.Rest, names);
                break;
        }
    }
}
