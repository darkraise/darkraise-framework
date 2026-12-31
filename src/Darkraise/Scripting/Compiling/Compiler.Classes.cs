using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

// Classes, methods and accessors, `this` and super.
internal sealed partial class Compiler
{
    // Leaves the class's constructor on the stack. Its members are defined with the constructor and the prototype on
    // the stack; the name its methods see is bound once they all are.
    private void CompileClass(ClassNode node, string? name, bool keyBelow = false)
    {
        name = node.Name?.Name ?? name ?? "";
        bool pushed = EnterScope(node.Scope);
        string className = name.Length > 0 ? name : "anonymous";
        foreach (ClassMember member in node.Members)
        {
            // An accessor pair has one name, which its first half makes.
            if (member.PrivateName is not { } privateName || !_madeNames.Add(privateName))
                continue;
            PrivateKind kind = member switch
            {
                ClassField => PrivateKind.Field,
                { IsStatic: true } => PrivateKind.StaticMethod,
                _ => PrivateKind.Method,
            };
            Code.Emit(OpCode.NewPrivateName, 1, StringConstant(privateName.Name), StringConstant(className), (int)kind);
            EmitStore(_f.Locations[privateName]);
        }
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
        if (keyBelow)
            Code.Emit(OpCode.NameClass, 0);
        foreach (ClassMember member in node.Members)
        {
            switch (member)
            {
                case ClassMethod { Kind: not MethodKind.Constructor } method:
                    CompileClassMethod(method);
                    break;
                case ClassField { KeyBinding: { } key }:
                    CompileExpression(member.Key!);
                    Code.Emit(OpCode.ToPropertyKey, 0);
                    EmitStore(_f.Locations[key]);
                    break;
            }
        }
        if (node.InitializerBinding is { } initializer)
        {
            EmitClosure(node.Initializer!, "", homeDepth: 0);
            EmitStore(_f.Locations[initializer]);
        }
        Code.Emit(OpCode.Pop, -1);
        if (node.InnerBinding is { } inner)
        {
            Code.Emit(OpCode.Dup, 1);
            EmitStore(LocationOf(inner, inner.Name), initialize: true, inner);
        }
        // Static fields and blocks run in source order, once the class is complete.
        foreach (ClassMember member in node.Members)
        {
            FunctionNode? function = member switch
            {
                ClassField field => field.Initializer,
                StaticBlock block => block.Function,
                _ => null,
            };
            if (function is null)
                continue;
            Code.At(member.Start);
            Code.Emit(OpCode.Dup, 1);
            EmitClosure(function, "", homeDepth: 0);
            EmitInitializerCall();
        }
        ExitScope(pushed);
    }

    private readonly HashSet<Binding> _madeNames = [];

    // object function → : calls it on the object.
    private void EmitInitializerCall()
    {
        Code.Emit(OpCode.Swap, 0);
        Code.Emit(OpCode.Call, -1, 0, StringConstant(""));
        Code.Emit(OpCode.Pop, -1);
    }

    // object → object, with the private methods and fields of the class whose constructor `owner` is.
    private void EmitInstanceInitializer(FunctionBuilder owner)
    {
        if (owner.Initializer is not { } initializer)
            return;
        Code.Emit(OpCode.Dup, 1);
        EmitLoad(LocationOf(initializer, initializer.Name), initializer, initializer.Name);
        EmitInitializerCall();
    }

    private void CompileClassMethod(ClassMethod method)
    {
        MemberFlags flags = method.Kind switch
        {
            MethodKind.Getter => MemberFlags.Getter,
            MethodKind.Setter => MemberFlags.Setter,
            _ => MemberFlags.None,
        };
        if (method.IsStatic)
            flags |= MemberFlags.Static;
        if (method.PrivateName is not { } privateName)
        {
            CompileMember(method.Key!, method.Computed, method.Function, flags);
            return;
        }
        Code.At(method.Function.Start);
        if (method.FunctionBinding is { } kept)
        {
            EmitClosure(method.Function, NameOf(flags, privateName.Name), homeDepth: 0);
            EmitStore(_f.Locations[kept]);
            return;
        }
        EmitLoad(_f.Locations[privateName], privateName, privateName.Name);
        EmitClosure(method.Function, NameOf(flags, privateName.Name), homeDepth: 2);
        Code.Emit(OpCode.DefinePrivateMember, -2, (int)flags);
    }

