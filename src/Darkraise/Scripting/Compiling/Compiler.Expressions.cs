using Darkraise.Scripting.Parsing;

namespace Darkraise.Scripting.Compiling;

internal sealed partial class Compiler
{
    // Compiles an expression whose value is dropped.
    private void CompileEffect(Expression expression)
    {
        switch (expression)
        {
            case AssignmentExpression assignment:
                CompileAssignment(assignment, valueNeeded: false);
                return;
            case UpdateExpression update:
                CompileUpdate(update, valueNeeded: false);
                return;
            case SequenceExpression sequence:
                foreach (Expression inner in sequence.Expressions)
                    CompileEffect(inner);
                return;
            default:
                CompileExpression(expression);
                Code.Emit(OpCode.Pop, -1);
                return;
        }
    }

    // Leaves the expression's value on the stack. An anonymous function takes `name` as its name.
    private void CompileExpression(Expression expression, string? name = null)
    {
        switch (expression)
        {
            case NumberLiteral number:
                EmitNumber(number.Value);
                return;
            case StringLiteral text:
                EmitString(text.Value);
                return;
            case BooleanLiteral boolean:
                Code.Emit(boolean.Value ? OpCode.PushTrue : OpCode.PushFalse, 1);
                return;
            case NullLiteral:
                Code.Emit(OpCode.PushNull, 1);
                return;
            case Identifier identifier:
                CompileIdentifier(identifier);
                return;
            case ThisExpression:
                CompileThis(OpCode.LoadThis, f => f.ThisLocation);
                return;
            case NewTargetExpression:
                CompileThis(OpCode.LoadNewTarget, f => f.NewTargetLocation);
                return;
            case TemplateLiteral template:
                CompileTemplate(template);
                return;
            case ArrayExpression array:
                CompileArray(array);
                return;
            case ObjectExpression obj:
                CompileObject(obj);
                return;
            case FunctionExpression function:
                Code.At(function.Start);
                EmitClosure(function.Function, function.Function.Name?.Name ?? name ?? "");
                return;
            case UnaryExpression unary:
                CompileUnary(unary);
                return;
            case UpdateExpression update:
                CompileUpdate(update, valueNeeded: true);
                return;
            case BinaryExpression binary:
                CompileBinary(binary);
                return;
            case LogicalExpression logical:
                CompileLogical(logical);
                return;
            case AssignmentExpression assignment:
                CompileAssignment(assignment, valueNeeded: true);
                return;
            case ConditionalExpression conditional:
                var otherwise = new Emitter.Label();
                var end = new Emitter.Label();
                CompileCondition(conditional.Test, otherwise, jumpIf: false);
                CompileExpression(conditional.Consequent, name);
                Code.Jump(OpCode.Jump, 0, end);
                Code.Mark(otherwise);
                CompileExpression(conditional.Alternate, name);
                Code.Mark(end);
                return;
            case SequenceExpression sequence:
                for (int i = 0; i < sequence.Expressions.Count - 1; i++)
                    CompileEffect(sequence.Expressions[i]);
                CompileExpression(sequence.Expressions[^1]);
                return;
            case MemberExpression member:
                CompileMember(member);
                return;
            case CallExpression call:
                CompileCall(call);
                return;
            case NewExpression newExpression:
                CompileNew(newExpression);
                return;
            case ChainExpression chain:
                CompileChain(chain);
                return;
            case RegExpLiteral:
                throw Unsupported("Regular expressions are not supported yet", expression);
            case ClassExpression:
                throw Unsupported("Classes are not supported yet", expression);
            case AwaitExpression:
                throw Unsupported("await is not supported yet", expression);
            case SpreadElement:
                throw Unsupported("Spread is not supported yet", expression);
            case SuperExpression:
                throw Unsupported("super is not supported yet", expression);
            default:
                throw Unsupported($"{expression.GetType().Name} is not supported yet", expression);
        }
    }

    private void CompileIdentifier(Identifier identifier)
    {
        if (identifier.Binding is null && identifier.Name == "undefined")
        {
            // The global property is read-only and not configurable: always undefined.
            Code.Emit(OpCode.PushUndefined, 1);
            return;
        }
        Code.At(identifier.Start);
        EmitLoad(LocationOf(identifier.Binding, identifier.Name), identifier.Binding, identifier.Name);
    }

