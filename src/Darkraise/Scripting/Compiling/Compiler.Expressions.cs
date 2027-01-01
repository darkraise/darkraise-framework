using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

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

    // Leaves the expression's value on the stack. An anonymous function or class takes `name` as its name.
    private void CompileExpression(Expression expression, string? name = null)
    {
        Interpreter.EnsureStack();
        switch (expression)
        {
            case NumberLiteral number:
                EmitNumber(number.Value);
                return;
            case BigIntLiteral big:
                _f.Constants.Add(JsBigInt.From(big.Value));
                Code.Emit(OpCode.PushConst, 1, _f.Constants.Count - 1);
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
                CompileThis();
                return;
            case NewTargetExpression:
                CompileNewTarget();
                return;
            case TemplateLiteral template:
                CompileTemplate(template);
                return;
            case TemplateObjectExpression template:
                _f.TemplateSites.Add(new TemplateSite([.. template.Cooked], [.. template.Raw]));
                Code.Emit(OpCode.TemplateObject, 1, _f.TemplateSites.Count - 1);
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
                CompileExpression(conditional.Consequent);
                Code.Jump(OpCode.Jump, 0, end);
                Code.Mark(otherwise);
                CompileExpression(conditional.Alternate);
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
            case ImportCall import:
                CompileExpression(import.Specifier);
                if (import.Options is not null)
                    CompileExpression(import.Options);
                else
                    Code.Emit(OpCode.PushUndefined, 1);
                Code.At(import.Start);
                Code.Emit(OpCode.ImportCall, -1);
                return;
            case ImportMetaExpression meta:
                CompileExpression(meta.Parameter);
                return;
            case PrivateInExpression check:
                EmitLoad(LocationOf(check.Name.Binding, check.Name.Name), check.Name.Binding, check.Name.Name);
                CompileExpression(check.Object);
                Code.At(check.Start);
                Code.Emit(OpCode.HasPrivate, -1);
                return;
            case CallExpression call:
                CompileCall(call);
                return;
            case NewExpression newExpression:
                CompileNew(newExpression);
                return;
            case ChainExpression chain:
                CompileChainValue(chain);
                return;
            case RegExpLiteral literal:
                if (Realm.CheckPattern(literal.Pattern, literal.Flags) is { } invalid)
                    throw Unsupported(invalid, expression);
                Code.At(expression.Start);
                Code.Emit(OpCode.NewRegExp, 1, StringConstant(literal.Pattern), StringConstant(literal.Flags));
                return;
            case ClassExpression classExpression:
                Code.At(classExpression.Start);
                CompileClass(classExpression.Class, name);
                return;
            case YieldExpression yieldExpression:
                CompileYield(yieldExpression);
                return;
            case AwaitExpression awaitExpression:
                CompileExpression(awaitExpression.Argument);
                Code.At(awaitExpression.Start);
                EmitAwait();
                return;
            default:
                throw Unsupported($"{expression.GetType().Name} is not supported yet", expression);
        }
    }

    // Apart, as what a lambda captures is made for every call of the method it stands in.
    private void CompileChainValue(ChainExpression chain) => CompileChain(() => CompileExpression(chain.Expression), values: 1);

    private void CompileChainCallee(ChainExpression chain) => CompileChain(() => CompileCallee(chain.Expression), values: 2);

    private void CompileNameCallee(Identifier name) =>
        EmitWithObjects(name, OpCode.LoadNameMethod, 1, () => EmitBindingCallee(name));

    private void CompileTypeofName(Identifier identifier) =>
        EmitWithObjects(identifier, OpCode.LoadName, 0, () => EmitTypeofGlobal(identifier), () => Code.Emit(OpCode.Typeof, 0));

    private void CompileIdentifier(Identifier identifier)
    {
        Code.At(identifier.Start);
        EmitIdentifierLoad(identifier);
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
                // Each value becomes text before the next expression runs, which may change it.
                Code.At(template.Expressions[i].Start);
                Code.Emit(OpCode.ToText, 0);
                count++;
            }
        }
        Code.At(template.Start);
        Code.Emit(OpCode.TemplateConcat, 1 - count, count);
    }

    private void CompileObject(ObjectExpression obj)
    {
        int plain = obj.Properties.Count(node => node is Property { Method: false, Computed: false, Kind: PropertyKind.Init });
        Code.Emit(OpCode.NewObject, 1, Math.Min(plain, Runtime.ObjectLayout.MaxCount));
        foreach (Node node in obj.Properties)
        {
            if (node is SpreadElement spread)
            {
                CompileExpression(spread.Argument);
                Code.At(spread.Start);
                Code.Emit(OpCode.CopyProperties, -1);
                continue;
            }
            var property = (Property)node;
            if (property.Method || property.Kind != PropertyKind.Init)
            {
                MemberFlags flags = property.Kind switch
                {
                    PropertyKind.Get => MemberFlags.Getter | MemberFlags.Enumerable,
                    PropertyKind.Set => MemberFlags.Setter | MemberFlags.Enumerable,
                    _ => MemberFlags.Enumerable,
                };
                CompileMember(property.Key, property.Computed, ((FunctionExpression)property.Value).Function, flags);
                continue;
            }
            string? key = property.Computed ? null : StaticKey(property.Key);
            if (key == "__proto__" && !property.Shorthand)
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
            CompileKeyedValue(property.Value);
            Code.Emit(OpCode.DefineComputed, -2, IsAnonymousFunction(property.Value) ? 1 : 0);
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
                if (identifier.Objects is not null)
                    Code.At(identifier.Start);
                CompileTypeofName(identifier);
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
            case MemberExpression { Object: SuperExpression }:
                Code.At(argument.Start);
                Code.Emit(OpCode.ThrowReference, 1, StringConstant("Unsupported reference to 'super'"));
                return;
            case MemberExpression member:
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
            case Identifier identifier:
                EmitWithObjects(
                    identifier,
                    OpCode.DeleteName,
                    0,
                    () =>
                    {
                        if (identifier.Binding is null)
                            Code.Emit(OpCode.DeleteGlobal, 1, KeyIndex(identifier.Name));
                        else
                            Code.Emit(OpCode.PushFalse, 1);
                    }
                );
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
        Code.Jump(ShortCircuit(logical.Operator), -1, end);
        CompileExpression(logical.Right);
        Code.Mark(end);
    }

    // The jump taken, its value kept, when the left operand is the result.
    private static OpCode ShortCircuit(LogicalOperator op) =>
        op switch
        {
            LogicalOperator.And => OpCode.JumpIfFalseKeep,
            LogicalOperator.Or => OpCode.JumpIfTrueKeep,
            _ => OpCode.JumpIfNotNullishKeep,
        };

    // Assignment.

    // Leaves the value, whether or not it was assigned.
    private void CompileLogicalAssignment(AssignmentExpression assignment, LogicalOperator op)
    {
        var end = new Emitter.Label();
        if (assignment.Target is Identifier identifier)
        {
            Code.At(identifier.Start);
            EmitIdentifierLoad(identifier);
            Code.Jump(ShortCircuit(op), -1, end);
            CompileExpression(assignment.Value, assignment.IsParenthesized ? null : identifier.Name);
            Code.Emit(OpCode.Dup, 1);
            Code.At(identifier.Start);
            EmitIdentifierStore(identifier, initialize: false);
            Code.Mark(end);
            return;
        }
        var member = (MemberExpression)assignment.Target;
        var kept = new Emitter.Label();
        CompileReference(member);
        EmitReferenceCopy(member);
        EmitMemberLoad(member);
        Code.Jump(ShortCircuit(op), -1, kept);
        CompileExpression(assignment.Value);
        EmitMemberStore(member);
        Code.Jump(OpCode.Jump, 0, end);
        Code.Mark(kept);
        // The reference is still under the value.
        if (KeyIsOnStack(member))
        {
            Code.Emit(OpCode.Rot3, 0);
            Code.Emit(OpCode.Pop, -1);
        }
        else
            Code.Emit(OpCode.Swap, 0);
        Code.Emit(OpCode.Pop, -1);
        Code.Mark(end);
    }

    private void CompileAssignment(AssignmentExpression assignment, bool valueNeeded)
    {
        if (assignment.Logical is { } logical)
        {
            CompileLogicalAssignment(assignment, logical);
            if (!valueNeeded)
                Code.Emit(OpCode.Pop, -1);
            return;
        }
        switch (assignment.Target)
        {
            case Identifier identifier:
            {
                if (assignment.Operator is { } op)
                {
                    Code.At(identifier.Start);
                    EmitIdentifierLoad(identifier);
                    CompileExpression(assignment.Value);
                    Code.At(assignment.Start);
                    Code.Emit(BinaryOpCode(op), -1);
                }
                else
                    CompileExpression(assignment.Value, assignment.IsParenthesized ? null : identifier.Name);
                if (valueNeeded)
                    Code.Emit(OpCode.Dup, 1);
                Code.At(identifier.Start);
                EmitIdentifierStore(identifier, initialize: false);
                return;
            }
            case MemberExpression member:
            {
                CompileReference(member);
                if (assignment.Operator is { } op)
                {
                    EmitReferenceCopy(member);
                    EmitMemberLoad(member);
                    CompileExpression(assignment.Value);
                    Code.At(assignment.Start);
                    Code.Emit(BinaryOpCode(op), -1);
                }
                else
                    CompileExpression(assignment.Value);
                EmitMemberStore(member);
                if (!valueNeeded)
                    Code.Emit(OpCode.Pop, -1);
                return;
            }
            default:
                CompileExpression(assignment.Value);
                if (valueNeeded)
                    Code.Emit(OpCode.Dup, 1);
                CompileBinding(assignment.Target, initialize: false, assignment.Value);
                return;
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
                if (
                    !valueNeeded
                    && identifier.Objects is null
                    && location.Kind == LocationKind.Register
                    && identifier.Binding is { } binding
                    && binding.Kind is not (BindingKind.Const or BindingKind.ClassName or BindingKind.FunctionName)
                )
                {
                    bool check = IsChecked(location, binding);
                    int register = check ? RegisterOf(location, binding) : location.Index;
                    Code.Emit(OpCode.StepLocal, 0, register, check ? KeyIndex(identifier.Name) : -1, update.Increment ? 1 : -1);
                    return;
                }
                EmitIdentifierLoad(identifier);
                Code.Emit(OpCode.ToNumeric, 0);
                if (keepOld)
                    Code.Emit(OpCode.Dup, 1);
                Code.Emit(step, 0);
                if (valueNeeded && update.Prefix)
                    Code.Emit(OpCode.Dup, 1);
                EmitIdentifierStore(identifier, initialize: false);
                return;
            }
            case MemberExpression member:
            {
                CompileReference(member);
                EmitReferenceCopy(member);
                EmitMemberLoad(member);
                Code.Emit(OpCode.ToNumeric, 0);
                if (keepOld)
                {
                    Code.Emit(OpCode.Dup, 1);
                    Code.Emit(KeyIsOnStack(member) ? OpCode.Rot4 : OpCode.Rot3, 0);
                }
                Code.Emit(step, 0);
                EmitMemberStore(member);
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
        {
            CompileReference(member);
            EmitMemberLoad(member);
            return;
        }
        CompileExpression(member.Object);
        if (member.Optional)
            EmitOptionalJump(0);
        CompileMemberKey(member);
        EmitMemberLoad(member);
    }

    // A member as a reference: its object and, when computed, its key. `super.x` has `this` and the key.
    private void CompileReference(MemberExpression member)
    {
        if (member.Object is SuperExpression)
            CompileThis();
        else
            CompileExpression(member.Object);
        if (member.Object is SuperExpression && !member.Computed)
            EmitString(member.Name!);
        else
            CompileMemberKey(member);
    }

    // The key of o[key] and of o.#x; o.x keeps its key in the instruction.
    private void CompileMemberKey(MemberExpression member)
    {
        if (member.PrivateName is { } name)
            EmitLoad(LocationOf(name.Binding, name.Name), name.Binding, name.Name);
        else if (member.Computed)
            CompileExpression(member.Property!);
    }

    private static bool KeyIsOnStack(MemberExpression member) =>
        member.Computed || member.PrivateName is not null || member.Object is SuperExpression;

    private void EmitReferenceCopy(MemberExpression member)
    {
        if (KeyIsOnStack(member))
            Code.Emit(OpCode.Dup2, 2);
        else
            Code.Emit(OpCode.Dup, 1);
    }

    // reference → value
    private void EmitMemberLoad(MemberExpression member)
    {
        Code.At(NameOffset(member));
        if (member.Object is SuperExpression)
            Code.Emit(OpCode.GetSuper, -1);
        else if (member.PrivateName is not null)
            Code.Emit(OpCode.GetPrivate, -1);
        else if (member.Computed)
            Code.Emit(OpCode.GetElement, -1);
        else
            Code.Emit(OpCode.GetNamed, 0, KeyIndex(member.Name!));
    }

    // reference value → value
    private void EmitMemberStore(MemberExpression member)
    {
        Code.At(NameOffset(member));
        if (member.Object is SuperExpression)
            Code.Emit(OpCode.SetSuper, -2);
        else if (member.PrivateName is not null)
            Code.Emit(OpCode.SetPrivate, -2);
        else if (member.Computed)
            Code.Emit(OpCode.SetElement, -2);
        else
            Code.Emit(OpCode.SetNamed, -1, KeyIndex(member.Name!));
    }

    private void EmitOptionalJump(int depth)
    {
        Emitter.Label end = _f.ChainEnd ?? throw new InvalidOperationException("An optional link outside a chain.");
        int pop = Code.Depth - _f.ChainDepth;
        Code.Jump(OpCode.OptionalJump, 0, end, -pop, depth, pop);
    }

    private void CompileCall(CallExpression call)
    {
        if (call.Callee is SuperExpression)
        {
            CompileSuperCall(call);
            return;
        }
        CompileCallee(call.Callee);
        if (call.Optional)
            EmitOptionalJump(1);
        bool spread = CompileArguments(call.Arguments);
        Code.At(call.Callee is MemberExpression callee ? NameOffset(callee) : call.Start);
        int text = SourceText(call.Callee);
        if (call.Eval is not null)
            EmitEvalCall(call, spread, text);
        else if (spread)
            Code.Emit(OpCode.CallSpread, -2, text);
        else
            Code.Emit(OpCode.Call, -call.Arguments.Count - 1, call.Arguments.Count, text);
    }

    // Leaves the function, then the `this` it is called with.
    private void CompileCallee(Expression callee)
    {
        switch (callee)
        {
            case MemberExpression { Object: SuperExpression } member:
                CompileThis();
                CompileReference(member);
                EmitMemberLoad(member);
                Code.Emit(OpCode.Swap, 0);
                break;
            case MemberExpression member:
                CompileExpression(member.Object);
                if (member.Optional)
                    EmitOptionalJump(0);
                if (member.PrivateName is not null)
                {
                    CompileMemberKey(member);
                    Code.At(NameOffset(member));
                    Code.Emit(OpCode.GetPrivateMethod, 0);
                }
                else if (member.Computed)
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
            case ChainExpression chain:
                // (a?.b)() calls b on a, as a.b() does.
                CompileChainCallee(chain);
                break;
            case Identifier { Objects: not null } name:
                Code.At(name.Start);
                CompileNameCallee(name);
                break;
            case Identifier name:
                Code.At(name.Start);
                EmitBindingCallee(name);
                break;
            default:
                CompileExpression(callee);
                Code.Emit(OpCode.PushUndefined, 1);
                break;
        }
    }

    private void CompileNew(NewExpression expression)
    {
        CompileExpression(expression.Callee);
        bool spread = CompileArguments(expression.Arguments);
        Code.At(expression.Start);
        int text = SourceText(expression.Callee);
        if (spread)
            Code.Emit(OpCode.NewSpread, -1, text);
        else
            Code.Emit(OpCode.New, -expression.Arguments.Count, expression.Arguments.Count, text);
    }

    // `compile` leaves that many values; a short-circuit in it leaves as many undefined ones.
    private void CompileChain(Action compile, int values)
    {
        Emitter.Label? outerEnd = _f.ChainEnd;
        int outerDepth = _f.ChainDepth;
        var end = new Emitter.Label();
        var done = new Emitter.Label();
        _f.ChainEnd = end;
        _f.ChainDepth = Code.Depth;
        compile();
        _f.ChainEnd = outerEnd;
        _f.ChainDepth = outerDepth;
        Code.Jump(OpCode.Jump, 0, done);
        Code.Mark(end);
        for (int i = 0; i < values; i++)
            Code.Emit(OpCode.PushUndefined, 1);
        Code.Mark(done);
    }
}
