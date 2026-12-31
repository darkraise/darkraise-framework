using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Parsing;

internal sealed partial class Parser
{
    // From the `function` keyword (after `async`).
    private FunctionDeclaration ParseFunctionDeclaration(Token start, bool isAsync)
    {
        Next();
        FunctionNode function = ParseFunction(start, isAsync, isExpression: false);
        FunctionDeclaration declaration = Finish(new FunctionDeclaration(function), start);
        if (!_function.Strict && !_scope.IsVarScope && !function.IsAsync && !function.IsGenerator)
            (_function.InBlocks ??= []).Add((declaration, _scope));
        return declaration;
    }

    // Annex B.3.2: a function declared in a block is a variable of the function around it too, unless a `let` there or on the
    // way, or a parameter, has its name.
    private void HoistFromBlocks()
    {
        foreach ((FunctionDeclaration declaration, Scope block) in _function.InBlocks ?? [])
        {
            string name = declaration.Function.Name!.Name;
            Scope scope = block.Parent!;
            bool isFree = name != "arguments";
            for (; isFree && !scope.IsVarScope; scope = scope.Parent!)
            {
                Heap.Step();
                isFree =
                    scope.Find(name) is not { } between
                    || between.Kind == BindingKind.CatchParameter && scope.SimpleCatchParameter;
            }
            if (!isFree || scope.Kind == ScopeKind.FunctionBody && scope.Parent!.Find(name) is not null)
                continue;
            if (scope.Find(name) is not { } existing)
                declaration.Outer = scope.Add(name, BindingKind.Var, fromBlock: true);
            else if (existing.Kind is BindingKind.Var or BindingKind.Function)
                declaration.Outer = existing;
        }
        _function.InBlocks = null;
    }

    // After the `function` keyword: the name, the parameters and the body.
    private FunctionNode ParseFunction(Token start, bool isAsync, bool isExpression)
    {
        bool isGenerator = Eat(TokenKind.Star);
        Identifier? name = null;
        if (_token.Kind == TokenKind.Identifier)
        {
            // An expression's name is a binding inside it, a declaration's one outside.
            (bool inGenerator, bool inStaticBlock) = (_function.InGenerator, _function.InStaticBlock);
            if (isExpression)
                (_function.InGenerator, _function.InStaticBlock) = (isGenerator, false);
            name = ParseBindingIdentifier(lexical: false, inAsync: isExpression ? isAsync : _function.InAsync);
            (_function.InGenerator, _function.InStaticBlock) = (inGenerator, inStaticBlock);
        }
        else if (!isExpression)
            throw Unexpected(_token);

        var function = new FunctionNode(name, FunctionKind.Normal, isAsync, isGenerator);
        Scope? nameScope = null;
        if (!isExpression)
        {
            if (_scope.IsVarScope)
                DeclareVar(name!.Name, BindingKind.Function, name);
            else
                DeclareLexical(name!.Name, BindingKind.Function, name, plainFunction: !isAsync && !isGenerator);
            _scope.HoistedFunctions.Add(function);
        }
        else if (name is not null)
        {
            nameScope = PushScope(ScopeKind.FunctionName);
            nameScope.Add(name.Name, BindingKind.FunctionName);
            function.NameScope = nameScope;
        }
        ParseFunctionRest(function, start, allowSuperProperty: false, allowSuperCall: false);
        if (nameScope is not null)
            PopScope(nameScope);
        return function;
    }

    // A method of an object literal or a class, from its parameters.
    private FunctionNode ParseMethod(Token start, FunctionKind kind, bool isAsync, bool isGenerator, bool allowSuperCall)
    {
        if (_token.Kind != TokenKind.LeftParen)
            throw Unexpected(_token);
        int parameters = _token.Start;
        var function = new FunctionNode(null, kind, isAsync, isGenerator);
        ParseFunctionRest(function, start, allowSuperProperty: true, allowSuperCall);
        if (kind == FunctionKind.Getter && (function.Parameters.Count != 0 || function.Rest is not null))
            throw Error("Getter must not have any formal parameters.", parameters);
        if (kind == FunctionKind.Setter)
        {
            if (function.Rest is not null)
                throw Error("Setter function argument must not be a rest parameter", parameters);
            if (function.Parameters.Count != 1)
                throw Error("Setter must have exactly one formal parameter.", parameters);
        }
        return function;
    }

    private FunctionState EnterFunction(FunctionNode function, bool allowSuperProperty, bool allowSuperCall, bool allowNewTarget)
    {
        FunctionState outer = _function;
        _function = new FunctionState
        {
            Function = function,
            Strict = outer.Strict,
            InAsync = function.IsAsync,
            InGenerator = function.IsGenerator,
            AllowSuperProperty = allowSuperProperty,
            AllowSuperCall = allowSuperCall,
            AllowNewTarget = allowNewTarget,
            InClassInitializer = function.IsArrow && outer.InClassInitializer,
            InStaticBlock = function.IsArrow && outer.InStaticBlock,
        };
        // A class's fields, read one by one, share their initializer's scope.
        if (function.Scope is null)
            function.Scope = PushScope(ScopeKind.Function);
        else
            _scope = function.Scope;
        return outer;
    }

