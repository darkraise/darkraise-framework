using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Query;

/// <summary>A scalar result read from its column into <typeparamref name="TResult"/> without boxing.</summary>
/// <typeparam name="TResult">The result type: a scalar type the model maps, its nullable form or an enum.</typeparam>
[Experimental("DRDATA001")]
internal sealed class ScalarShaper<TResult>(ScalarProjection plan, string member) : QueryShaper<TResult>
{
    private readonly int ordinal = plan.Ordinal;
    private readonly bool refusesNull = !Shaping.AcceptsNull(typeof(TResult));
    private readonly bool enumText = plan.Kind == ScalarKind.String && Shaping.EnumOf(typeof(TResult)) is not null;

    /// <inheritdoc />
    public override TResult Shape(RowReader reader, ShapingContext context)
    {
        if (refusesNull && reader.IsNull(ordinal))
            throw Shaping.NullInto(member, plan.Source);
        return enumText
            ? TextEnumRead<TResult>.Read(reader, ordinal, member, plan.Source)
            : ScalarRead<TResult>.Read(reader, ordinal);
    }
}

/// <summary>
/// An object built by its constructor, arguments boxed, then its bound properties set: through typed setters at the top
/// level, through <see cref="InvokerBinding"/> when nested, for a nullable enum and for a value that is not a scalar.
/// </summary>
/// <typeparam name="TResult">The result type the shaper returns.</typeparam>
[Experimental("DRDATA001")]
internal sealed class NewShaper<TResult> : QueryShaper<TResult>
{
    private readonly ConstructorInvoker constructor;
    private readonly QueryShaper<object?>[] arguments;
    private readonly PropertyBinding[] bindings;

    /// <summary>The shaper of <paramref name="plan"/>; <paramref name="typedSetters"/> when the result type is the plan's own reference type.</summary>
    public NewShaper(NewProjection plan, bool typedSetters)
    {
        constructor = ConstructorInvoker.Create(plan.Constructor);
        ParameterInfo[] parameters = plan.Constructor.GetParameters();
        arguments = new QueryShaper<object?>[plan.Arguments.Count];
        for (int i = 0; i < arguments.Length; i++)
        {
            string member = Shaping.ParameterMember(plan.ResultType, parameters[i]);
            arguments[i] = Shaping.Part(plan.Arguments[i], parameters[i].ParameterType, member);
        }
        bindings = new PropertyBinding[plan.Bindings.Count];
        for (int i = 0; i < bindings.Length; i++)
        {
            (PropertyInfo property, ProjectionPlan value) = plan.Bindings[i];
            string member = Shaping.PropertyMember(plan.ResultType, property);
            bindings[i] =
                (
                    typedSetters && value is ScalarProjection scalar
                        ? TypedBindings.Create<TResult>(property, scalar, member)
                        : null
                ) ?? new InvokerBinding(property, Shaping.Part(value, property.PropertyType, member));
        }
    }

    /// <inheritdoc />
    public override TResult Shape(RowReader reader, ShapingContext context)
    {
        object instance = Construct(reader, context);
        foreach (PropertyBinding binding in bindings)
            binding.Apply(instance, reader, context);
        return (TResult)instance;
    }

    private object Construct(RowReader reader, ShapingContext context)
    {
        QueryShaper<object?>[] parts = arguments;
        switch (parts.Length)
        {
            case 0:
                return constructor.Invoke()!;
            case 1:
                return constructor.Invoke(parts[0].Shape(reader, context))!;
            case 2:
                return constructor.Invoke(parts[0].Shape(reader, context), parts[1].Shape(reader, context))!;
            case 3:
                return constructor.Invoke(
                    parts[0].Shape(reader, context),
                    parts[1].Shape(reader, context),
                    parts[2].Shape(reader, context)
                )!;
            case 4:
                return constructor.Invoke(
                    parts[0].Shape(reader, context),
                    parts[1].Shape(reader, context),
                    parts[2].Shape(reader, context),
                    parts[3].Shape(reader, context)
                )!;
            default:
                object?[] values = new object?[parts.Length];
                for (int i = 0; i < values.Length; i++)
                    values[i] = parts[i].Shape(reader, context);
                return constructor.Invoke(values)!;
        }
    }
}

