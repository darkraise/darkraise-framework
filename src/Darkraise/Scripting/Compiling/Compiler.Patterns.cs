using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

/// <summary>What stands for the destructured text in a message when the source has none.</summary>
internal static class PatternText
{
    // The value itself: a parameter, a loop's value.
    public const int Value = -1;

    // A pattern inside another: the message is the one of a property read.
    public const int Nested = -2;
}

// Destructuring, spreads and the iteration protocol.
internal sealed partial class Compiler
{
    // An array literal's or a call's first values go through the stack; the rest are appended one by one, so a long
    // literal does not make its function's frames large.
    private const int MaxStackElements = 64;

    // Around code that steps an iterator: leaving it early closes the iterator.
    private sealed class IteratorControl(int environmentDepth, int register, bool isAwait) : Control(environmentDepth)
    {
        public int Register { get; } = register;
        public bool IsAwait { get; } = isAwait;
    }

    // Pops the value into the target: a binding, a member or a pattern. `source` is the expression the value came from.
    private void CompileBinding(Expression target, bool initialize, Expression? source = null, bool nested = false)
    {
        Interpreter.EnsureStack();
        switch (target)
        {
            case Identifier identifier:
                Code.At(identifier.Start);
                EmitStore(LocationOf(identifier.Binding, identifier.Name), initialize, identifier.Binding);
                return;
            case MemberExpression member:
                int value = _f.TakeRegister();
                Code.Emit(OpCode.StoreLocal, -1, value);
                CompileReference(member);
                Code.Emit(OpCode.LoadLocal, 1, value);
                EmitMemberStore(member);
                Code.Emit(OpCode.Pop, -1);
                _f.ReleaseRegister(value);
                return;
            case ArrayPattern array:
                CompileArrayPattern(array, initialize, source);
                return;
            case ObjectPattern obj:
                CompileObjectPattern(obj, initialize, source, nested);
                return;
            default:
                throw Unsupported("Invalid destructuring assignment target", target);
        }
    }

    // One target of a pattern: a member's object and key first, as the specification orders it, then the value that
    // emitValue leaves on the stack, its default, and the store.
    private void CompileElement(Expression element, bool initialize, Action emitValue)
    {
        Expression target = element;
        Expression? defaultValue = null;
        if (element is AssignmentPattern assignment)
            (target, defaultValue) = (assignment.Target, assignment.Default);
        var member = target as MemberExpression;
        if (member is not null)
            CompileReference(member);
        emitValue();
        if (defaultValue is not null)
            CompileDefault(defaultValue, (target as Identifier)?.Name);
        if (member is null)
        {
            CompileBinding(target, initialize, nested: defaultValue is null);
            return;
        }
        EmitMemberStore(member);
        Code.Emit(OpCode.Pop, -1);
    }

    // Replaces an undefined value on the stack by the default.
    private void CompileDefault(Expression defaultValue, string? name)
    {
        var done = new Emitter.Label();
        Code.Emit(OpCode.Dup, 1);
        Code.Jump(OpCode.JumpIfNotUndefined, -1, done, -1);
        Code.Emit(OpCode.Pop, -1);
        CompileExpression(defaultValue, name);
        Code.Mark(done);
    }

