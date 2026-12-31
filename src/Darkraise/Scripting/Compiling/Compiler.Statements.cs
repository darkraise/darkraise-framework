using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

internal sealed partial class Compiler
{
    private void CompileStatement(Statement statement, List<string>? labels = null)
    {
        Interpreter.EnsureStack();
        Code.At(statement.Start);
        if (
            _f.CompletionRegister >= 0
            && statement
                is IfStatement
                    or WhileStatement
                    or DoWhileStatement
                    or ForStatement
                    or ForInOfStatement
                    or SwitchStatement
                    or WithStatement
                    or TryStatement
        )
            ResetCompletion();
        switch (statement)
        {
            case ExportDefaultStatement export:
                CompileExpression(export.Value, "default");
                CompileBinding(export.Target, initialize: true);
                break;
            case ExpressionStatement expression:
                if (_f.CompletionRegister >= 0)
                {
                    CompileExpression(expression.Expression);
                    Code.Emit(OpCode.StoreLocal, -1, _f.CompletionRegister);
                }
                else
                    CompileEffect(expression.Expression);
                break;
            case VariableDeclaration declaration:
                CompileDeclaration(declaration);
                break;
            case FunctionDeclaration { Outer: { } outer, Function.Name: { } name }:
                if (outer.IsTaken)
                {
                    if (_evalVariables!.TryGetValue(outer, out (VariableKind Kind, EvalPlace Place) at))
                    {
                        EmitLoad(LocationOf(name.Binding, name.Name), name.Binding, name.Name);
                        EmitVariableStore(outer, at);
                    }
                    break;
                }
                EmitLoad(LocationOf(name.Binding, name.Name), name.Binding, name.Name);
                if (outer.Scope.Kind == ScopeKind.Program)
                    Code.Emit(OpCode.StoreGlobalVar, -1, KeyIndex(name.Name));
                else
                    EmitStore(LocationOf(outer, name.Name));
                break;
            case FunctionDeclaration:
                break;
            case ClassDeclaration declaration:
                CompileClass(declaration.Class, null);
                Code.At(declaration.Class.Name!.Start);
                EmitStore(
                    LocationOf(declaration.Class.Name.Binding, declaration.Class.Name.Name),
                    initialize: true,
                    declaration.Class.Name.Binding
                );
                break;
            case BlockStatement block:
                bool pushed = EnterScope(block.Scope);
                foreach (Statement inner in block.Body)
                    CompileStatement(inner);
                ExitScope(pushed);
                break;
            case WithStatement with:
                CompileWith(with);
                break;
            case FieldDefinition definition:
                CompileFieldDefinition(definition.Field);
                break;
            case PrivateMethodDefinition definition:
                CompilePrivateMethodDefinition(definition.Method);
                break;
            case EmptyStatement or DebuggerStatement:
                break;
            case IfStatement ifStatement:
                CompileIf(ifStatement);
                break;
            case WhileStatement loop:
                CompileWhile(loop, labels);
                break;
            case DoWhileStatement loop:
                CompileDoWhile(loop, labels);
                break;
            case ForStatement loop:
                CompileFor(loop, labels);
                break;
            case ForInOfStatement { IsOf: true } loop:
                CompileForOf(loop, labels);
                break;
            case ForInOfStatement loop:
                CompileForIn(loop, labels);
                break;
            case SwitchStatement switchStatement:
                CompileSwitch(switchStatement, labels);
                break;
            case LabeledStatement labeled:
                CompileLabeled(labeled, labels);
                break;
            case BreakStatement breakStatement:
                CompileBreak(breakStatement);
                break;
            case ContinueStatement continueStatement:
                CompileContinue(continueStatement);
                break;
            case ReturnStatement returnStatement:
                CompileReturn(returnStatement);
                break;
            case ThrowStatement throwStatement:
                CompileExpression(throwStatement.Argument);
                Code.At(throwStatement.Start);
                Code.Emit(OpCode.Throw, -1);
                break;
            case TryStatement tryStatement:
                CompileTry(tryStatement);
                break;
            default:
                throw Unsupported($"{statement.GetType().Name} is not supported yet", statement);
        }
    }