/// <summary>Sets one bound property of an object a <see cref="NewShaper{TResult}"/> built.</summary>
[Experimental("DRDATA001")]
internal abstract class PropertyBinding
{
    /// <summary>Reads the property's value from the row and sets it on <paramref name="instance"/>.</summary>
    public abstract void Apply(object instance, RowReader reader, ShapingContext context);
}

/// <summary>
/// A property set through <see cref="MethodInvoker"/> with a boxed value: a nested initializer's, a nullable enum, and a
/// value that is an entity or another projection (spec §3.7).
/// </summary>
[Experimental("DRDATA001")]
internal sealed class InvokerBinding(PropertyInfo property, QueryShaper<object?> value) : PropertyBinding
{
    private readonly MethodInvoker setter = MethodInvoker.Create(
        property.SetMethod
            ?? throw new InvalidOperationException($"{property.DeclaringType?.Name}.{property.Name} has no setter.")
    );

    /// <inheritdoc />
    public override void Apply(object instance, RowReader reader, ShapingContext context) =>
        setter.Invoke(instance, value.Shape(reader, context));
}

/// <summary>Typed setters <c>Action&lt;TResult, TProperty&gt;</c> for the scalar types the model maps.</summary>
[Experimental("DRDATA001")]
internal static class TypedBindings
{
    /// <summary>A typed binding for <paramref name="property"/>, or null where only <see cref="InvokerBinding"/> sets it.</summary>
    public static PropertyBinding? Create<TResult>(PropertyInfo property, ScalarProjection plan, string member)
    {
        MethodInfo? setter = property.SetMethod;
        if (setter is null)
            return null;
        Type type = property.PropertyType;
        if (type.IsEnum)
            return Enum<TResult>(setter, plan, member, type);
        if (plan.Kind == ScalarKind.String && Shaping.EnumOf(type) is not null)
            return null;
        return type switch
        {
            _ when type == typeof(bool) => new TypedBinding<TResult, bool>(setter, plan, member),
            _ when type == typeof(bool?) => new TypedBinding<TResult, bool?>(setter, plan, member),
            _ when type == typeof(short) => new TypedBinding<TResult, short>(setter, plan, member),
            _ when type == typeof(short?) => new TypedBinding<TResult, short?>(setter, plan, member),
            _ when type == typeof(int) => new TypedBinding<TResult, int>(setter, plan, member),
            _ when type == typeof(int?) => new TypedBinding<TResult, int?>(setter, plan, member),
            _ when type == typeof(long) => new TypedBinding<TResult, long>(setter, plan, member),
            _ when type == typeof(long?) => new TypedBinding<TResult, long?>(setter, plan, member),
            _ when type == typeof(float) => new TypedBinding<TResult, float>(setter, plan, member),
            _ when type == typeof(float?) => new TypedBinding<TResult, float?>(setter, plan, member),
            _ when type == typeof(double) => new TypedBinding<TResult, double>(setter, plan, member),
            _ when type == typeof(double?) => new TypedBinding<TResult, double?>(setter, plan, member),
            _ when type == typeof(decimal) => new TypedBinding<TResult, decimal>(setter, plan, member),
            _ when type == typeof(decimal?) => new TypedBinding<TResult, decimal?>(setter, plan, member),
            _ when type == typeof(Guid) => new TypedBinding<TResult, Guid>(setter, plan, member),
            _ when type == typeof(Guid?) => new TypedBinding<TResult, Guid?>(setter, plan, member),
            _ when type == typeof(DateOnly) => new TypedBinding<TResult, DateOnly>(setter, plan, member),
            _ when type == typeof(DateOnly?) => new TypedBinding<TResult, DateOnly?>(setter, plan, member),
            _ when type == typeof(TimeOnly) => new TypedBinding<TResult, TimeOnly>(setter, plan, member),
            _ when type == typeof(TimeOnly?) => new TypedBinding<TResult, TimeOnly?>(setter, plan, member),
            _ when type == typeof(DateTime) => new TypedBinding<TResult, DateTime>(setter, plan, member),
            _ when type == typeof(DateTime?) => new TypedBinding<TResult, DateTime?>(setter, plan, member),
            _ when type == typeof(DateTimeOffset) => new TypedBinding<TResult, DateTimeOffset>(setter, plan, member),
            _ when type == typeof(DateTimeOffset?) => new TypedBinding<TResult, DateTimeOffset?>(setter, plan, member),
            _ when type == typeof(TimeSpan) => new TypedBinding<TResult, TimeSpan>(setter, plan, member),
            _ when type == typeof(TimeSpan?) => new TypedBinding<TResult, TimeSpan?>(setter, plan, member),
            _ when type == typeof(string) => new TypedBinding<TResult, string?>(setter, plan, member),
            _ when type == typeof(byte[]) => new TypedBinding<TResult, byte[]?>(setter, plan, member),
            _ => null,
        };
    }

