namespace Darkraise.Scripting.Parsing;

internal sealed partial class Parser
{
    // A statement or a declaration: where a block's, a body's or the program's statements are.
    private Statement ParseStatementListItem()
    {
        switch (_token.Kind)
        {
            case TokenKind.Function:
                return ParseFunctionDeclaration(_token, isAsync: false);
            case TokenKind.Class:
                return ParseClassDeclaration();
            case TokenKind.Const:
                return ParseLexicalStatement(DeclarationKind.Const);
            case TokenKind.Identifier when IsLetDeclaration():
                return ParseLexicalStatement(DeclarationKind.Let);
            case TokenKind.Identifier when IsAsyncFunction():
            {
                Token start = _token;
                Next();
                return ParseFunctionDeclaration(start, isAsync: true);
            }
            default:
                return ParseStatement(FunctionBodies.Labelled);
        }
    }

    // `let` starts a declaration in strict code, or when a binding follows it.
    private bool IsLetDeclaration()
    {
        if (!IsContextual("let"))
            return false;
        Token next = PeekToken();
        return next.Kind is TokenKind.LeftBracket or TokenKind.LeftBrace or TokenKind.Identifier
            || (next.IsKeyword && next.Kind is not (TokenKind.In or TokenKind.Instanceof));
    }

    // `let [` never starts an expression statement; `let x` or `let {` on the same line is a declaration where none
    // may be.
    private bool IsLetInSingleStatement()
    {
        Token next = PeekToken();
        return next.Kind == TokenKind.LeftBracket
            || (next.Kind is TokenKind.Identifier or TokenKind.LeftBrace && !next.NewlineBefore);
    }

    private bool IsAsyncFunction()
    {
        if (!IsContextual("async"))
            return false;
        Token next = PeekToken();
        return next.Kind == TokenKind.Function && !next.NewlineBefore;
    }

    private VariableDeclaration ParseLexicalStatement(DeclarationKind kind)
    {
        Token start = _token;
        Next();
        VariableDeclaration declaration = ParseVariableDeclarations(kind, inFor: false);
        ConsumeSemicolon();
        return Finish(declaration, start);
    }

    // Where sloppy code may have a function declaration as a statement on its own (Annex B.3.2 and B.3.4).
    private enum FunctionBodies
    {
        None,

        // Behind a label.
        Labelled,

        // As an if's branch, with no label.
        Branch,
    }

    private Statement ParseStatement(FunctionBodies functions)
    {
        Enter();
        List<Label>? labels = _labelChain;
        _labelChain = null;
        Statement statement = ParseStatementCore(labels, functions);
        Leave();
        return statement;
    }

