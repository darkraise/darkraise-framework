using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

// Classes, methods and accessors, `this` and super.
internal sealed partial class Compiler
{
    // Leaves the class's constructor on the stack. Its members are defined with the constructor and the prototype on
    // the stack; the name its methods see is bound once they all are.
    private void CompileClass(ClassNode node, string? name)
    {
        name = node.Name?.Name ?? name ?? "";
        bool pushed = EnterScope(node.Scope);
        if (node.SuperClass is not null)
        {
            CompileExpression(node.SuperClass);
            Code.At(node.SuperClass.Start);
        }
        _f.Functions.Add(
            node.Constructor is null ? DefaultConstructor(node, name) : CompileFunction(node.Constructor, name, node)
        );
        bool extends = node.SuperClass is not null;
        Code.Emit(OpCode.DefineClass, extends ? 1 : 2, _f.Functions.Count - 1, extends ? 1 : 0);
        foreach (ClassMethod member in node.Members)
        {
            if (member.Kind == MethodKind.Constructor)
                continue;
            MemberFlags flags = member.Kind switch
            {
                MethodKind.Getter => MemberFlags.Getter,
                MethodKind.Setter => MemberFlags.Setter,
                _ => MemberFlags.None,
            };
            if (member.IsStatic)
                flags |= MemberFlags.Static;
            CompileMember(member.Key, member.Computed, member.Function, flags);
        }
        Code.Emit(OpCode.Pop, -1);
        if (node.InnerBinding is { } inner)
        {
            Code.Emit(OpCode.Dup, 1);
            EmitStore(LocationOf(inner, inner.Name), initialize: true, inner);
        }
        ExitScope(pushed);
    }

    // Defines a method, getter or setter on the object literal or the class on the stack.
    private void CompileMember(Expression key, bool computed, FunctionNode function, MemberFlags flags)
    {
        if (computed)
        {
            CompileExpression(key);
            Code.Emit(OpCode.ToPropertyKey, 0);
            Code.At(function.Start);
            EmitClosure(function, "");
            Code.Emit(OpCode.DefineMemberComputed, -2, (int)flags);
            return;
        }
        string name = StaticKey(key);
        string prefix =
            (flags & MemberFlags.Getter) != 0 ? "get "
            : (flags & MemberFlags.Setter) != 0 ? "set "
            : "";
        Code.At(function.Start);
        EmitClosure(function, prefix + name);
        Code.Emit(OpCode.DefineMember, -1, (int)flags, KeyIndex(name));
    }

    // The constructor of a class that writes none: `constructor(...args) { super(...args); }` when it extends another.
    private FunctionTemplate DefaultConstructor(ClassNode node, string name)
    {
        FunctionBuilder outer = _f;
        var f = new FunctionBuilder(null, outer, strict: true);
        _f = f;
        Code.At(node.Start);
        if (node.SuperClass is null)
            Code.Emit(OpCode.ReturnUndefined, 0);
        else
        {
            f.NeedsArguments = true;
            Code.Emit(OpCode.LoadCallee, 1);
            Code.Emit(OpCode.SuperConstructor, 0);
            Code.Emit(OpCode.LoadNewTarget, 1);
            Code.Emit(OpCode.CreateRest, 1, 0);
            Code.Emit(OpCode.SuperCallSpread, -2, StringConstant(name));
            Code.Emit(OpCode.Return, -1);
        }
        _f = outer;
        FunctionKind kind = node.SuperClass is null ? FunctionKind.ClassConstructor : FunctionKind.DerivedConstructor;
        return Finish(f, name, node.Start, node.End, length: 0, parameterCount: 0, kind, isConstructor: true);
    }

    // `this`, new.target and the running function belong to the nearest function that is not an arrow; the program has
    // a builder without a node.
    private FunctionBuilder ThisOwner()
    {
        FunctionBuilder f = _f;
        while (f.IsArrow)
            f = f.Parent!;
        return f;
    }

    // One of the owner's frame values: from the frame, or, in an arrow function, from the owner's environment.
    private void EmitFrameValue(OpCode own, FunctionBuilder owner, Location? captured)
    {
        if (owner == _f)
        {
            Code.Emit(own, 1);
            return;
        }
        Location location = captured ?? throw new InvalidOperationException($"{own} was not captured.");
        Code.Emit(OpCode.LoadEnv, 1, _environments.Count - 1 - location.Environment, location.Index);
    }

    private void CompileThis()
    {
        FunctionBuilder owner = ThisOwner();
        if (owner.Node is null)
            Code.Emit(OpCode.LoadGlobalObject, 1);
        else if (owner.IsDerived)
        {
            EmitDerivedThis(owner, _environments.Count);
            Code.Emit(OpCode.CheckThis, 0);
        }
        else
            EmitFrameValue(OpCode.LoadThis, owner, owner.ThisLocation);
    }

    // A derived constructor's `this`, unbound or not, with `environments` of them live. It is in the environment alone
    // when arrow functions capture it, since super() may run in one.
    private void EmitDerivedThis(FunctionBuilder owner, int environments)
    {
        if (owner.ThisLocation is { } location)
            Code.Emit(OpCode.LoadEnv, 1, environments - 1 - location.Environment, location.Index);
        else
            Code.Emit(OpCode.LoadThis, 1);
    }

    private void CompileNewTarget()
    {
        FunctionBuilder owner = ThisOwner();
        if (owner.Node is null)
            Code.Emit(OpCode.PushUndefined, 1);
        else
            EmitFrameValue(OpCode.LoadNewTarget, owner, owner.NewTargetLocation);
    }

    private void CompileSuperCall(CallExpression call)
    {
        FunctionBuilder owner = ThisOwner();
        EmitFrameValue(OpCode.LoadCallee, owner, owner.CalleeLocation);
        Code.Emit(OpCode.SuperConstructor, 0);
        EmitFrameValue(OpCode.LoadNewTarget, owner, owner.NewTargetLocation);
        int className = StringConstant(owner.ClassName);
        if (CompileArguments(call.Arguments))
        {
            Code.At(call.Start);
            Code.Emit(OpCode.SuperCallSpread, -2, className);
        }
        else
        {
            Code.At(call.Start);
            Code.Emit(OpCode.SuperCall, -call.Arguments.Count - 1, call.Arguments.Count, className);
        }
        if (owner.ThisLocation is { } location)
            Code.Emit(OpCode.BindThisEnv, 0, _environments.Count - 1 - location.Environment, location.Index);
        else
            Code.Emit(OpCode.BindThis, 0);
    }
}