    // Such a statement's value is undefined where nothing in it gave one, not that of the statement before it.
    private void ResetCompletion()
    {
        Code.Emit(OpCode.PushUndefined, 1);
        Code.Emit(OpCode.StoreLocal, -1, _f.CompletionRegister);
    }

    private void CompileDeclaration(VariableDeclaration declaration)
    {
        foreach (VariableDeclarator declarator in declaration.Declarations)
        {
            if (declarator.Init is null)
            {
                // `var x;` leaves the binding alone; `let x;` ends its dead zone with undefined.
                if (declaration.Kind == DeclarationKind.Var)
                    continue;
                Code.Emit(OpCode.PushUndefined, 1);
            }
            else
                CompileExpression(declarator.Init, (declarator.Target as Identifier)?.Name);
            CompileBinding(declarator.Target, initialize: declaration.Kind != DeclarationKind.Var, declarator.Init);
        }
    }

    private void CompileIf(IfStatement statement)
    {
        var otherwise = new Emitter.Label();
        CompileCondition(statement.Test, otherwise, jumpIf: false);
        CompileStatement(statement.Consequent);
        if (statement.Alternate is null)
        {
            Code.Mark(otherwise);
            return;
        }
        var end = new Emitter.Label();
        Code.Jump(OpCode.Jump, 0, end);
        Code.Mark(otherwise);
        CompileStatement(statement.Alternate);
        Code.Mark(end);
    }

    // Jumps to the label when the test's truth is jumpIf.
    private void CompileCondition(Expression test, Emitter.Label label, bool jumpIf)
    {
        if (test is UnaryExpression { Operator: UnaryOperator.Not } not)
        {
            CompileCondition(not.Argument, label, !jumpIf);
            return;
        }
        CompileExpression(test);
        Code.Jump(jumpIf ? OpCode.JumpIfTrue : OpCode.JumpIfFalse, -1, label, -1);
    }

    private void CompileWhile(WhileStatement loop, List<string>? labels)
    {
        var top = new Emitter.Label();
        var end = new Emitter.Label();
        Code.Mark(top);
        CompileCondition(loop.Test, end, jumpIf: false);
        CompileLoopBody(loop.Body, labels, end, top, _environments.Count);
        Code.Jump(OpCode.Jump, 0, top);
        Code.Mark(end);
    }

    private void CompileDoWhile(DoWhileStatement loop, List<string>? labels)
    {
        var top = new Emitter.Label();
        var next = new Emitter.Label();
        var end = new Emitter.Label();
        Code.Mark(top);
        CompileLoopBody(loop.Body, labels, end, next, _environments.Count);
        Code.Mark(next);
        Code.At(loop.Test.Start);
        CompileCondition(loop.Test, top, jumpIf: true);
        Code.Mark(end);
    }

    // for (init; test; update): a captured let binding gets a fresh copy of its environment for each iteration, made
    // before the first test and before each update, so each iteration's closures keep their own.
    private void CompileFor(ForStatement loop, List<string>? labels)
    {
        bool pushed = EnterScope(loop.Scope);
        switch (loop.Init)
        {
            case VariableDeclaration declaration:
                CompileDeclaration(declaration);
                break;
            case Expression expression:
                CompileEffect(expression);
                break;
        }
        if (pushed)
            Code.Emit(OpCode.CopyEnv, 0);
        var top = new Emitter.Label();
        var next = new Emitter.Label();
        var end = new Emitter.Label();
        Code.Mark(top);
        if (loop.Test is not null)
        {
            Code.At(loop.Test.Start);
            CompileCondition(loop.Test, end, jumpIf: false);
        }
        CompileLoopBody(loop.Body, labels, end, next, _environments.Count);
        Code.Mark(next);
        if (pushed)
            Code.Emit(OpCode.CopyEnv, 0);
        if (loop.Update is not null)
        {
            Code.At(loop.Update.Start);
            CompileEffect(loop.Update);
        }
        Code.Jump(OpCode.Jump, 0, top);
        Code.Mark(end);
        ExitScope(pushed);
    }