    private void LeaveFunction(FunctionNode function, FunctionState outer)
    {
        function.Strict = _function.Strict;
        PopScope(function.Scope);
        _function = outer;
    }

    private const string AwaitInParameters = "Illegal await-expression in formal parameters of async function";
    private const string YieldInParameters = "Yield expression not allowed in formal parameter";

    private void ParseFunctionRest(FunctionNode function, Token start, bool allowSuperProperty, bool allowSuperCall)
    {
        Enter();
        List<Label>? labelChain = _labelChain;
        bool allowIn = _allowIn;
        _labelChain = null;
        _allowIn = true;
        int parametersEnd = _parametersEnd;
        _parametersEnd = -1;
        FunctionState outer = EnterFunction(function, allowSuperProperty, allowSuperCall, allowNewTarget: true);

        Expect(TokenKind.LeftParen);
        while (_token.Kind != TokenKind.RightParen)
        {
            if (Eat(TokenKind.Ellipsis))
            {
                function.Rest = ParseBindingTarget(lexical: false);
                CheckParametersEnd(parametersEnd);
                if (_token.Kind == TokenKind.Assign)
                    throw Error("Rest parameter may not have a default initializer", _token.Start);
                if (_token.Kind != TokenKind.RightParen)
                    throw Error("Rest parameter must be last formal parameter", _token.Start);
                break;
            }
            function.Parameters.Add(ParseBindingElement(lexical: false));
            if (_token.Kind != TokenKind.Comma)
                CheckParametersEnd(parametersEnd);
            if (_token.Kind != TokenKind.RightParen)
                Expect(TokenKind.Comma);
        }
        CheckParametersEnd(parametersEnd);
        if (function.IsAsync && _function.Await is { } awaited)
            throw Error(AwaitInParameters, awaited);
        if (function.IsGenerator && _function.Yield is { } yielded)
            throw Error(YieldInParameters, yielded);
        Next();
        DeclareParameters(function, strictDuplicates: function.Kind != FunctionKind.Normal);
        ParseFunctionBody(function);

        LeaveFunction(function, outer);
        _labelChain = labelChain;
        _allowIn = allowIn;
        Finish(function, start);
        Leave();
    }

    // Declares the parameters; a name given twice is an error in strict code, in methods and arrow functions, and
    // with any parameter that is not a plain identifier.
    private void DeclareParameters(FunctionNode function, bool strictDuplicates)
    {
        List<Identifier> names = [];
        foreach (Expression parameter in function.Parameters)
        {
            if (parameter is not Identifier)
                function.HasSimpleParameters = false;
            CollectNames(parameter, names);
        }
        if (function.Rest is not null)
        {
            function.HasSimpleParameters = false;
            CollectNames(function.Rest, names);
        }
        function.HasParameterExpressions =
            function.Parameters.Exists(HasExpressions) || function.Rest is not null && HasExpressions(function.Rest);
        foreach (Identifier name in names)
        {
            if (function.Scope.Find(name.Name) is null)
                function.Scope.Add(name.Name, BindingKind.Parameter, startsUnbound: function.HasParameterExpressions);
            else if (strictDuplicates || _function.Strict || !function.HasSimpleParameters)
                throw Error("Duplicate parameter name not allowed in this context", name);
        }
    }

    private void ParseFunctionBody(FunctionNode function)
    {
        Token start = _token;
        Expect(TokenKind.LeftBrace);
        Scope? scope = function.HasParameterExpressions ? PushScope(ScopeKind.FunctionBody) : null;
        List<Statement> body = [];
        ParseDirectivesAndBody(body, TokenKind.RightBrace, onStrict: directive => OnFunctionStrict(function, directive));
        if (scope is { Bindings.Count: > 0 } || _function.CallsEval)
            function.BodyScope = scope;
        Next();
        function.Body = Finish(new BlockStatement(body, null), start);
    }

    // "use strict" in a function's body applies to its name and parameters too.
    private void OnFunctionStrict(FunctionNode function, int directive)
    {
        if (!function.HasSimpleParameters)
            throw Error("Illegal 'use strict' directive in function with non-simple parameter list", directive);
        if (function.Name is { } name && (IsStrictReserved(name.Name) || name.Name is "eval" or "arguments"))
            throw Error(
                IsStrictReserved(name.Name)
                    ? "Unexpected strict mode reserved word"
                    : "Unexpected eval or arguments in strict mode",
                name
            );
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (Expression parameter in function.Parameters)
        {
            var identifier = (Identifier)parameter;
            CheckBindingIdentifier(identifier, lexical: false, function.IsAsync);
            if (!seen.Add(identifier.Name))
                throw Error("Duplicate parameter name not allowed in this context", identifier);
        }
    }