    // `this` and new.target: the frame's own, or, in an arrow function, its outer function's from the environment.
    private void CompileThis(OpCode own, Func<FunctionBuilder, Location?> captured)
    {
        FunctionBuilder f = _f;
        if (!f.IsArrow)
        {
            Code.Emit(f.Node is null && own == OpCode.LoadThis ? OpCode.LoadGlobalObject : own, 1);
            return;
        }
        while (f.IsArrow)
            f = f.Parent!;
        if (f.Node is null)
        {
            Code.Emit(own == OpCode.LoadThis ? OpCode.LoadGlobalObject : OpCode.PushUndefined, 1);
            return;
        }
        Location location = captured(f) ?? throw new InvalidOperationException("`this` was not captured.");
        Code.Emit(OpCode.LoadEnv, 1, _environments.Count - 1 - location.Environment, location.Index);
    }

    private void CompileTemplate(TemplateLiteral template)
    {
        int count = 0;
        for (int i = 0; i < template.Quasis.Count; i++)
        {
            if (template.Quasis[i].Length > 0 || (i == 0 && template.Expressions.Count == 0))
            {
                EmitString(template.Quasis[i]);
                count++;
            }
            if (i < template.Expressions.Count)
            {
                CompileExpression(template.Expressions[i]);
                count++;
            }
        }
        Code.At(template.Start);
        Code.Emit(OpCode.TemplateConcat, 1 - count, count);
    }

    private void CompileArray(ArrayExpression array)
    {
        foreach (Expression? element in array.Elements)
        {
            if (element is null)
                Code.Emit(OpCode.PushEmpty, 1);
            else
                CompileExpression(element);
        }
        Code.Emit(OpCode.NewArray, 1 - array.Elements.Count, array.Elements.Count);
    }

    private void CompileObject(ObjectExpression obj)
    {
        Code.Emit(OpCode.NewObject, 1);
        foreach (Node node in obj.Properties)
        {
            if (node is not Property property)
                throw Unsupported("Spread is not supported yet", node);
            if (property.Kind != PropertyKind.Init)
                throw Unsupported("Getters and setters are not supported yet", property);
            string? key = property.Computed ? null : StaticKey(property.Key);
            if (key == "__proto__" && !property.Shorthand && !property.Method)
            {
                CompileExpression(property.Value);
                Code.Emit(OpCode.SetPrototypeField, -1);
                continue;
            }
            if (key is not null)
            {
                CompileExpression(property.Value, key);
                Code.Emit(OpCode.DefineField, -1, KeyIndex(key));
                continue;
            }
            CompileExpression(property.Key);
            Code.Emit(OpCode.ToPropertyKey, 0);
            CompileExpression(property.Value);
            Code.Emit(OpCode.DefineComputed, -2);
        }
    }

    private static string StaticKey(Expression key) =>
        key switch
        {
            StringLiteral text => text.Value,
            NumberLiteral number => Runtime.NumberFormatter.ToString(number.Value),
            Identifier identifier => identifier.Name,
            _ => throw new InvalidOperationException($"A static key of {key.GetType().Name}."),
        };

    private void CompileUnary(UnaryExpression unary)
    {
        switch (unary.Operator)
        {
            case UnaryOperator.Typeof when unary.Argument is Identifier identifier && IsGlobal(identifier):
                if (identifier.Binding is null && identifier.Name == "undefined")
                {
                    EmitString("undefined");
                    return;
                }
                Code.Emit(OpCode.TypeofGlobal, 1, KeyIndex(identifier.Name));
                return;
            case UnaryOperator.Delete:
                CompileDelete(unary.Argument);
                return;
        }
        CompileExpression(unary.Argument);
        Code.At(unary.Start);
        Code.Emit(
            unary.Operator switch
            {
                UnaryOperator.Minus => OpCode.Negate,
                UnaryOperator.Plus => OpCode.ToNumber,
                UnaryOperator.Not => OpCode.Not,
                UnaryOperator.BitwiseNot => OpCode.BitwiseNot,
                UnaryOperator.Typeof => OpCode.Typeof,
                _ => OpCode.Void,
            },
            0
        );
    }