    // A non-nullable enum's setter binds over its underlying integer type, as the model's binders bind it.
    private static PropertyBinding Enum<TResult>(MethodInfo setter, ScalarProjection plan, string member, Type enumType) =>
        Type.GetTypeCode(System.Enum.GetUnderlyingType(enumType)) switch
        {
            TypeCode.Byte => new EnumBinding<TResult, byte>(setter, plan, member, enumType),
            TypeCode.SByte => new EnumBinding<TResult, sbyte>(setter, plan, member, enumType),
            TypeCode.Int16 => new EnumBinding<TResult, short>(setter, plan, member, enumType),
            TypeCode.UInt16 => new EnumBinding<TResult, ushort>(setter, plan, member, enumType),
            TypeCode.Int32 => new EnumBinding<TResult, int>(setter, plan, member, enumType),
            TypeCode.UInt32 => new EnumBinding<TResult, uint>(setter, plan, member, enumType),
            TypeCode.UInt64 => new EnumBinding<TResult, ulong>(setter, plan, member, enumType),
            _ => new EnumBinding<TResult, long>(setter, plan, member, enumType),
        };
}

/// <summary>A property of a scalar type set through <c>Action&lt;TResult, TProperty&gt;</c>.</summary>
[Experimental("DRDATA001")]
internal sealed class TypedBinding<TResult, TProperty>(MethodInfo setter, ScalarProjection plan, string member) : PropertyBinding
{
    private readonly Action<TResult, TProperty> set = setter.CreateDelegate<Action<TResult, TProperty>>();
    private readonly int ordinal = plan.Ordinal;
    private readonly bool refusesNull = !Shaping.AcceptsNull(typeof(TProperty));

    /// <inheritdoc />
    public override void Apply(object instance, RowReader reader, ShapingContext context)
    {
        if (refusesNull && reader.IsNull(ordinal))
            throw Shaping.NullInto(member, plan.Source);
        set((TResult)instance, ScalarRead<TProperty>.Read(reader, ordinal));
    }
}

/// <summary>A non-nullable enum property set through <c>Action&lt;TResult, TUnderlying&gt;</c>, from a number or a name.</summary>
[Experimental("DRDATA001")]
internal sealed class EnumBinding<TResult, TUnderlying>(MethodInfo setter, ScalarProjection plan, string member, Type enumType)
    : PropertyBinding
    where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
{
    private readonly Action<TResult, TUnderlying> set = setter.CreateDelegate<Action<TResult, TUnderlying>>();
    private readonly int ordinal = plan.Ordinal;
    private readonly EnumNames? names = plan.Kind == ScalarKind.String ? EnumNames.For(enumType) : null;

    /// <inheritdoc />
    public override void Apply(object instance, RowReader reader, ShapingContext context)
    {
        if (reader.IsNull(ordinal))
            throw Shaping.NullInto(member, plan.Source);
        long wide;
        if (names is null)
            wide = EnumWidth<TUnderlying>.ReadWide(reader, ordinal, plan.Kind);
        else if (!names.TryGetValue(reader.GetString(ordinal), out wide))
            throw Shaping.UnknownName(member, plan.Source, enumType);
        if (!EnumWidth<TUnderlying>.TryNarrow(wide, out TUnderlying value))
            throw Shaping.OutOfRange(member, plan.Source, enumType);
        set((TResult)instance, value);
    }
}