    // Where the `await` and the `yield` read since are, for what may turn out to be an arrow function's parameters.
    private (int? Await, int? Yield) TakeSuspensions()
    {
        (int?, int?) taken = (_function.Await, _function.Yield);
        _function.Await = null;
        _function.Yield = null;
        return taken;
    }

    // Puts back what TakeSuspensions took; `keep` leaves those read since, when nothing was there before.
    private void RestoreSuspensions((int? Await, int? Yield) outer, bool keep)
    {
        _function.Await = keep ? outer.Await ?? _function.Await : outer.Await;
        _function.Yield = keep ? outer.Yield ?? _function.Yield : outer.Yield;
    }

    // From "=>", with the parameters read before it, `suspensions` telling where they have an await or a yield.
    private FunctionExpression ParseArrowFunction(
        List<Expression> items,
        Expression? rest,
        bool isAsync,
        Token start,
        (int? Await, int? Yield) suspensions = default
    )
    {
        (int? awaited, int? yielded) = suspensions;
        if (awaited is { } at && _function.InAsync)
            throw Error(AwaitInParameters, at);
        if (awaited is not null && isAsync)
            throw Error("'await' is not a valid identifier name in an async function", awaited.Value);
        Enter();
        var function = new FunctionNode(null, FunctionKind.Arrow, isAsync);
        List<Label>? labelChain = _labelChain;
        _labelChain = null;
        FunctionState outer = EnterFunction(
            function,
            _function.AllowSuperProperty,
            _function.AllowSuperCall,
            _function.AllowNewTarget
        );
        foreach (Expression item in items)
            function.Parameters.Add(ToBindingPattern(item, isAsync));
        if (rest is not null)
            function.Rest = ToBindingPattern(rest, isAsync);
        if (yielded is not null)
            throw Error(YieldInParameters, yielded.Value);
        DeclareParameters(function, strictDuplicates: true);
        _function.InStaticBlock = false;

        Expect(TokenKind.Arrow);
        if (_token.Kind == TokenKind.LeftBrace)
        {
            bool allowIn = _allowIn;
            _allowIn = true;
            ParseFunctionBody(function);
            _allowIn = allowIn;
        }
        else
            function.ExpressionBody = ParseAssignment();

        LeaveFunction(function, outer);
        // Its parameters may stand in an async arrow function's.
        if (!isAsync)
            _function.Await ??= awaited;
        _labelChain = labelChain;
        Finish(function, start);
        Leave();
        return Finish(new FunctionExpression(function), start);
    }

    // async(a, b) => …, read as a call's arguments first.
    private FunctionExpression ParseArrowFromArguments(
        List<Expression> arguments,
        Token start,
        (int? Await, int? Yield) suspensions
    )
    {
        Expression? rest = null;
        if (arguments.Count > 0 && arguments[^1] is SpreadElement spread && !_spreadWithComma.Contains(spread))
        {
            rest = spread.Argument;
            arguments.RemoveAt(arguments.Count - 1);
        }
        foreach (Expression argument in arguments)
        {
            if (argument is SpreadElement)
                throw Error("Rest parameter must be last formal parameter", argument);
        }
        return ParseArrowFunction(arguments, rest, isAsync: true, start, suspensions);
    }

    private ClassDeclaration ParseClassDeclaration()
    {
        Token start = _token;
        return Finish(new ClassDeclaration(ParseClass(isExpression: false)), start);
    }

    // From the `class` keyword. Class code is strict, its name included.
    private ClassNode ParseClass(bool isExpression)
    {
        Token start = _token;
        Next();
        bool strict = _function.Strict;
        _function.Strict = true;
        Identifier? name = null;
        if (_token.Kind == TokenKind.Identifier)
            name = ParseBindingIdentifier(lexical: true, _function.InAsync);
        else if (!isExpression)
            throw Unexpected(_token);
        if (!isExpression)
        {
            _function.Strict = strict;
            DeclareLexical(name!.Name, BindingKind.Class, name);
            _function.Strict = true;
        }

        Scope scope = PushScope(ScopeKind.Class);
        Binding? inner = name is null ? null : scope.Add(name.Name, BindingKind.ClassName);
        Expression? superClass = null;
        if (Eat(TokenKind.Extends))
        {
            Enter();
            superClass = ParseLeftHandSide();
            if (IsBareArrow(superClass))
                throw Error("Unexpected token '=>'", superClass);
            Leave();
        }
        var node = new ClassNode(name, superClass, scope) { InnerBinding = inner };
        Expect(TokenKind.LeftBrace);
        while (!Eat(TokenKind.RightBrace))
        {
            if (Eat(TokenKind.Semicolon))
                continue;
            if (_token.Kind == TokenKind.EndOfInput)
                throw Unexpected(_token);
            ParseClassMember(node);
        }
        FinishInitializer(node, start);
        PopScope(scope);
        _function.Strict = strict;
        return Finish(node, start);
    }
}
