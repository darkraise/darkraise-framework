namespace Darkraise.Scripting.Parsing;

// Class members: methods, fields, private names and static blocks.
internal sealed partial class Parser
{
    private void ParseClassMember(ClassNode node)
    {
        Token start = _token;
        bool isStatic = false;
        if (IsContextual("static") && !IsMemberNameEnd(PeekToken()))
        {
            isStatic = true;
            Next();
        }
        if (isStatic && _token.Kind == TokenKind.LeftBrace)
        {
            node.Members.Add(ParseStaticBlock(start));
            return;
        }
        // The function's text has its modifiers but not `static`.
        Token functionStart = _token;
        bool isAsync = false;
        MethodKind kind = MethodKind.Method;
        if (_token.Kind == TokenKind.Identifier && !_token.Escaped && _token.Value is "get" or "set" or "async")
        {
            Token next = PeekToken();
            // A field named get before a generator on the next line.
            bool endsHere = _token.Value == "async" ? next.NewlineBefore : next.Kind == TokenKind.Star;
            if (!IsMemberNameEnd(next) && !endsHere)
            {
                if (_token.Value == "async")
                    isAsync = true;
                else
                    kind = _token.Value == "get" ? MethodKind.Getter : MethodKind.Setter;
                Next();
            }
        }
        bool isGenerator = kind == MethodKind.Method && Eat(TokenKind.Star);

        Token keyToken = _token;
        bool isPrivate = keyToken.Kind == TokenKind.PrivateName;
        (Expression key, bool computed) = isPrivate ? (ParsePrivateKey(), false) : ParsePropertyKey();
        bool isField = _token.Kind != TokenKind.LeftParen && kind == MethodKind.Method && !isAsync && !isGenerator;
        string? keyName = computed ? null : (key as StringLiteral)?.Value;
        if (isStatic && keyName == "prototype")
            throw Error("Classes may not have a static property named 'prototype'", key);
        Binding? privateName = isPrivate ? DeclarePrivateName(node, key, isField ? null : kind, isStatic) : null;
        if (isField)
        {
            ParseClassField(node, start, key, computed, isStatic, privateName);
            return;
        }

        FunctionKind functionKind = kind switch
        {
            MethodKind.Getter => FunctionKind.Getter,
            MethodKind.Setter => FunctionKind.Setter,
            _ => FunctionKind.Method,
        };
        bool allowSuperCall = false;
        if (!isStatic && keyName == "constructor")
        {
            if (kind != MethodKind.Method)
                throw Error("Class constructor may not be an accessor", key);
            if (isAsync)
                throw Error("Class constructor may not be an async method", key);
            if (isGenerator)
                throw Error("Class constructor may not be a generator", key);
            if (node.Constructor is not null)
                throw Error("A class may only have one constructor", key);
            kind = MethodKind.Constructor;
            allowSuperCall = node.SuperClass is not null;
            functionKind = allowSuperCall ? FunctionKind.DerivedConstructor : FunctionKind.ClassConstructor;
        }

        FunctionNode function = ParseMethod(functionStart, functionKind, isAsync, isGenerator, allowSuperCall);
        if (kind == MethodKind.Constructor)
            node.Constructor = function;
        var method = new ClassMethod(key, computed, isStatic, kind, function) { PrivateName = privateName };
        if (isPrivate && !isStatic)
            method.FunctionBinding = AddClassValue(node, "method");
        node.Members.Add(Finish(method, start));
    }

    private StringLiteral ParsePrivateKey()
    {
        Token start = _token;
        Next();
        if (start.Value == "#constructor")
        {
            throw Error(
                _token.Kind == TokenKind.LeftParen
                    ? "Class constructor may not be a private method"
                    : "Classes may not have a field named 'constructor'",
                start.Start
            );
        }
        return Finish(new StringLiteral(start.Value!), start);
    }

    // A private name is declared once, or by a getter and a setter that are both static or both not.
    private static Binding DeclarePrivateName(ClassNode node, Expression key, MethodKind? kind, bool isStatic)
    {
        string name = ((StringLiteral)key).Value;
        (MethodKind, bool)? accessor = kind is MethodKind.Getter or MethodKind.Setter ? (kind.Value, isStatic) : null;
        if (node.PrivateNames.TryAdd(name, accessor))
        {
            Binding binding = node.Scope.Add(name, BindingKind.PrivateName);
            // The initializers, functions of their own, read it.
            binding.Captured = true;
            return binding;
        }
        MethodKind other = kind == MethodKind.Getter ? MethodKind.Setter : MethodKind.Getter;
        if (accessor is null || node.PrivateNames[name] != (other, isStatic))
            throw Error($"Identifier '{name}' has already been declared", key);
        node.PrivateNames[name] = null;
        return node.Scope.Find(name)!;
    }