/// <summary>A scalar read boxed, as a constructor argument or an invoked setter's value takes it.</summary>
[Experimental("DRDATA001")]
internal sealed class BoxedScalarShaper(ScalarProjection plan, Type target, string member) : QueryShaper<object?>
{
    private readonly int ordinal = plan.Ordinal;
    private readonly bool refusesNull = !Shaping.AcceptsNull(target);
    private readonly Type? enumType = Shaping.EnumOf(target);
    private readonly EnumNames? names =
        plan.Kind == ScalarKind.String && Shaping.EnumOf(target) is { } named ? EnumNames.For(named) : null;

    /// <inheritdoc />
    public override object? Shape(RowReader reader, ShapingContext context)
    {
        if (reader.IsNull(ordinal))
            return refusesNull ? throw Shaping.NullInto(member, plan.Source) : null;
        if (enumType is null)
            return Read(reader, ordinal, plan.Kind);
        long wide;
        if (names is null)
            wide = EnumWidth<long>.ReadWide(reader, ordinal, plan.Kind);
        else if (!names.TryGetValue(reader.GetString(ordinal), out wide))
            throw Shaping.UnknownName(member, plan.Source, enumType);
        if (!Shaping.Fits(enumType, wide))
            throw Shaping.OutOfRange(member, plan.Source, enumType);
        return Enum.ToObject(enumType, wide);
    }

    private static object Read(RowReader reader, int ordinal, ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => reader.GetBoolean(ordinal),
            ScalarKind.Int16 => reader.GetInt16(ordinal),
            ScalarKind.Int32 => reader.GetInt32(ordinal),
            ScalarKind.Int64 => reader.GetInt64(ordinal),
            ScalarKind.Single => reader.GetSingle(ordinal),
            ScalarKind.Double => reader.GetDouble(ordinal),
            ScalarKind.Decimal => reader.GetDecimal(ordinal),
            ScalarKind.String => reader.GetString(ordinal),
            ScalarKind.Bytes => reader.GetBytes(ordinal),
            ScalarKind.Guid => reader.GetGuid(ordinal),
            ScalarKind.DateOnly => reader.GetDateOnly(ordinal),
            ScalarKind.TimeOnly => reader.GetTimeOnly(ordinal),
            ScalarKind.DateTime => reader.GetDateTime(ordinal),
            ScalarKind.DateTimeOffset => reader.GetDateTimeOffset(ordinal),
            ScalarKind.TimeSpan => reader.GetTimeSpan(ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a scalar kind a query reads."),
        };
}

/// <summary>Reads an enum, or a nullable enum, stored as its member name into <typeparamref name="TResult"/>.</summary>
[Experimental("DRDATA001")]
internal static class TextEnumRead<TResult>
{
    private static readonly Type EnumType = Shaping.EnumOf(typeof(TResult))!;
    private static readonly EnumNames Names = EnumNames.For(EnumType);
    private static readonly Func<long, TResult?> FromValue = Choose();

    /// <summary>The column's value; null for a NULL, which a caller with a non-nullable target has refused already.</summary>
    public static TResult Read(RowReader reader, int ordinal, string member, string source)
    {
        if (reader.IsNull(ordinal))
            return default!;
        if (!Names.TryGetValue(reader.GetString(ordinal), out long value))
            throw Shaping.UnknownName(member, source, EnumType);
        if (!Shaping.Fits(EnumType, value))
            throw Shaping.OutOfRange(member, source, EnumType);
        return FromValue(value)!;
    }