    private void CompileObjectPattern(ObjectPattern pattern, bool initialize, Expression? source, bool nested)
    {
        PatternProperty? first = pattern.Properties.Count > 0 ? pattern.Properties[0] : null;
        string? firstKey = first is { Computed: false } ? StaticKey(first.Key) : null;
        int text =
            source is not null ? SourceText(source)
            : nested ? PatternText.Nested
            : PatternText.Value;
        Code.At(firstKey is not null ? first!.Key.Start : pattern.Start);
        Code.Emit(OpCode.CheckObject, 0, text, firstKey is null ? -1 : StringConstant(firstKey));
        int from = _f.TakeRegister();
        Code.Emit(OpCode.StoreLocal, -1, from);

        // The computed keys, which a rest leaves out too.
        var keys = new int[pattern.Properties.Count];
        for (int i = 0; i < keys.Length; i++)
        {
            PatternProperty property = pattern.Properties[i];
            if (property.Computed)
            {
                CompileExpression(property.Key);
                Code.Emit(OpCode.ToPropertyKey, 0);
                keys[i] = _f.TakeRegister();
                Code.Emit(OpCode.StoreLocal, -1, keys[i]);
            }
            int key = keys[i];
            CompileElement(
                property.Value,
                initialize,
                () =>
                {
                    Code.Emit(OpCode.LoadLocal, 1, from);
                    Code.At(property.Key.Start);
                    if (property.Computed)
                    {
                        Code.Emit(OpCode.LoadLocal, 1, key);
                        Code.Emit(OpCode.GetElement, -1);
                    }
                    else
                        Code.Emit(OpCode.GetNamed, 0, KeyIndex(StaticKey(property.Key)));
                }
            );
        }
        if (pattern.Rest is not null)
        {
            CompileElement(
                pattern.Rest,
                initialize,
                () =>
                {
                    Code.Emit(OpCode.LoadLocal, 1, from);
                    for (int i = 0; i < keys.Length; i++)
                    {
                        if (pattern.Properties[i].Computed)
                            Code.Emit(OpCode.LoadLocal, 1, keys[i]);
                        else
                            EmitString(StaticKey(pattern.Properties[i].Key));
                    }
                    Code.Emit(OpCode.ObjectRest, -keys.Length, keys.Length);
                }
            );
        }
        for (int i = 0; i < keys.Length; i++)
        {
            if (pattern.Properties[i].Computed)
                _f.ReleaseRegister(keys[i]);
        }
        _f.ReleaseRegister(from);
    }

    private void CompileArrayPattern(ArrayPattern pattern, bool initialize, Expression? source)
    {
        Code.At(source is null ? pattern.Start : SourceOffset(source));
        int text = source is null ? PatternText.Value : SourceText(source);
        CompileIteration(
            text,
            IterableUse.Pattern,
            iterator =>
            {
                foreach (Expression? element in pattern.Elements)
                {
                    if (element is null)
                    {
                        Code.Emit(OpCode.IteratorStep, 1, iterator);
                        Code.Emit(OpCode.Pop, -1);
                        continue;
                    }
                    CompileElement(
                        element,
                        initialize,
                        () =>
                        {
                            Code.At(element.Start);
                            Code.Emit(OpCode.IteratorStep, 1, iterator);
                        }
                    );
                }
                if (pattern.Rest is not null)
                    CompileElement(pattern.Rest, initialize, () => Code.Emit(OpCode.IteratorRest, 1, iterator));
                // An iterator the pattern did not exhaust is closed.
                Code.Emit(OpCode.LeaveTry, 0);
                Code.Emit(OpCode.IteratorClose, 0, iterator);
            }
        );
    }

    // Pops an iterable and steps it in `body`, which gets the iterator's register and leaves the handler (LeaveTry) on
    // its way out. An exception in the body closes the iterator and goes on; one of the iterator's own finds it done.
    private void CompileIteration(int text, IterableUse use, Action<int> body, bool isAwait = false)
    {
        int iterator = _f.TakeRegister();
        var handler = new Emitter.Label();
        var end = new Emitter.Label();
        if (isAwait)
            Code.Emit(OpCode.GetAsyncIterator, 0, text);
        else
            Code.Emit(OpCode.GetIterator, 0, text, (int)use);
        Code.Emit(OpCode.StoreLocal, -1, iterator);
        Code.Jump(OpCode.EnterTry, 0, handler, 1);
        _f.Controls.Add(new IteratorControl(_environments.Count, iterator, isAwait));
        body(iterator);
        _f.Controls.RemoveAt(_f.Controls.Count - 1);
        Code.Jump(OpCode.Jump, 0, end);

        Code.Mark(handler);
        int exception = _f.TakeRegister();
        Code.Emit(OpCode.StoreLocal, -1, exception);
        EmitIteratorClose(iterator, isAwait, quietly: true);
        Code.Emit(OpCode.LoadLocal, 1, exception);
        Code.Emit(OpCode.Throw, -1);
        Code.Mark(end);
        _f.ReleaseRegister(exception);
        _f.ReleaseRegister(iterator);
    }

