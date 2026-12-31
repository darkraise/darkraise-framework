namespace Darkraise.Scripting.Parsing;

// Code that a script makes from text: eval, and the constructors of functions.
internal sealed partial class Parser
{
    // Where the parameters of the function read next have to end, when it is made from text; else -1.
    private int _parametersEnd = -1;

    // The text of an eval as an arrow function that returns its completion value: a program whose only statement is the
    // function. The names around the call are those of `scope`.
    public static ScriptProgram ParseEval(string source, EvalSyntax syntax, EvalScope? scope, ScriptLimits limits)
    {
        var parser = new Parser(source, limits, CancellationToken.None);
        ScriptProgram program = parser.ParseEvalProgram(syntax);
        ScopeResolver.Resolve(program, scope);
        return program;
    }

    // A function made from its parameters' and its body's text, written into one source as the standard has it. Each part must be
    // valid by itself: the parameters end where their text does, and nothing follows the function.
    public static ScriptProgram ParseFunctionText(string source, int parametersEnd, bool isAsync, ScriptLimits limits)
    {
        var parser = new Parser(source, limits, CancellationToken.None) { _parametersEnd = parametersEnd };
        ScriptProgram program = parser.ParseFunctionProgram(isAsync);
        ScopeResolver.Resolve(program);
        return program;
    }

    private ScriptProgram ParseEvalProgram(EvalSyntax syntax)
    {
        _scope = new Scope(ScopeKind.Program, null, null);
        _function.Strict = syntax.Strict;
        _function.InClassInitializer = syntax.InClassInitializer;
        _lexer.SkipHashbang();
        Next();
        Token start = _token;
        var function = new FunctionNode(null, FunctionKind.Arrow, isAsync: false) { IsEval = true };
        FunctionState outer = EnterFunction(function, syntax.AllowSuperProperty, syntax.AllowSuperCall, syntax.AllowNewTarget);
        List<Statement> body = [];
        ParseDirectivesAndBody(body, TokenKind.EndOfInput, onStrict: null);
        function.Body = Finish(new BlockStatement(body, null), start);
        LeaveFunction(function, outer);
        return ProgramOf(function, start);
    }

    private ScriptProgram ParseFunctionProgram(bool isAsync)
    {
        _scope = new Scope(ScopeKind.Program, null, null);
        Next();
        Token start = _token;
        if (isAsync)
            Next();
        Next();
        bool isGenerator = Eat(TokenKind.Star);
        Token name = _token;
        Next();
        var function = new FunctionNode(Finish(new Identifier(name.Value!), name), FunctionKind.Normal, isAsync, isGenerator);
        ParseFunctionRest(function, start, allowSuperProperty: false, allowSuperCall: false);
        if (_token.Kind != TokenKind.EndOfInput)
            throw Unexpected(_token);
        return ProgramOf(function, start);
    }

    private ScriptProgram ProgramOf(FunctionNode function, in Token start)
    {
        Finish(function, start);
        Statement statement = Finish(new ExpressionStatement(Finish(new FunctionExpression(function), start)), start);
        return Finish(new ScriptProgram([statement], strict: false, _scope), start);
    }

    private void CheckParametersEnd(int expected)
    {
        if (expected < 0 || _token.Start == expected)
            return;
        throw Error(
            _token.Start < expected ? "Arg string terminates parameters early" : "Unexpected end of arg string",
            _token.Start
        );
    }

    private EvalSyntax EvalHere()
    {
        _function.CallsEval = true;
        return new EvalSyntax(
            _function.Strict,
            _function.AllowSuperProperty,
            _function.AllowSuperCall,
            _function.AllowNewTarget,
            _function.InClassInitializer
        );
    }
}