    private Statement ParseStatementCore(List<Label>? labels, FunctionBodies functions)
    {
        Token start = _token;
        switch (_token.Kind)
        {
            case TokenKind.LeftBrace:
                return ParseBlock(newScope: true);
            case TokenKind.Semicolon:
                Next();
                return Finish(new EmptyStatement(), start);
            case TokenKind.Var:
            {
                Next();
                VariableDeclaration declaration = ParseVariableDeclarations(DeclarationKind.Var, inFor: false);
                ConsumeSemicolon();
                return Finish(declaration, start);
            }
            case TokenKind.If:
                return ParseIf();
            case TokenKind.For:
                MarkLoop(labels);
                return ParseFor();
            case TokenKind.While:
            {
                MarkLoop(labels);
                Next();
                Expression test = ParseParenthesizedCondition();
                Statement body = ParseLoopBody();
                return Finish(new WhileStatement(test, body), start);
            }
            case TokenKind.Do:
            {
                MarkLoop(labels);
                Next();
                Statement body = ParseLoopBody();
                Expect(TokenKind.While);
                Expression test = ParseParenthesizedCondition();
                // After do-while's ")", a semicolon is inserted even on the same line.
                Eat(TokenKind.Semicolon);
                return Finish(new DoWhileStatement(body, test), start);
            }
            case TokenKind.Continue:
                return ParseContinue();
            case TokenKind.Break:
                return ParseBreak();
            case TokenKind.Return:
            {
                if (_function.Function is null or { IsModule: true } or { IsEval: true } || _function.InStaticBlock)
                    throw Error("Illegal return statement", _token.Start);
                Next();
                Expression? argument = CanInsertSemicolon() ? null : ParseExpression();
                ConsumeSemicolon();
                return Finish(new ReturnStatement(argument), start);
            }
            case TokenKind.Throw:
            {
                Next();
                if (_token.NewlineBefore)
                    throw Error("Illegal newline after throw", _token.Start);
                Expression argument = ParseExpression();
                ConsumeSemicolon();
                return Finish(new ThrowStatement(argument), start);
            }
            case TokenKind.Try:
                return ParseTry();
            case TokenKind.Switch:
                return ParseSwitch();
            case TokenKind.Debugger:
                Next();
                ConsumeSemicolon();
                return Finish(new DebuggerStatement(), start);
            case TokenKind.With:
                return ParseWith();
            case TokenKind.Import when PeekToken().Kind is not (TokenKind.LeftParen or TokenKind.Dot):
                throw Error("Cannot use import statement outside a module", _token.Start);
            case TokenKind.Export:
                throw Error("Unexpected token 'export'", _token.Start);
            case TokenKind.Function:
                CheckFunctionAllowed(functions == FunctionBodies.Branch);
                return ParseFunctionInOwnBlock();
            case TokenKind.Class:
                throw Unexpected(_token);
            case TokenKind.Const:
                throw Error("Lexical declaration cannot appear in a single-statement context", _token.Start);
            case TokenKind.Identifier when IsContextual("let") && IsLetInSingleStatement():
                throw Error("Lexical declaration cannot appear in a single-statement context", _token.Start);
            case TokenKind.Identifier when IsAsyncFunction():
                throw Error("Async functions can only be declared at the top level or inside a block.", _token.Start);
            default:
                return ParseExpressionOrLabeledStatement(start, labels, functions);
        }
    }

    private static void MarkLoop(List<Label>? labels)
    {
        if (labels is null)
            return;
        foreach (Label label in labels)
            label.IsLoop = true;
    }

    private Statement ParseExpressionOrLabeledStatement(Token start, List<Label>? labels, FunctionBodies functions)
    {
        Expression expression = ParseExpression();
        if (
            expression is Identifier identifier
            && start.Kind == TokenKind.Identifier
            && _token.Kind == TokenKind.Colon
            && !_parenthesized.Contains(identifier)
            && identifier.End == start.End
        )
        {
            Next();
            List<Label> stack = _function.Labels ??= [];
            if (stack.Exists(l => l.Name == identifier.Name))
                throw Error($"Label '{identifier.Name}' has already been declared", start.Start);
            var label = new Label(identifier.Name);
            stack.Add(label);
            _labelChain = labels ?? [];
            _labelChain.Add(label);
            Statement body;
            if (_token.Kind == TokenKind.Function)
            {
                _labelChain = null;
                CheckFunctionAllowed(functions == FunctionBodies.Labelled);
                body = ParseFunctionDeclaration(_token, isAsync: false);
            }
            else
                body = ParseStatement(functions == FunctionBodies.Labelled ? functions : FunctionBodies.None);
            _labelChain = null;
            stack.RemoveAt(stack.Count - 1);
            return Finish(new LabeledStatement(identifier.Name, body), start);
        }
        ConsumeSemicolon();
        return Finish(new ExpressionStatement(expression), start);
    }

    private void CheckFunctionAllowed(bool allowed)
    {
        if (_function.Strict)
            throw Error("In strict mode code, functions can only be declared at top level or inside a block.", _token.Start);
        if (!allowed)
            throw Error(
                "In non-strict mode code, functions can only be declared at top level, inside a block, or as the body of an if statement.",
                _token.Start
            );
        Token next = PeekToken();
        if (next.Kind == TokenKind.Star)
            throw Error("Generators can only be declared at the top level or inside a block.", next.Start);
    }