    private void CompileForOf(ForInOfStatement loop, List<string>? labels)
    {
        // The right side is evaluated with the loop's lexical names in their dead zone.
        bool pushed = EnterScope(loop.Scope);
        CompileExpression(loop.Right);
        ExitScope(pushed);
        Code.At(loop.Right.Start);
        int breakDepth = _environments.Count;
        CompileIteration(
            SourceText(loop.Right),
            IterableUse.Loop,
            iterator =>
            {
                var next = new Emitter.Label();
                var advance = new Emitter.Label();
                var stop = new Emitter.Label();
                var exhausted = new Emitter.Label();
                var end = new Emitter.Label();
                Code.Mark(next);
                Code.At(loop.Left.Start);
                EmitIteratorNext(iterator, loop.IsAwait, exhausted);
                bool iterationPushed = EnterScope(loop.Scope);
                CompileLoopTarget(loop.Left);
                _f.Controls.Add(new LoopControl(breakDepth, labels, stop, advance, _environments.Count));
                CompileStatement(loop.Body);
                _f.Controls.RemoveAt(_f.Controls.Count - 1);
                Code.Mark(advance);
                ExitScope(iterationPushed);
                Code.Jump(OpCode.Jump, 0, next);

                Code.Mark(stop);
                Code.Emit(OpCode.LeaveTry, 0);
                EmitIteratorClose(iterator, loop.IsAwait, quietly: false);
                Code.Jump(OpCode.Jump, 0, end);
                Code.Mark(exhausted);
                Code.Emit(OpCode.LeaveTry, 0);
                Code.Mark(end);
            },
            loop.IsAwait
        );
    }

    // Pops the key or value of a for-in or for...of iteration into the loop's target.
    private void CompileLoopTarget(Node left)
    {
        if (left is VariableDeclaration { Declarations: [{ Target: var target }] } declaration)
            CompileBinding(target, initialize: declaration.Kind != DeclarationKind.Var);
        else
            CompileBinding((Expression)left, initialize: false);
    }

    // Array literals, arguments and object spreads.

    private void CompileArray(ArrayExpression array) => CompileElements(array.Elements, IterableUse.Literal);

    // Leaves an array of the elements: null is a hole, a SpreadElement all the values of its iterable.
    private void CompileElements(List<Expression?> elements, IterableUse use)
    {
        int count = 0;
        for (; count < elements.Count && count < MaxStackElements && elements[count] is not SpreadElement; count++)
            CompileValueOrHole(elements[count]);
        Code.Emit(OpCode.NewArray, 1 - count, count);
        for (int i = count; i < elements.Count; i++)
        {
            if (elements[i] is SpreadElement spread)
            {
                CompileExpression(spread.Argument);
                Code.At(SourceOffset(spread.Argument));
                Code.Emit(OpCode.ArraySpread, -1, SourceText(spread.Argument), (int)use);
                continue;
            }
            CompileValueOrHole(elements[i]);
            Code.Emit(OpCode.ArrayAppend, -1);
        }
    }

    private void CompileValueOrHole(Expression? element)
    {
        if (element is null)
            Code.Emit(OpCode.PushEmpty, 1);
        else
            CompileExpression(element);
    }

    // Leaves the arguments on the stack and returns false, or, with a spread or very many, an array of them and true.
    private bool CompileArguments(List<Expression> arguments)
    {
        if (arguments.Count > MaxStackElements || arguments.Exists(a => a is SpreadElement))
        {
            CompileElements(arguments!, IterableUse.Call);
            return true;
        }
        foreach (Expression argument in arguments)
            CompileExpression(argument);
        return false;
    }
}