    private static bool IsGlobal(Identifier identifier) =>
        identifier.Binding is null || identifier.Binding.Scope.Kind == ScopeKind.Program;

    private void CompileDelete(Expression argument)
    {
        switch (argument)
        {
            case MemberExpression { Object: not SuperExpression } member:
                CompileExpression(member.Object);
                if (member.Optional)
                    EmitOptionalJump(0);
                Code.At(member.Start);
                if (member.Computed)
                {
                    CompileExpression(member.Property!);
                    Code.Emit(OpCode.DeleteElement, -1);
                }
                else
                    Code.Emit(OpCode.DeleteNamed, 0, KeyIndex(member.Name!));
                return;
            case ChainExpression chain:
                // delete a?.b: true when the chain short-circuits.
                Emitter.Label? outerEnd = _f.ChainEnd;
                int outerDepth = _f.ChainDepth;
                var end = new Emitter.Label();
                var done = new Emitter.Label();
                _f.ChainEnd = end;
                _f.ChainDepth = Code.Depth;
                CompileDelete(chain.Expression);
                _f.ChainEnd = outerEnd;
                _f.ChainDepth = outerDepth;
                Code.Jump(OpCode.Jump, 0, done);
                Code.Mark(end);
                Code.Emit(OpCode.PushTrue, 1);
                Code.Mark(done);
                return;
            case Identifier { Binding: null } identifier:
                Code.Emit(OpCode.DeleteGlobal, 1, KeyIndex(identifier.Name));
                return;
            case Identifier:
                Code.Emit(OpCode.PushFalse, 1);
                return;
            default:
                CompileEffect(argument);
                Code.Emit(OpCode.PushTrue, 1);
                return;
        }
    }

    private void CompileBinary(BinaryExpression binary)
    {
        CompileExpression(binary.Left);
        CompileExpression(binary.Right);
        Code.At(binary.Start);
        Code.Emit(BinaryOpCode(binary.Operator), -1);
    }

    private static OpCode BinaryOpCode(BinaryOperator op) =>
        op switch
        {
            BinaryOperator.Add => OpCode.Add,
            BinaryOperator.Subtract => OpCode.Subtract,
            BinaryOperator.Multiply => OpCode.Multiply,
            BinaryOperator.Divide => OpCode.Divide,
            BinaryOperator.Remainder => OpCode.Remainder,
            BinaryOperator.Exponent => OpCode.Exponent,
            BinaryOperator.ShiftLeft => OpCode.ShiftLeft,
            BinaryOperator.ShiftRight => OpCode.ShiftRight,
            BinaryOperator.UnsignedShiftRight => OpCode.UnsignedShiftRight,
            BinaryOperator.BitwiseAnd => OpCode.BitwiseAnd,
            BinaryOperator.BitwiseOr => OpCode.BitwiseOr,
            BinaryOperator.BitwiseXor => OpCode.BitwiseXor,
            BinaryOperator.Equal => OpCode.Equal,
            BinaryOperator.NotEqual => OpCode.NotEqual,
            BinaryOperator.StrictEqual => OpCode.StrictEqual,
            BinaryOperator.StrictNotEqual => OpCode.StrictNotEqual,
            BinaryOperator.Less => OpCode.Less,
            BinaryOperator.Greater => OpCode.Greater,
            BinaryOperator.LessEqual => OpCode.LessEqual,
            BinaryOperator.GreaterEqual => OpCode.GreaterEqual,
            BinaryOperator.In => OpCode.In,
            _ => OpCode.Instanceof,
        };

    private void CompileLogical(LogicalExpression logical)
    {
        var end = new Emitter.Label();
        CompileExpression(logical.Left);
        OpCode jump = logical.Operator switch
        {
            LogicalOperator.And => OpCode.JumpIfFalseKeep,
            LogicalOperator.Or => OpCode.JumpIfTrueKeep,
            _ => OpCode.JumpIfNotNullishKeep,
        };
        Code.Jump(jump, -1, end);
        CompileExpression(logical.Right);
        Code.Mark(end);
    }