    // In sloppy code, `if (x) function f() {}` is a function in a block of its own.
    private BlockStatement ParseFunctionInOwnBlock()
    {
        Token start = _token;
        Scope scope = PushScope(ScopeKind.Block);
        Statement declaration = ParseFunctionDeclaration(start, isAsync: false);
        PopScope(scope);
        return Finish(new BlockStatement([declaration], scope), start);
    }

    private BlockStatement ParseBlock(bool newScope)
    {
        Token start = _token;
        Expect(TokenKind.LeftBrace);
        Scope? scope = newScope ? PushScope(ScopeKind.Block) : null;
        List<Statement> body = [];
        while (_token.Kind != TokenKind.RightBrace)
        {
            if (_token.Kind == TokenKind.EndOfInput)
                throw Unexpected(_token);
            body.Add(ParseStatementListItem());
        }
        Next();
        if (scope is not null)
            PopScope(scope);
        return Finish(new BlockStatement(body, scope is { Bindings.Count: > 0 } ? scope : null), start);
    }

    private WithStatement ParseWith()
    {
        Token start = _token;
        if (_function.Strict)
            throw Error("Strict mode code may not include a with statement", _token.Start);
        Next();
        Expression obj = ParseParenthesizedCondition();
        Scope scope = PushScope(ScopeKind.With);
        scope.AddObject();
        Statement body = ParseStatement(FunctionBodies.None);
        PopScope(scope);
        return Finish(new WithStatement(obj, body, scope), start);
    }

    private Expression ParseParenthesizedCondition()
    {
        Expect(TokenKind.LeftParen);
        bool allowIn = _allowIn;
        _allowIn = true;
        Expression test = ParseExpression();
        _allowIn = allowIn;
        Expect(TokenKind.RightParen);
        return test;
    }

    private Statement ParseLoopBody()
    {
        bool inIteration = _function.InIteration;
        _function.InIteration = true;
        Statement body = ParseStatement(FunctionBodies.None);
        _function.InIteration = inIteration;
        return body;
    }

    private IfStatement ParseIf()
    {
        Token start = _token;
        Next();
        Expression test = ParseParenthesizedCondition();
        Statement consequent = ParseStatement(FunctionBodies.Branch);
        Statement? alternate = Eat(TokenKind.Else) ? ParseStatement(FunctionBodies.Branch) : null;
        return Finish(new IfStatement(test, consequent, alternate), start);
    }