    private void CompileForIn(ForInOfStatement loop, List<string>? labels)
    {
        // The right side is evaluated with the loop's lexical names in their dead zone.
        bool pushed = EnterScope(loop.Scope);
        CompileExpression(loop.Right);
        ExitScope(pushed);
        Code.Emit(OpCode.ForInStart, 0);
        int iterator = _f.NewRegister();
        Code.Emit(OpCode.StoreLocal, -1, iterator);
        var next = new Emitter.Label();
        var advance = new Emitter.Label();
        var end = new Emitter.Label();
        int breakDepth = _environments.Count;
        Code.Mark(next);
        Code.Jump(OpCode.ForInNext, 1, end, 0, iterator);
        bool iterationPushed = EnterScope(loop.Scope);
        CompileLoopTarget(loop.Left);
        int continueDepth = _environments.Count;
        var control = new LoopControl(breakDepth, labels, end, advance, continueDepth);
        _f.Controls.Add(control);
        CompileStatement(loop.Body);
        _f.Controls.RemoveAt(_f.Controls.Count - 1);
        Code.Mark(advance);
        ExitScope(iterationPushed);
        Code.Jump(OpCode.Jump, 0, next);
        Code.Mark(end);
    }

    private void CompileLoopBody(Statement body, List<string>? labels, Emitter.Label end, Emitter.Label next, int depth)
    {
        _f.Controls.Add(new LoopControl(depth, labels, end, next, depth));
        CompileStatement(body);
        _f.Controls.RemoveAt(_f.Controls.Count - 1);
    }

    private void CompileSwitch(SwitchStatement statement, List<string>? labels)
    {
        CompileExpression(statement.Discriminant);
        int discriminant = _f.NewRegister();
        Code.Emit(OpCode.StoreLocal, -1, discriminant);
        if (statement.Scope is { } scope)
            scope.IsSwitch = true;
        bool pushed = EnterScope(statement.Scope);
        var end = new Emitter.Label();
        var bodies = new Emitter.Label[statement.Cases.Count];
        Emitter.Label? defaultBody = null;
        for (int i = 0; i < statement.Cases.Count; i++)
        {
            bodies[i] = new Emitter.Label();
            SwitchCase @case = statement.Cases[i];
            if (@case.Test is null)
            {
                defaultBody = bodies[i];
                continue;
            }
            Code.At(@case.Test.Start);
            Code.Emit(OpCode.LoadLocal, 1, discriminant);
            CompileExpression(@case.Test);
            Code.Emit(OpCode.StrictEqual, -1);
            Code.Jump(OpCode.JumpIfTrue, -1, bodies[i], -1);
        }
        Code.Jump(OpCode.Jump, 0, defaultBody ?? end);
        _f.Controls.Add(new BlockControl(_environments.Count, labels, end, isSwitch: true));
        for (int i = 0; i < statement.Cases.Count; i++)
        {
            Code.Mark(bodies[i]);
            foreach (Statement inner in statement.Cases[i].Consequent)
                CompileStatement(inner);
        }
        _f.Controls.RemoveAt(_f.Controls.Count - 1);
        Code.Mark(end);
        ExitScope(pushed);
    }

    private void CompileLabeled(LabeledStatement statement, List<string>? labels)
    {
        labels = labels is null ? [statement.Label] : [.. labels, statement.Label];
        Statement body = statement.Body;
        if (body is WhileStatement or DoWhileStatement or ForStatement or ForInOfStatement or LabeledStatement)
        {
            CompileStatement(body, labels);
            return;
        }
        var end = new Emitter.Label();
        _f.Controls.Add(new BlockControl(_environments.Count, labels, end, isSwitch: false));
        CompileStatement(body);
        _f.Controls.RemoveAt(_f.Controls.Count - 1);
        Code.Mark(end);
    }