    // Assignment.

    private void CompileAssignment(AssignmentExpression assignment, bool valueNeeded)
    {
        switch (assignment.Target)
        {
            case Identifier identifier:
            {
                Location location = LocationOf(identifier.Binding, identifier.Name);
                if (assignment.Operator is { } op)
                {
                    Code.At(identifier.Start);
                    EmitLoad(location, identifier.Binding, identifier.Name);
                    CompileExpression(assignment.Value);
                    Code.At(assignment.Start);
                    Code.Emit(BinaryOpCode(op), -1);
                }
                else
                    CompileExpression(assignment.Value, identifier.Name);
                if (valueNeeded)
                    Code.Emit(OpCode.Dup, 1);
                Code.At(identifier.Start);
                EmitStore(location, initialize: false, identifier.Binding);
                return;
            }
            case MemberExpression { Object: not SuperExpression } member:
            {
                CompileExpression(member.Object);
                if (member.Computed)
                {
                    CompileExpression(member.Property!);
                    if (assignment.Operator is { } op)
                    {
                        Code.Emit(OpCode.Dup2, 2);
                        Code.At(member.Property!.Start);
                        Code.Emit(OpCode.GetElement, -1);
                        CompileExpression(assignment.Value);
                        Code.At(assignment.Start);
                        Code.Emit(BinaryOpCode(op), -1);
                    }
                    else
                        CompileExpression(assignment.Value);
                    Code.At(member.Property!.Start);
                    Code.Emit(OpCode.SetElement, -2);
                }
                else
                {
                    int key = KeyIndex(member.Name!);
                    if (assignment.Operator is { } op)
                    {
                        Code.Emit(OpCode.Dup, 1);
                        Code.At(NameOffset(member));
                        Code.Emit(OpCode.GetNamed, 0, key);
                        CompileExpression(assignment.Value);
                        Code.At(assignment.Start);
                        Code.Emit(BinaryOpCode(op), -1);
                    }
                    else
                        CompileExpression(assignment.Value);
                    Code.At(NameOffset(member));
                    Code.Emit(OpCode.SetNamed, -1, key);
                }
                if (!valueNeeded)
                    Code.Emit(OpCode.Pop, -1);
                return;
            }
            default:
                throw Unsupported("Destructuring is not supported yet", assignment.Target);
        }
    }

    private void CompileUpdate(UpdateExpression update, bool valueNeeded)
    {
        OpCode step = update.Increment ? OpCode.Increment : OpCode.Decrement;
        bool keepOld = valueNeeded && !update.Prefix;
        switch (update.Argument)
        {
            case Identifier identifier:
            {
                Location location = LocationOf(identifier.Binding, identifier.Name);
                Code.At(identifier.Start);
                EmitLoad(location, identifier.Binding, identifier.Name);
                Code.Emit(OpCode.ToNumber, 0);
                if (keepOld)
                    Code.Emit(OpCode.Dup, 1);
                Code.Emit(step, 0);
                if (valueNeeded && update.Prefix)
                    Code.Emit(OpCode.Dup, 1);
                EmitStore(location, initialize: false, identifier.Binding);
                return;
            }
            case MemberExpression { Object: not SuperExpression } member:
            {
                CompileExpression(member.Object);
                if (member.Computed)
                {
                    CompileExpression(member.Property!);
                    Code.Emit(OpCode.Dup2, 2);
                    Code.At(member.Property!.Start);
                    Code.Emit(OpCode.GetElement, -1);
                    Code.Emit(OpCode.ToNumber, 0);
                    if (keepOld)
                    {
                        Code.Emit(OpCode.Dup, 1);
                        Code.Emit(OpCode.Rot4, 0);
                    }
                    Code.Emit(step, 0);
                    Code.Emit(OpCode.SetElement, -2);
                }
                else
                {
                    int key = KeyIndex(member.Name!);
                    Code.Emit(OpCode.Dup, 1);
                    Code.At(NameOffset(member));
                    Code.Emit(OpCode.GetNamed, 0, key);
                    Code.Emit(OpCode.ToNumber, 0);
                    if (keepOld)
                    {
                        Code.Emit(OpCode.Dup, 1);
                        Code.Emit(OpCode.Rot3, 0);
                    }
                    Code.Emit(step, 0);
                    Code.Emit(OpCode.SetNamed, -1, key);
                }
                // The stack holds the old value under the new one, or the new one alone.
                if (keepOld || !valueNeeded)
                    Code.Emit(OpCode.Pop, -1);
                return;
            }
            default:
                throw Unsupported("Invalid left-hand side expression in postfix operation", update.Argument);
        }
    }