    private Statement ParseFor()
    {
        Token start = _token;
        Next();
        bool isAwait = IsContextual("await");
        if (isAwait)
        {
            if (!_function.InAsync)
                throw Error("Unexpected reserved word", _token.Start);
            NoteAwait(_token.Start);
            Next();
        }
        Expect(TokenKind.LeftParen);
        Scope outer = _scope;
        Scope? scope = null;
        Node? init = null;
        bool allowIn = _allowIn;
        _allowIn = false;
        if (_token.Kind == TokenKind.Semicolon) { }
        else if (_token.Kind == TokenKind.Var)
        {
            Token declarationStart = _token;
            Next();
            init = Finish(ParseVariableDeclarations(DeclarationKind.Var, inFor: true), declarationStart);
        }
        else if (_token.Kind == TokenKind.Const || IsLetDeclaration())
        {
            Token declarationStart = _token;
            DeclarationKind kind = _token.Kind == TokenKind.Const ? DeclarationKind.Const : DeclarationKind.Let;
            Next();
            scope = PushScope(ScopeKind.Block);
            init = Finish(ParseVariableDeclarations(kind, inFor: true), declarationStart);
        }
        else
        {
            CoverError? outerCover = _coverError;
            _coverError = null;
            Token expressionStart = _token;
            Expression expression = ParseExpression(cover: true);
            if (_token.Kind == TokenKind.In || IsContextual("of"))
            {
                if (
                    !isAwait
                    && IsContextual("of")
                    && expression is Identifier { Name: "async" }
                    && expressionStart.Kind == TokenKind.Identifier
                    && !expressionStart.Escaped
                    && !_parenthesized.Contains(expression)
                )
                    throw Error("The left-hand side of a for-of loop may not be 'async'.", expressionStart.Start);
                if (IsContextual("of") && expressionStart is { Kind: TokenKind.Identifier, Escaped: false, Value: "let" })
                    throw Error("The left-hand side of a for-of loop may not start with 'let'.", expressionStart.Start);
                init = ToAssignmentTarget(expression, inPattern: false, forLoop: true);
                _coverError = null;
            }
            else
            {
                RefuseCover();
                init = expression;
            }
            _coverError = outerCover;
        }
        _allowIn = allowIn;

        Statement result;
        if (init is not null && (_token.Kind == TokenKind.In || IsContextual("of")))
        {
            bool isOf = _token.Kind != TokenKind.In;
            if (isAwait && !isOf)
                throw Unexpected(_token);
            string loop =
                isAwait ? "for-await-of"
                : isOf ? "for-of"
                : "for-in";
            if (init is VariableDeclaration declaration)
            {
                if (declaration.Declarations.Count != 1)
                    throw Error($"Invalid left-hand side in {loop} loop: Must have a single binding.", declaration);
                if (declaration.Declarations[0].Init is not null)
                    throw Error($"{loop} loop variable declaration may not have an initializer.", declaration);
            }
            Next();
            bool outerAllowIn = _allowIn;
            _allowIn = true;
            Expression right = isOf ? ParseAssignment() : ParseExpression();
            _allowIn = outerAllowIn;
            Expect(TokenKind.RightParen);
            Statement body = ParseLoopBody();
            result = new ForInOfStatement(isOf, init, right, body, scope is { Bindings.Count: > 0 } ? scope : null)
            {
                IsAwait = isAwait,
            };
        }
        else
        {
            if (isAwait)
                throw Unexpected(_token);
            if (init is VariableDeclaration declaration)
            {
                foreach (VariableDeclarator declarator in declaration.Declarations)
                {
                    if (
                        declarator.Init is null
                        && (declaration.Kind == DeclarationKind.Const || declarator.Target is not Identifier)
                    )
                        throw Error(
                            declaration.Kind == DeclarationKind.Const && declarator.Target is Identifier
                                ? "Missing initializer in const declaration"
                                : "Missing initializer in destructuring declaration",
                            declarator
                        );
                }
            }
            Expect(TokenKind.Semicolon);
            bool outerAllowIn = _allowIn;
            _allowIn = true;
            Expression? test = _token.Kind == TokenKind.Semicolon ? null : ParseExpression();
            Expect(TokenKind.Semicolon);
            Expression? update = _token.Kind == TokenKind.RightParen ? null : ParseExpression();
            _allowIn = outerAllowIn;
            Expect(TokenKind.RightParen);
            Statement body = ParseLoopBody();
            result = new ForStatement(init, test, update, body, scope is { Bindings.Count: > 0 } ? scope : null);
        }
        _scope = outer;
        return Finish(result, start);
    }

    // The declarators after var, let or const. In a for head the in operator is not read, and an initializer may
    // be missing: the loop checks what it allows.
    private VariableDeclaration ParseVariableDeclarations(DeclarationKind kind, bool inFor)
    {
        BindingKind bindingKind = kind switch
        {
            DeclarationKind.Var => BindingKind.Var,
            DeclarationKind.Let => BindingKind.Let,
            _ => BindingKind.Const,
        };
        List<VariableDeclarator> declarators = [];
        do
        {
            Token declaratorStart = _token;
            Expression target = ParseBindingTarget(lexical: kind != DeclarationKind.Var);
            Expression? init = null;
            if (Eat(TokenKind.Assign))
                init = ParseAssignment();
            else if (!inFor)
            {
                if (kind == DeclarationKind.Const)
                    throw Error("Missing initializer in const declaration", _token.Start);
                if (target is not Identifier)
                    throw Error("Missing initializer in destructuring declaration", _token.Start);
            }
            DeclarePattern(target, bindingKind);
            declarators.Add(Finish(new VariableDeclarator(target, init), declaratorStart));
        } while (Eat(TokenKind.Comma));
        return new VariableDeclaration(kind, declarators);
    }

