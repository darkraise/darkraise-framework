using Darkraise.Scripting.Parsing;

namespace Darkraise.Scripting.Compiling;

internal sealed partial class Compiler
{
    private void CompileStatement(Statement statement, List<string>? labels = null)
    {
        Code.At(statement.Start);
        switch (statement)
        {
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
            case FunctionDeclaration:
                break;
            case ClassDeclaration declaration:
                throw Unsupported("Classes are not supported yet", declaration);
            case BlockStatement block:
                bool pushed = EnterScope(block.Scope);
                foreach (Statement inner in block.Body)
                    CompileStatement(inner);
                ExitScope(pushed);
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
                throw Unsupported("for...of is not supported yet", loop);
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

    private void CompileDeclaration(VariableDeclaration declaration)
    {
        foreach (VariableDeclarator declarator in declaration.Declarations)
        {
            if (declarator.Target is not Identifier identifier)
                throw Unsupported("Destructuring is not supported yet", declarator.Target);
            if (declarator.Init is null)
            {
                // `var x;` leaves the binding alone; `let x;` ends its dead zone with undefined.
                if (declaration.Kind == DeclarationKind.Var)
                    continue;
                Code.Emit(OpCode.PushUndefined, 1);
            }
            else
            {
                CompileExpression(declarator.Init, identifier.Name);
            }
            Code.At(identifier.Start);
            Location location = LocationOf(identifier.Binding, identifier.Name);
            EmitStore(location, initialize: declaration.Kind != DeclarationKind.Var, identifier.Binding);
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
        CompileForInTarget(loop.Left);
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

    // Stores the key on the stack into the loop's target.
    private void CompileForInTarget(Node left)
    {
        switch (left)
        {
            case VariableDeclaration { Declarations: [{ Target: Identifier identifier }] } declaration:
                Code.At(identifier.Start);
                EmitStore(
                    LocationOf(identifier.Binding, identifier.Name),
                    initialize: declaration.Kind != DeclarationKind.Var,
                    identifier.Binding
                );
                break;
            case Identifier identifier:
                EmitStore(LocationOf(identifier.Binding, identifier.Name), initialize: false, identifier.Binding);
                break;
            case MemberExpression { Object: not SuperExpression } member:
                // key → object key... : evaluate the target after the key, as the spec does.
                CompileExpression(member.Object);
                Code.Emit(OpCode.Swap, 0);
                if (member.Computed)
                {
                    CompileExpression(member.Property!);
                    Code.Emit(OpCode.Swap, 0);
                    Code.Emit(OpCode.SetElement, -2);
                }
                else
                    Code.Emit(OpCode.SetNamed, -1, KeyIndex(member.Name!));
                Code.Emit(OpCode.Pop, -1);
                break;
            default:
                throw Unsupported("Destructuring is not supported yet", left);
        }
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
            CompileExpression(statement.Argument);
        if (!_f.Controls.Exists(c => c is TryFinallyControl))
        {
            Code.Emit(OpCode.Return, -1);
            return;
        }
        // The finally blocks run on the way out, with the handlers inside them left first.
        int value = _f.NewRegister();
        Code.Emit(OpCode.StoreLocal, -1, value);
        EmitExits(0, int.MaxValue);
        Code.Emit(OpCode.LoadLocal, 1, value);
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
        CompileStatement(statement.Finalizer);
        _f.Controls.RemoveAt(_f.Controls.Count - 1);
        Code.Emit(OpCode.Ret, -1);
        Code.Mark(end);
    }

    private void CompileCatch(CatchClause clause)
    {
        bool pushed = EnterScope(clause.Scope);
        switch (clause.Parameter)
        {
            case null:
                Code.Emit(OpCode.Pop, -1);
                break;
            case Identifier identifier:
                EmitStore(LocationOf(identifier.Binding, identifier.Name), initialize: true, identifier.Binding);
                break;
            default:
                throw Unsupported("Destructuring is not supported yet", clause.Parameter);
        }
        foreach (Statement inner in clause.Body.Body)
            CompileStatement(inner);
        ExitScope(pushed);
    }
}