    // Members and calls.

    // Where a member's property name starts: V8 reports a failed read there.
    private static int NameOffset(MemberExpression member) =>
        member.Computed ? member.Property!.Start : member.End - member.Name!.Length;

    private void CompileMember(MemberExpression member)
    {
        if (member.Object is SuperExpression)
            throw Unsupported("super is not supported yet", member);
        CompileExpression(member.Object);
        if (member.Optional)
            EmitOptionalJump(0);
        if (member.Computed)
        {
            CompileExpression(member.Property!);
            Code.At(member.Property!.Start);
            Code.Emit(OpCode.GetElement, -1);
        }
        else
        {
            Code.At(NameOffset(member));
            Code.Emit(OpCode.GetNamed, 0, KeyIndex(member.Name!));
        }
    }

    private void EmitOptionalJump(int depth)
    {
        Emitter.Label end = _f.ChainEnd ?? throw new InvalidOperationException("An optional link outside a chain.");
        int pop = Code.Depth - _f.ChainDepth;
        Code.Jump(OpCode.OptionalJump, 0, end, -pop, depth, pop);
    }

    private void CompileCall(CallExpression call)
    {
        // Leaves the function, then `this`.
        switch (call.Callee)
        {
            case MemberExpression { Object: not SuperExpression } member:
                CompileExpression(member.Object);
                if (member.Optional)
                    EmitOptionalJump(0);
                if (member.Computed)
                {
                    CompileExpression(member.Property!);
                    Code.At(member.Property!.Start);
                    Code.Emit(OpCode.GetMethodElement, 0);
                }
                else
                {
                    Code.At(NameOffset(member));
                    Code.Emit(OpCode.GetMethod, 1, KeyIndex(member.Name!));
                }
                break;
            default:
                CompileExpression(call.Callee);
                Code.Emit(OpCode.PushUndefined, 1);
                break;
        }
        if (call.Optional)
            EmitOptionalJump(1);
        foreach (Expression argument in call.Arguments)
        {
            if (argument is SpreadElement)
                throw Unsupported("Spread is not supported yet", argument);
            CompileExpression(argument);
        }
        Code.At(call.Callee is MemberExpression callee ? NameOffset(callee) : call.Start);
        Code.Emit(OpCode.Call, -call.Arguments.Count - 1, call.Arguments.Count, CalleeText(call.Callee));
    }

    private void CompileNew(NewExpression expression)
    {
        CompileExpression(expression.Callee);
        foreach (Expression argument in expression.Arguments)
        {
            if (argument is SpreadElement)
                throw Unsupported("Spread is not supported yet", argument);
            CompileExpression(argument);
        }
        Code.At(expression.Start);
        Code.Emit(OpCode.New, -expression.Arguments.Count, expression.Arguments.Count, CalleeText(expression.Callee));
    }

    private void CompileChain(ChainExpression chain)
    {
        Emitter.Label? outerEnd = _f.ChainEnd;
        int outerDepth = _f.ChainDepth;
        var end = new Emitter.Label();
        var done = new Emitter.Label();
        _f.ChainEnd = end;
        _f.ChainDepth = Code.Depth;
        CompileExpression(chain.Expression);
        _f.ChainEnd = outerEnd;
        _f.ChainDepth = outerDepth;
        Code.Jump(OpCode.Jump, 0, done);
        Code.Mark(end);
        Code.Emit(OpCode.PushUndefined, 1);
        Code.Mark(done);
    }
}