    private void CompileBreak(BreakStatement statement)
    {
        for (int i = _f.Controls.Count - 1; i >= 0; i--)
        {
            Emitter.Label? target = (_f.Controls[i], statement.Label) switch
            {
                (LoopControl loop, null) => loop.BreakLabel,
                (BlockControl { IsSwitch: true } block, null) => block.BreakLabel,
                (LoopControl loop, { } label) when loop.Labels?.Contains(label) == true => loop.BreakLabel,
                (BlockControl block, { } label) when block.Labels?.Contains(label) == true => block.BreakLabel,
                _ => null,
            };
            if (target is null)
                continue;
            EmitExits(i + 1, _f.Controls[i].EnvironmentDepth);
            Code.Jump(OpCode.Jump, 0, target);
            return;
        }
        throw Unsupported("Illegal break statement", statement);
    }

    private void CompileContinue(ContinueStatement statement)
    {
        for (int i = _f.Controls.Count - 1; i >= 0; i--)
        {
            if (_f.Controls[i] is not LoopControl loop)
                continue;
            if (statement.Label is { } label && loop.Labels?.Contains(label) != true)
                continue;
            EmitExits(i + 1, loop.ContinueDepth);
            Code.Jump(OpCode.Jump, 0, loop.ContinueLabel);
            return;
        }
        throw Unsupported("Illegal continue statement", statement);
    }

    // Leaves the controls from the innermost down to index `from`: environments popped, handlers left, finally blocks
    // run, finally return addresses dropped; then environments down to `depth`.
    private void EmitExits(int from, int depth)
    {
        int environments = _environments.Count;
        int stack = Code.Depth;
        for (int i = _f.Controls.Count - 1; i >= from; i--)
        {
            Control control = _f.Controls[i];
            for (; environments > control.EnvironmentDepth; environments--)
                Code.Emit(OpCode.PopEnv, 0);
            switch (control)
            {
                case TryCatchControl:
                    Code.Emit(OpCode.LeaveTry, 0);
                    break;
                case TryFinallyControl finallyControl:
                    Code.Emit(OpCode.LeaveTry, 0);
                    Code.Jump(OpCode.Gosub, 0, finallyControl.FinallyLabel, 1);
                    break;
                case FinallyBodyControl:
                    Code.Emit(OpCode.Pop, -1);
                    break;
                case IteratorControl iteratorControl:
                    Code.Emit(OpCode.LeaveTry, 0);
                    EmitIteratorClose(iteratorControl.Register, iteratorControl.IsAwait, quietly: false);
                    break;
            }
        }
        for (; environments > depth; environments--)
            Code.Emit(OpCode.PopEnv, 0);
        // The code after the jump is unreachable; the depth tracked is the one before the exits.
        Code.Depth = stack;
    }

    private void CompileReturn(ReturnStatement statement)
    {
        if (statement.Argument is null)
            Code.Emit(OpCode.PushUndefined, 1);
        else
        {
            CompileExpression(statement.Argument);
            if (InAsyncGenerator)
                EmitAwait();
        }
        EmitReturnValue();
    }

    // Returns the value on the stack from where the code is.
    private void EmitReturnValue()
    {
        // A derived constructor's result is checked once it has left its handlers, so its own catch never sees the error.
        if (!_f.Controls.Exists(c => c is TryFinallyControl or IteratorControl || _f.IsDerived && c is TryCatchControl))
        {
            EmitReturn(_environments.Count);
            return;
        }
        // The finally blocks run and the iterators close on the way out, with the handlers inside them left first.
        int value = _f.NewRegister();
        Code.Emit(OpCode.StoreLocal, -1, value);
        // A yield returns from inside an expression, whose operands the finally blocks have no room for. A statement holds
        // nothing on the stack but the return addresses of the finally blocks it is in.
        int operands = Code.Depth - _f.Controls.Count(c => c is FinallyBodyControl);
        if (operands > 0)
            Code.Emit(OpCode.Drop, -operands, operands);
        int depth = _f.ThisLocation is { } location ? location.Environment + 1 : int.MaxValue;
        EmitExits(0, depth);
        Code.Emit(OpCode.LoadLocal, 1, value);
        EmitReturn(depth);
    }