    private ContinueStatement ParseContinue()
    {
        Token start = _token;
        Next();
        string? label = null;
        if (_token.Kind == TokenKind.Identifier && !_token.NewlineBefore)
        {
            label = _token.Value!;
            Label? target = _function.Labels?.FindLast(l => l.Name == label);
            if (target is null)
                throw Error($"Undefined label '{label}'", _token.Start);
            if (!target.IsLoop)
                throw Error($"Illegal continue statement: '{label}' does not denote an iteration statement", start.Start);
            Next();
        }
        else if (!_function.InIteration)
            throw Error("Illegal continue statement: no surrounding iteration statement", start.Start);
        ConsumeSemicolon();
        return Finish(new ContinueStatement(label), start);
    }

    private BreakStatement ParseBreak()
    {
        Token start = _token;
        Next();
        string? label = null;
        if (_token.Kind == TokenKind.Identifier && !_token.NewlineBefore)
        {
            label = _token.Value!;
            if (_function.Labels?.Exists(l => l.Name == label) != true)
                throw Error($"Undefined label '{label}'", _token.Start);
            Next();
        }
        else if (!_function.InIteration && !_function.InSwitch)
            throw Error("Illegal break statement", start.Start);
        ConsumeSemicolon();
        return Finish(new BreakStatement(label), start);
    }

    private TryStatement ParseTry()
    {
        Token start = _token;
        Next();
        BlockStatement block = ParseBlock(newScope: true);
        CatchClause? handler = null;
        if (_token.Kind == TokenKind.Catch)
        {
            Token catchStart = _token;
            Next();
            Scope scope = PushScope(ScopeKind.Catch);
            Expression? parameter = null;
            if (Eat(TokenKind.LeftParen))
            {
                parameter = ParseBindingTarget(lexical: true);
                List<Identifier> names = [];
                CollectNames(parameter, names);
                foreach (Identifier name in names)
                {
                    if (scope.Find(name.Name) is not null)
                        throw Error($"Identifier '{name.Name}' has already been declared", name);
                    scope.Add(name.Name, BindingKind.CatchParameter);
                }
                scope.SimpleCatchParameter = parameter is Identifier;
                Expect(TokenKind.RightParen);
            }
            BlockStatement body = ParseBlock(newScope: false);
            PopScope(scope);
            handler = Finish(new CatchClause(parameter, body, scope), catchStart);
        }
        BlockStatement? finalizer = null;
        if (Eat(TokenKind.Finally))
            finalizer = ParseBlock(newScope: true);
        if (handler is null && finalizer is null)
            throw Error("Missing catch or finally after try", _token.Start);
        return Finish(new TryStatement(block, handler, finalizer), start);
    }

    private SwitchStatement ParseSwitch()
    {
        Token start = _token;
        Next();
        Expression discriminant = ParseParenthesizedCondition();
        Expect(TokenKind.LeftBrace);
        Scope scope = PushScope(ScopeKind.Block);
        bool inSwitch = _function.InSwitch;
        _function.InSwitch = true;
        List<SwitchCase> cases = [];
        bool sawDefault = false;
        while (!Eat(TokenKind.RightBrace))
        {
            Token caseStart = _token;
            Expression? test = null;
            if (Eat(TokenKind.Case))
                test = ParseExpression();
            else if (_token.Kind == TokenKind.Default)
            {
                if (sawDefault)
                    throw Error("More than one default clause in switch statement", _token.Start);
                sawDefault = true;
                Next();
            }
            else
                throw Unexpected(_token);
            Expect(TokenKind.Colon);
            List<Statement> consequent = [];
            while (_token.Kind is not (TokenKind.Case or TokenKind.Default or TokenKind.RightBrace))
            {
                if (_token.Kind == TokenKind.EndOfInput)
                    throw Unexpected(_token);
                consequent.Add(ParseStatementListItem());
            }
            cases.Add(Finish(new SwitchCase(test, consequent), caseStart));
        }
        _function.InSwitch = inSwitch;
        PopScope(scope);
        return Finish(new SwitchStatement(discriminant, cases, scope.Bindings.Count > 0 ? scope : null), start);
    }
}
