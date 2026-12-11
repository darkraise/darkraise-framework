using System.Collections;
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
/// When an argument or a bound value is a collection (spec §3.9), the result spans the consecutive rows that repeat its
/// identity: <see cref="Begin"/> reads the other values and starts each collection, <see cref="Continue"/> adds the
/// row's elements, and <see cref="Complete"/> completes the collections and invokes the constructor and the setters.
/// </summary>
/// <typeparam name="TResult">The result type the shaper returns.</typeparam>
[Experimental("DRDATA001")]
internal sealed class NewShaper<TResult> : QueryShaper<TResult>, IGroupingShaper<TResult>
{
    private readonly ConstructorInvoker constructor;
    private readonly QueryShaper<object?>[] arguments;
    private readonly PropertyBinding[] bindings;

    // Set when a member is a collection, with the parts read across the result's rows; the arrays above are then empty.
    private readonly IdentityReader? identity;
    private readonly RunPart[] runArguments = [];
    private readonly (MethodInvoker Setter, RunPart Value)[] runBindings = [];

    /// <summary>The shaper of <paramref name="plan"/>; <paramref name="typedSetters"/> when the result type is the plan's own reference type.</summary>
    /// <exception cref="ArgumentException">A member is a collection and the plan has no <see cref="NewProjection.Identity"/>.</exception>
    public NewShaper(NewProjection plan, bool typedSetters)
    {
        constructor = ConstructorInvoker.Create(plan.Constructor);
        ParameterInfo[] parameters = plan.Constructor.GetParameters();
        if (
            plan.Arguments.Any(argument => argument is CollectionProjection)
            || plan.Bindings.Any(binding => binding.Value is CollectionProjection)
        )
        {
            identity = new IdentityReader(
                plan.Identity
                    ?? throw new ArgumentException("A result that holds a collection needs its identity columns.", nameof(plan))
            );
            arguments = [];
            bindings = [];
            runArguments = new RunPart[plan.Arguments.Count];
            for (int i = 0; i < runArguments.Length; i++)
            {
                string member = Shaping.ParameterMember(plan.ResultType, parameters[i]);
                runArguments[i] = RunPart.Of(plan.Arguments[i], parameters[i].ParameterType, member);
            }
            runBindings = new (MethodInvoker, RunPart)[plan.Bindings.Count];
            for (int i = 0; i < runBindings.Length; i++)
            {
                (PropertyInfo property, ProjectionPlan value) = plan.Bindings[i];
                MethodInfo setter =
                    property.SetMethod
                    ?? throw new InvalidOperationException($"{property.DeclaringType?.Name}.{property.Name} has no setter.");
                string member = Shaping.PropertyMember(plan.ResultType, property);
                runBindings[i] = (MethodInvoker.Create(setter), RunPart.Of(value, property.PropertyType, member));
            }
            return;
        }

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
    public bool Groups => identity is not null;

    /// <inheritdoc />
    public override TResult Shape(RowReader reader, ShapingContext context)
    {
        if (identity is not null)
            return Complete(Begin(reader, context, out _));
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

    /// <inheritdoc />
    public object Begin(RowReader reader, ShapingContext context, out TResult result)
    {
        Run run = new(identity!.Read(reader, absentOnNull: false), runArguments.Length, runBindings.Length);
        for (int i = 0; i < runArguments.Length; i++)
            run.Arguments[i] = runArguments[i].Begin(reader, context);
        for (int i = 0; i < runBindings.Length; i++)
            run.Bound[i] = runBindings[i].Value.Begin(reader, context);
        result = default!;
        return run;
    }

    /// <inheritdoc />
    public bool Continue(RowReader reader, ShapingContext context, object state)
    {
        var run = (Run)state;
        if (!IdentityReader.Comparer.Equals(run.Identity, identity!.Read(reader, absentOnNull: false)))
            return false;
        for (int i = 0; i < runArguments.Length; i++)
            runArguments[i].Continue(reader, context, run.Arguments[i]);
        for (int i = 0; i < runBindings.Length; i++)
            runBindings[i].Value.Continue(reader, context, run.Bound[i]);
        return true;
    }

    /// <inheritdoc />
    public TResult Complete(object state)
    {
        var run = (Run)state;
        object?[] values = run.Arguments;
        for (int i = 0; i < values.Length; i++)
            values[i] = runArguments[i].Complete(values[i]);
        object instance = constructor.Invoke(values.AsSpan())!;
        for (int i = 0; i < runBindings.Length; i++)
            runBindings[i].Setter.Invoke(instance, runBindings[i].Value.Complete(run.Bound[i]));
        return (TResult)instance;
    }

    // One result's identity, and what each argument and bound value holds until the result completes.
    private sealed class Run(object? identity, int arguments, int bound)
    {
        public object? Identity { get; } = identity;

        public object?[] Arguments { get; } = new object?[arguments];

        public object?[] Bound { get; } = new object?[bound];
    }
}

/// <summary>
/// One member of a result that spans rows: a value read from the result's first row, or a collection that each row adds
/// its element to.
/// </summary>
[Experimental("DRDATA001")]
internal abstract class RunPart
{
    /// <summary>The part of <paramref name="plan"/>, a member of type <paramref name="target"/> named <paramref name="member"/>.</summary>
    public static RunPart Of(ProjectionPlan plan, Type target, string member) =>
        plan is CollectionProjection collection
            ? new CollectionMember(collection, member)
            : new ValuePart(Shaping.Part(plan, target, member));

    /// <summary>Reads the part from the result's first row.</summary>
    /// <returns>The value, or what the following rows add to.</returns>
    public abstract object? Begin(RowReader reader, ShapingContext context);

    /// <summary>Adds the reader's row to what <see cref="Begin"/> returned.</summary>
    public virtual void Continue(RowReader reader, ShapingContext context, object? started) { }

    /// <summary>The member's value, from what <see cref="Begin"/> returned.</summary>
    public virtual object? Complete(object? started) => started;

    private sealed class ValuePart(QueryShaper<object?> value) : RunPart
    {
        public override object? Begin(RowReader reader, ShapingContext context) => value.Shape(reader, context);
    }
}

/// <summary>
/// A collection of a result (spec §3.9): a row adds its element when the element's identity columns are not NULL and
/// differ from every identity the collection holds, so each element is held once, in first-occurrence order. Entities
/// are shaped as any entity of a result; no navigation is marked loaded.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class CollectionMember : RunPart
{
    private readonly CollectionBuilder builder;
    private readonly IdentityReader identity;
    private readonly IEntityRowShaper? entity;
    private readonly QueryShaper<object?>? scalar;

    /// <summary>The collection of <paramref name="plan"/>, a member named <paramref name="member"/>.</summary>
    /// <exception cref="ArgumentException">The element is neither an entity nor a scalar.</exception>
    public CollectionMember(CollectionProjection plan, string member)
    {
        identity = new IdentityReader(plan.Identity);
        switch (plan.Element)
        {
            case EntityProjection element:
                builder = CollectionBuilders.ForEntity(element.Type, plan.Kind, plan.Navigation);
                entity = ShaperFactory.RowShaper(element);
                break;
            case ScalarProjection element:
                builder = CollectionBuilders.ForScalar(element.Kind, element.ResultType, plan.Kind);
                scalar = new BoxedScalarShaper(element, element.ResultType, member);
                break;
            default:
                throw new ArgumentException("A collection holds entities or scalars.", nameof(plan));
        }
    }

    /// <inheritdoc />
    public override object? Begin(RowReader reader, ShapingContext context)
    {
        Buffer buffer = new(builder.Create());
        Continue(reader, context, buffer);
        return buffer;
    }

    /// <inheritdoc />
    public override void Continue(RowReader reader, ShapingContext context, object? started)
    {
        var buffer = (Buffer)started!;
        if (identity.Read(reader, absentOnNull: true) is not { } key || !buffer.Seen.Add(key))
            return;
        builder.Add(buffer.Items, entity is null ? scalar!.Shape(reader, context) : entity.ShapeEntity(reader, context));
    }

    /// <inheritdoc />
    public override object? Complete(object? started) => builder.Complete(((Buffer)started!).Items);

    // The elements added so far and the identities they were added under.
    private sealed class Buffer(object items)
    {
        public object Items { get; } = items;

        public HashSet<object> Seen { get; } = new(IdentityReader.Comparer!);
    }
}

/// <summary>A query whose whole result is one collection per run of rows that repeat <see cref="CollectionProjection.Result"/>.</summary>
/// <typeparam name="T">The result type the collection is assignable to.</typeparam>
[Experimental("DRDATA001")]
internal sealed class CollectionShaper<T> : QueryShaper<T>, IGroupingShaper<T>
{
    private readonly CollectionMember collection;
    private readonly IdentityReader result;

    /// <summary>The shaper of <paramref name="plan"/>.</summary>
    /// <exception cref="ArgumentException">The plan has no <see cref="CollectionProjection.Result"/>.</exception>
    public CollectionShaper(CollectionProjection plan)
    {
        result = new IdentityReader(
            plan.Result ?? throw new ArgumentException("A collection that is the whole result needs its identity.", nameof(plan))
        );
        collection = new CollectionMember(plan, "the result");
    }

    /// <inheritdoc />
    public bool Groups => true;

    /// <inheritdoc />
    public override T Shape(RowReader reader, ShapingContext context) => Complete(Begin(reader, context, out _));

    /// <inheritdoc />
    public object Begin(RowReader reader, ShapingContext context, out T result)
    {
        result = default!;
        return new Run(this.result.Read(reader, absentOnNull: false), collection.Begin(reader, context));
    }

    /// <inheritdoc />
    public bool Continue(RowReader reader, ShapingContext context, object state)
    {
        var run = (Run)state;
        if (!IdentityReader.Comparer.Equals(run.Identity, result.Read(reader, absentOnNull: false)))
            return false;
        collection.Continue(reader, context, run.Buffer);
        return true;
    }

    /// <inheritdoc />
    public T Complete(object state) => (T)collection.Complete(((Run)state).Buffer)!;

    private sealed record Run(object? Identity, object? Buffer);
}

/// <summary>Reads the columns of a <see cref="RowIdentity"/>: one boxed value, or an array of them, compared structurally.</summary>
[Experimental("DRDATA001")]
internal sealed class IdentityReader
{
    private readonly int[] ordinals;
    private readonly ScalarKind[] kinds;

    /// <summary>A reader of <paramref name="identity"/>'s columns.</summary>
    public IdentityReader(RowIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ordinals = identity.Ordinals;
        kinds = identity.Kinds;
    }

    /// <summary>Compares identities by value, an array's elements one by one, NULL equal to NULL.</summary>
    public static IEqualityComparer<object?> Comparer { get; } = new Structural();

    /// <summary>The row's identity.</summary>
    /// <param name="reader">The reader, on the row.</param>
    /// <param name="absentOnNull">Whether a NULL column means the row holds none: the result is then null.</param>
    public object? Read(RowReader reader, bool absentOnNull)
    {
        if (ordinals.Length == 1)
            return reader.IsNull(ordinals[0]) ? null : Shaping.Read(reader, ordinals[0], kinds[0]);
        object?[] parts = new object?[ordinals.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!reader.IsNull(ordinals[i]))
                parts[i] = Shaping.Read(reader, ordinals[i], kinds[i]);
            else if (absentOnNull)
                return null;
        }
        return parts;
    }

    private sealed class Structural : IEqualityComparer<object?>
    {
        public new bool Equals(object? x, object? y) => StructuralComparisons.StructuralEqualityComparer.Equals(x, y);

        public int GetHashCode(object? obj) =>
            obj is null ? 0 : StructuralComparisons.StructuralEqualityComparer.GetHashCode(obj);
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
    private readonly bool unsigned = (Nullable.GetUnderlyingType(target) ?? target) == typeof(uint);
    private readonly EnumNames? names =
        plan.Kind == ScalarKind.String && Shaping.EnumOf(target) is { } named ? EnumNames.For(named) : null;

    /// <inheritdoc />
    public override object? Shape(RowReader reader, ShapingContext context)
    {
        if (reader.IsNull(ordinal))
            return refusesNull ? throw Shaping.NullInto(member, plan.Source) : null;
        if (unsigned)
            return reader.GetInt64(ordinal) is var value and >= 0 and <= uint.MaxValue
                ? (uint)value
                : throw new InvalidOperationException(
                    $"{member} from {plan.Source}: the column holds a value outside the range of UInt32."
                );
        if (enumType is null)
            return Shaping.Read(reader, ordinal, plan.Kind);
        long wide;
        if (names is null)
            wide = EnumWidth<long>.ReadWide(reader, ordinal, plan.Kind);
        else if (!names.TryGetValue(reader.GetString(ordinal), out wide))
            throw Shaping.UnknownName(member, plan.Source, enumType);
        if (!Shaping.Fits(enumType, wide))
            throw Shaping.OutOfRange(member, plan.Source, enumType);
        return Enum.ToObject(enumType, wide);
    }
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

    /// <summary>The column's value, boxed, read through <paramref name="kind"/>'s getter; the column is not NULL.</summary>
    public static object Read(RowReader reader, int ordinal, ScalarKind kind) =>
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