    // Returns the value on the stack; `environments` of them are live there, where a derived constructor may read its
    // `this` from its own.
    private void EmitReturn(int environments)
    {
        if (_f.IsDerived)
        {
            EmitDerivedThis(_f, environments);
            Code.Emit(OpCode.DerivedResult, -1);
        }
        Code.Emit(OpCode.Return, -1);
    }

    // try/catch/finally. The finally block is a subroutine: the normal exit, a jump out and a thrown exception each
    // call it (Gosub) and it returns (Ret) to them; the exception path keeps the exception in a register and rethrows it.
    private void CompileTry(TryStatement statement)
    {
        int depth = _environments.Count;
        Emitter.Label? finallyLabel = null;
        Emitter.Label? finallyHandler = null;
        if (statement.Finalizer is not null)
        {
            finallyLabel = new Emitter.Label();
            finallyHandler = new Emitter.Label();
            Code.Jump(OpCode.EnterTry, 0, finallyHandler, 1);
            _f.Controls.Add(new TryFinallyControl(depth, finallyLabel));
        }
        if (statement.Handler is not null)
        {
            var handler = new Emitter.Label();
            var afterCatch = new Emitter.Label();
            Code.Jump(OpCode.EnterTry, 0, handler, 1);
            _f.Controls.Add(new TryCatchControl(depth));
            CompileStatement(statement.Block);
            _f.Controls.RemoveAt(_f.Controls.Count - 1);
            Code.Emit(OpCode.LeaveTry, 0);
            Code.Jump(OpCode.Jump, 0, afterCatch);
            Code.Mark(handler);
            CompileCatch(statement.Handler);
            Code.Mark(afterCatch);
        }
        else
        {
            CompileStatement(statement.Block);
        }
        if (statement.Finalizer is null)
            return;
        _f.Controls.RemoveAt(_f.Controls.Count - 1);
        var end = new Emitter.Label();
        Code.Emit(OpCode.LeaveTry, 0);
        Code.Jump(OpCode.Gosub, 0, finallyLabel!, 1);
        Code.Jump(OpCode.Jump, 0, end);

        Code.Mark(finallyHandler!);
        int exception = _f.NewRegister();
        Code.Emit(OpCode.StoreLocal, -1, exception);
        Code.Jump(OpCode.Gosub, 0, finallyLabel!, 1);
        Code.Emit(OpCode.LoadLocal, 1, exception);
        Code.Emit(OpCode.Throw, -1);

        Code.Mark(finallyLabel!);
        _f.Controls.Add(new FinallyBodyControl(depth));
        // What the block gave counts, but where the finally block is left by a jump.
        int completion = _f.CompletionRegister < 0 ? -1 : _f.NewRegister();
        if (completion >= 0)
        {
            Code.Emit(OpCode.LoadLocal, 1, _f.CompletionRegister);
            Code.Emit(OpCode.StoreLocal, -1, completion);
            ResetCompletion();
        }
        CompileStatement(statement.Finalizer);
        if (completion >= 0)
        {
            Code.Emit(OpCode.LoadLocal, 1, completion);
            Code.Emit(OpCode.StoreLocal, -1, _f.CompletionRegister);
        }
        _f.Controls.RemoveAt(_f.Controls.Count - 1);
        Code.Emit(OpCode.Ret, -1);
        Code.Mark(end);
    }

    private void CompileCatch(CatchClause clause)
    {
        bool pushed = EnterScope(clause.Scope);
        if (clause.Parameter is null)
            Code.Emit(OpCode.Pop, -1);
        else
            CompileBinding(clause.Parameter, initialize: true);
        if (_f.CompletionRegister >= 0)
            ResetCompletion();
        foreach (Statement inner in clause.Body.Body)
            CompileStatement(inner);
        ExitScope(pushed);
    }
}