    // In an initializer: defines the field on `this`.
    private void CompileFieldDefinition(ClassField field)
    {
        Code.At(field.Start);
        CompileThis();
        string? name = field.Computed ? null : StaticKey(field.Key!);
        if ((field.PrivateName ?? field.KeyBinding) is { } key)
            EmitLoad(LocationOf(key, key.Name), key, key.Name);
        else
            EmitString(name!);
        if (field.Value is null)
            Code.Emit(OpCode.PushUndefined, 1);
        else
            CompileKeyedValue(field.Value, name);
        Code.At(field.Start);
        if (field.PrivateName is not null)
            Code.Emit(OpCode.DefinePrivate, -2);
        else
            Code.Emit(OpCode.DefineClassField, -2, name is null && IsAnonymousFunction(field.Value) ? 1 : 0);
        Code.Emit(OpCode.Pop, -1);
    }

    private void CompilePrivateMethodDefinition(ClassMethod method)
    {
        MemberFlags flags = method.Kind switch
        {
            MethodKind.Getter => MemberFlags.Getter,
            MethodKind.Setter => MemberFlags.Setter,
            _ => MemberFlags.None,
        };
        Code.At(method.Start);
        CompileThis();
        EmitLoad(LocationOf(method.PrivateName, ""), method.PrivateName, "");
        EmitLoad(LocationOf(method.FunctionBinding, ""), method.FunctionBinding, "");
        Code.Emit(OpCode.DefinePrivateMember, -2, (int)flags);
        Code.Emit(OpCode.Pop, -1);
    }

    // The value of a property whose key, when it has no name, is on the stack. A function takes that key as its name when
    // the property is defined, a class before its static members, which may read or replace it.
    private void CompileKeyedValue(Expression value, string? name = null)
    {
        if (name is null && value is ClassExpression { Class: { Name: null } node })
        {
            Code.At(value.Start);
            CompileClass(node, null, keyBelow: true);
        }
        else
            CompileExpression(value, name);
    }

    private static bool IsAnonymousFunction(Expression? value) => value is FunctionExpression { Function.Name: null };

    private static string NameOf(MemberFlags flags, string name)
    {
        if ((flags & (MemberFlags.Getter | MemberFlags.Setter)) == 0)
            return name;
        Heap.Allocate(Heap.StringBytes(name.Length + 4));
        return ((flags & MemberFlags.Getter) != 0 ? "get " : "set ") + name;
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
        Code.At(function.Start);
        EmitClosure(function, NameOf(flags, name));
        Code.Emit(OpCode.DefineMember, -1, (int)flags, KeyIndex(name));
    }

    // The constructor of a class that writes none: `constructor(...args) { super(...args); }` when it extends another.
    private FunctionTemplate DefaultConstructor(ClassNode node, string name)
    {
        FunctionBuilder outer = _f;
        var f = new FunctionBuilder(null, outer, strict: true) { Initializer = node.InitializerBinding };
        _f = f;
        Code.At(node.Start);
        if (node.SuperClass is null)
        {
            if (f.Initializer is not null)
            {
                Code.Emit(OpCode.LoadThis, 1);
                EmitInstanceInitializer(f);
                Code.Emit(OpCode.Pop, -1);
            }
            Code.Emit(OpCode.ReturnUndefined, 0);
        }
        else
        {
            f.NeedsArguments = true;
            Code.Emit(OpCode.LoadCallee, 1);
            Code.Emit(OpCode.SuperConstructor, 0);
            Code.Emit(OpCode.LoadNewTarget, 1);
            Code.Emit(OpCode.CreateRest, 1, 0);
            Code.Emit(OpCode.SuperCallSpread, -2, StringConstant(name));
            EmitInstanceInitializer(f);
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
        EmitInstanceInitializer(owner);
    }
}
