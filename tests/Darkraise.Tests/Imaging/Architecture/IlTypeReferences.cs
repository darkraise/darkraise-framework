using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Emit;

namespace Darkraise.Imaging.Tests.Architecture;

// The types a type's method bodies name: every type, method, field and token operand in their IL, resolved through
// the module, with each member's declaring type and signature types.
internal static class IlTypeReferences
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly OpCode[] OneByte = new OpCode[0x100];
    private static readonly OpCode[] TwoByte = new OpCode[0x100];
    private static readonly bool[] OneByteKnown = new bool[0x100];
    private static readonly bool[] TwoByteKnown = new bool[0x100];

    static IlTypeReferences()
    {
        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var op = (OpCode)field.GetValue(null)!;
            int value = (ushort)op.Value;
            if (op.Size == 1)
            {
                OneByte[value] = op;
                OneByteKnown[value] = true;
            }
            else
            {
                TwoByte[value & 0xFF] = op;
                TwoByteKnown[value & 0xFF] = true;
            }
        }
    }

    public static IReadOnlySet<Type> Of(Type type)
    {
        var found = new HashSet<Type>();
        IEnumerable<MethodBase> methods = [.. type.GetMethods(Declared), .. type.GetConstructors(Declared)];
        foreach (MethodBase method in methods)
            Walk(method, found);
        return found;
    }

    // Those types with the ones the type's own declaration names: its base, interfaces, fields, properties and the
    // signatures of its methods and constructors.
    public static IReadOnlySet<Type> WithSignatures(Type type)
    {
        var found = new HashSet<Type>(Of(type));
        Add(type.BaseType, found);
        foreach (Type contract in type.GetInterfaces())
            Add(contract, found);
        foreach (FieldInfo field in type.GetFields(Declared))
            Add(field.FieldType, found);
        foreach (PropertyInfo property in type.GetProperties(Declared))
            Add(property.PropertyType, found);
        IEnumerable<MethodBase> methods = [.. type.GetMethods(Declared), .. type.GetConstructors(Declared)];
        foreach (MethodBase method in methods)
        {
            if (method is MethodInfo info)
                Add(info.ReturnType, found);
            foreach (ParameterInfo parameter in method.GetParameters())
                Add(parameter.ParameterType, found);
        }
        return found;
    }

    // Adds a type with its element and generic argument types; generic parameters name nothing.
    public static void Add(Type? type, ISet<Type> found)
    {
        if (type is null || type.IsGenericParameter)
            return;
        if (type.HasElementType)
        {
            Add(type.GetElementType(), found);
            return;
        }
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            foreach (Type argument in type.GetGenericArguments())
                Add(argument, found);
            type = type.GetGenericTypeDefinition();
        }
        found.Add(type);
    }

    // The member each type, method, field and token operand of a method's body resolves to, in IL order.
    public static IEnumerable<MemberInfo> Members(MethodBase method)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
            yield break;
        Module module = method.Module;
        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } declaring
            ? declaring.GetGenericArguments()
            : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int at = 0;
        while (at < il.Length)
        {
            OpCode op;
            if (il[at] == 0xFE)
            {
                if (!TwoByteKnown[il[at + 1]])
                    throw new InvalidOperationException(
                        $"Unknown opcode FE {il[at + 1]:X2} in {method.DeclaringType}.{method.Name}."
                    );
                op = TwoByte[il[at + 1]];
                at += 2;
            }
            else
            {
                if (!OneByteKnown[il[at]])
                    throw new InvalidOperationException($"Unknown opcode {il[at]:X2} in {method.DeclaringType}.{method.Name}.");
                op = OneByte[il[at]];
                at += 1;
            }

            MemberInfo? member = null;
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    at += 1;
                    break;
                case OperandType.InlineVar:
                    at += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    at += 8;
                    break;
                case OperandType.InlineSwitch:
                    at += 4 + (4 * BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(at)));
                    break;
                case OperandType.InlineType:
                    member = module.ResolveType(Token(il, at), typeArguments, methodArguments);
                    at += 4;
                    break;
                case OperandType.InlineMethod:
                    member = module.ResolveMethod(Token(il, at), typeArguments, methodArguments);
                    at += 4;
                    break;
                case OperandType.InlineField:
                    member = module.ResolveField(Token(il, at), typeArguments, methodArguments);
                    at += 4;
                    break;
                case OperandType.InlineTok:
                    member = module.ResolveMember(Token(il, at), typeArguments, methodArguments);
                    at += 4;
                    break;
                default:
                    at += 4;
                    break;
            }

            if (member is not null)
                yield return member;
        }
    }

    private static void Walk(MethodBase method, ISet<Type> found)
    {
        foreach (MemberInfo member in Members(method))
            AddMember(member, found);
    }

    private static int Token(byte[] il, int at) => BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(at));

    private static void AddMember(MemberInfo? member, ISet<Type> found)
    {
        switch (member)
        {
            case Type type:
                Add(type, found);
                break;
            case FieldInfo field:
                Add(field.DeclaringType, found);
                Add(field.FieldType, found);
                break;
            case MethodBase method:
                Add(method.DeclaringType, found);
                if (method is MethodInfo info)
                    Add(info.ReturnType, found);
                foreach (ParameterInfo parameter in method.GetParameters())
                    Add(parameter.ParameterType, found);
                if (method.IsGenericMethod)
                    foreach (Type argument in method.GetGenericArguments())
                        Add(argument, found);
                break;
        }
    }
}