    private static Func<long, TResult?> Choose() =>
        Type.GetTypeCode(Enum.GetUnderlyingType(EnumType)) switch
        {
            TypeCode.Byte => From<byte>(),
            TypeCode.SByte => From<sbyte>(),
            TypeCode.Int16 => From<short>(),
            TypeCode.UInt16 => From<ushort>(),
            TypeCode.Int32 => From<int>(),
            TypeCode.UInt32 => From<uint>(),
            TypeCode.UInt64 => From<ulong>(),
            _ => From<long>(),
        };

    // An enum has its underlying type's layout, and a nullable enum the nullable underlying type's.
    private static Func<long, TResult?> From<TUnderlying>()
        where TUnderlying : struct, IBinaryInteger<TUnderlying> =>
        Nullable.GetUnderlyingType(typeof(TResult)) is null
            ? static value =>
            {
                TUnderlying narrow = TUnderlying.CreateTruncating(value);
                return Unsafe.As<TUnderlying, TResult>(ref narrow);
            }
            : static value =>
            {
                TUnderlying? narrow = TUnderlying.CreateTruncating(value);
                return Unsafe.As<TUnderlying?, TResult>(ref narrow);
            };
}

/// <summary>What the projection shapers share: their parts, the members their messages name and the messages.</summary>
[Experimental("DRDATA001")]
internal static class Shaping
{
    /// <summary>The shaper of a constructor argument or an invoked setter's value of type <paramref name="target"/>.</summary>
    public static QueryShaper<object?> Part(ProjectionPlan plan, Type target, string member) =>
        plan switch
        {
            ScalarProjection scalar => new BoxedScalarShaper(scalar, target, member),
            NewProjection creation => new NewShaper<object?>(creation, typedSetters: false),
            _ => ShaperFactory.Create<object?>(plan),
        };

    /// <summary><c>Dto(discount)</c>, or the parameter's name alone for an anonymous type.</summary>
    public static string ParameterMember(Type type, ParameterInfo parameter) =>
        IsAnonymous(type) ? parameter.Name ?? "?" : $"{type.Name}({parameter.Name})";

    /// <summary><c>Dto.Discount</c>, or the property's name alone for an anonymous type.</summary>
    public static string PropertyMember(Type type, PropertyInfo property) =>
        IsAnonymous(type) ? property.Name : $"{type.Name}.{property.Name}";

    public static bool AcceptsNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

    public static Type? EnumOf(Type type)
    {
        Type plain = Nullable.GetUnderlyingType(type) ?? type;
        return plain.IsEnum ? plain : null;
    }

    /// <summary>Whether <paramref name="value"/> lies in the range of <paramref name="enumType"/>'s underlying type.</summary>
    public static bool Fits(Type enumType, long value) =>
        Type.GetTypeCode(Enum.GetUnderlyingType(enumType)) switch
        {
            TypeCode.Byte => value is >= byte.MinValue and <= byte.MaxValue,
            TypeCode.SByte => value is >= sbyte.MinValue and <= sbyte.MaxValue,
            TypeCode.Int16 => value is >= short.MinValue and <= short.MaxValue,
            TypeCode.UInt16 => value is >= ushort.MinValue and <= ushort.MaxValue,
            TypeCode.Int32 => value is >= int.MinValue and <= int.MaxValue,
            TypeCode.UInt32 => value is >= uint.MinValue and <= uint.MaxValue,
            TypeCode.UInt64 => value >= 0,
            _ => true,
        };

    // N1 (plan C7): names the member and its printed source, never a value.
    public static InvalidOperationException NullInto(string member, string source) =>
        new($"{member} from {source}: the column holds NULL and the target cannot.");

    public static InvalidOperationException UnknownName(string member, string source, Type enumType) =>
        new($"{member} from {source}: the column holds a name that is not a member of {enumType.Name}.");

    public static InvalidOperationException OutOfRange(string member, string source, Type enumType) =>
        new($"{member} from {source}: the column holds a value outside the range of {enumType.Name}'s underlying type.");

    private static bool IsAnonymous(Type type) => type.Name.StartsWith("<>", StringComparison.Ordinal);
}