    // A place in the class's scope for a value its initializers read.
    private static Binding AddClassValue(ClassNode node, string what)
    {
        Binding binding = node.Scope.Add($"{what} {node.Scope.Bindings.Count}", BindingKind.ClassValue);
        binding.Captured = true;
        return binding;
    }

    private void ParseClassField(
        ClassNode node,
        in Token start,
        Expression key,
        bool computed,
        bool isStatic,
        Binding? privateName
    )
    {
        if (!computed && key is StringLiteral { Value: "constructor" })
            throw Error("Classes may not have a field named 'constructor'", key);
        FunctionNode initializer = isStatic ? NewInitializer() : node.Initializer ??= NewInitializer();
        List<Label>? labelChain = _labelChain;
        bool allowIn = _allowIn;
        _labelChain = null;
        _allowIn = true;
        FunctionState outer = EnterInitializer(initializer);
        Expression? value = Eat(TokenKind.Assign) ? ParseAssignment() : null;
        LeaveFunction(initializer, outer);
        _labelChain = labelChain;
        _allowIn = allowIn;
        if (!Eat(TokenKind.Semicolon) && !CanInsertSemicolon())
            throw Unexpected(_token);

        var field = new ClassField(key, computed, isStatic, value)
        {
            PrivateName = privateName,
            KeyBinding = computed ? AddClassValue(node, "key") : null,
        };
        if (isStatic)
        {
            field.Initializer = initializer;
            FinishBody(initializer, [Finish(new FieldDefinition(field), start)], start);
        }
        node.Members.Add(Finish(field, start));
    }

    private static FunctionNode NewInitializer() => new(null, FunctionKind.Method, isAsync: false);

    private FunctionState EnterInitializer(FunctionNode initializer)
    {
        FunctionState outer = EnterFunction(initializer, allowSuperProperty: true, allowSuperCall: false, allowNewTarget: true);
        _function.InClassInitializer = true;
        return outer;
    }

    private void FinishBody(FunctionNode function, List<Statement> body, in Token start)
    {
        function.Body = Finish(new BlockStatement(body, null), start);
        Finish(function, start);
    }

    private StaticBlock ParseStaticBlock(in Token start)
    {
        Enter();
        Next();
        FunctionNode function = NewInitializer();
        List<Label>? labelChain = _labelChain;
        bool allowIn = _allowIn;
        _labelChain = null;
        _allowIn = true;
        FunctionState outer = EnterInitializer(function);
        _function.InStaticBlock = true;
        List<Statement> body = [];
        while (_token.Kind != TokenKind.RightBrace)
        {
            if (_token.Kind == TokenKind.EndOfInput)
                throw Unexpected(_token);
            body.Add(ParseStatementListItem());
        }
        LeaveFunction(function, outer);
        _labelChain = labelChain;
        _allowIn = allowIn;
        Next();
        FinishBody(function, body, start);
        Leave();
        return Finish(new StaticBlock(function), start);
    }

    // The instance's initializer: private methods first, so that every field's value can call them.
    private void FinishInitializer(ClassNode node, in Token start)
    {
        List<Statement> body = [];
        foreach (ClassMember member in node.Members)
        {
            if (member is ClassMethod { FunctionBinding: not null } method)
                body.Add(FinishLike(new PrivateMethodDefinition(method), method));
        }
        foreach (ClassMember member in node.Members)
        {
            if (member is ClassField { IsStatic: false } field)
                body.Add(FinishLike(new FieldDefinition(field), field));
        }
        if (body.Count == 0)
            return;
        if (node.Initializer is null)
        {
            node.Initializer = NewInitializer();
            LeaveFunction(node.Initializer, EnterInitializer(node.Initializer));
        }
        FinishBody(node.Initializer, body, start);
        node.InitializerBinding = AddClassValue(node, "initializer");
    }

    // The token after a word that makes the word a member's name, not a modifier: static() {}, get = 1.
    private static bool IsMemberNameEnd(in Token next) =>
        next.Kind is TokenKind.LeftParen or TokenKind.Assign or TokenKind.Semicolon or TokenKind.RightBrace;
}
