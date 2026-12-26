using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>One occurrence of a maximal subtree that references no lambda parameter of the query.</summary>
/// <param name="Index">The slot's index, in walk order.</param>
/// <param name="Subtree">The subtree: the live one from <see cref="ValueSlots.Find"/>, a <see cref="SlotExpression"/> in a shape.</param>
/// <param name="Type">The type of the slot's value: the array behind a span conversion, otherwise the subtree's type.</param>
[Experimental("DRDATA001")]
internal sealed record ValueSlot(int Index, Expression Subtree, Type Type);

/// <summary>Finds a query's value slots.</summary>
[Experimental("DRDATA001")]
internal static class ValueSlots
{
    /// <summary>Every slot of <paramref name="tree"/>, in walk order: two occurrences of one subtree are two slots (R2).</summary>
    /// <param name="tree">The query's tree.</param>
    /// <returns>The slots.</returns>
    public static IReadOnlyList<ValueSlot> Find(Expression tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var walker = new SlotWalker(templates: false);
        walker.Visit(tree);
        return walker.Found;
    }
}

/// <summary>
/// Walks a tree top-down, taking each maximal subtree that references no lambda parameter as a slot. A lambda, a quote,
/// a span other than an array's conversion, and anything holding a query root stay structure; their parts may be slots.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class SlotWalker(bool templates) : ExpressionVisitor
{
    // DataQueryableExtensions and EF live in the root namespace, which the Query layer does not reference (G5).
    private const string ExtensionsType = "Darkraise.Data.DataQueryableExtensions";

    private const string FunctionsType = "Darkraise.Data.EF";

    private const string SetType = "Darkraise.Data.DbSet`1";

    private readonly Dictionary<Expression, Reach> reach = [];
    private readonly ChildCollector children = new();

    public List<ValueSlot> Found { get; } = [];

    public List<SlotExpression> Templates { get; } = [];

    public bool Untracked { get; private set; }

    // The splitting AsSplitQuery or AsSingleQuery sets; the walk meets the last one written first.
    public bool? Split { get; private set; }

    public override Expression? Visit(Expression? node)
    {
        if (node is null)
            return null;
        if (IsSlot(node))
        {
            int index = Found.Count;
            Type valueType = ParameterEvaluator.SpanOperand(node)?.Type ?? node.Type;
            Found.Add(new ValueSlot(index, node, valueType));
            if (!templates)
                return node;
            var positions = new PositionWriter();
            var slot = new SlotExpression(index, node.Type, valueType, positions.Visit(node)!, positions.Count);
            Templates.Add(slot);
            return slot;
        }

        // EF.Property's constant name says which column the query reads: it is structure, part of the shape.
        if (
            node is MethodCallExpression { Method.Name: "Property", Arguments: [var entity, ConstantExpression name] } property
            && property.Method.DeclaringType?.FullName == FunctionsType
        )
        {
            Expression visited = Visit(entity)!;
            return templates ? property.Update(null, [visited, name]) : node;
        }

        if (node is RawQueryRootExpression raw)
        {
            Expression[] holes = [.. raw.Holes.Select(hole => Visit(hole)!)];
            return templates ? raw.WithHoles(holes) : node;
        }
        if (node.NodeType == ExpressionType.Extension)
            return node;
        if (
            node is MethodCallExpression { Method.Name: "AsNoTracking" } call
            && call.Method.DeclaringType?.FullName == ExtensionsType
        )
        {
            Untracked = true;
        }
        if (
            node is MethodCallExpression { Method.Name: "AsSplitQuery" or "AsSingleQuery" } splitting
            && splitting.Method.DeclaringType?.FullName == ExtensionsType
        )
        {
            Split ??= splitting.Method.Name == "AsSplitQuery";
        }
        return base.Visit(node);
    }

    // An initializer's constructor call is structure: ExpressionVisitor takes it back only as a NewExpression, and a
    // slot would share one instance between rows. Its arguments may be slots.
    protected override Expression VisitMemberInit(MemberInitExpression node) =>
        node.Update((NewExpression)VisitNew(node.NewExpression), Visit(node.Bindings, VisitMemberBinding));

    protected override Expression VisitListInit(ListInitExpression node) =>
        node.Update((NewExpression)VisitNew(node.NewExpression), Visit(node.Initializers, VisitElementInit));

    private bool IsSlot(Expression node)
    {
        if (
            node is LambdaExpression or ParameterExpression
            || node.NodeType is ExpressionType.Quote or ExpressionType.Extension
            || node.Type == typeof(void)
        )
        {
            return false;
        }
        if (node.Type.IsByRefLike && ParameterEvaluator.SpanOperand(node) is null)
            return false;
        return Of(node).IsValue;
    }

    private Reach Of(Expression node)
    {
        if (reach.TryGetValue(node, out Reach? known))
            return known;
        Reach result = node switch
        {
            ParameterExpression parameter => new Reach(false, new HashSet<ParameterExpression> { parameter }),
            { NodeType: ExpressionType.Extension } => Reach.Structure,
            LambdaExpression lambda => Of(lambda.Body).Without(lambda.Parameters),
            _ => Reach.Merge(children.Of(node).Select(Of)),
        };
        // A captured set is a value, but what is composed on it is structure: the translator reads the set as a root
        // where it may (spec §3.6, R4) and refuses it elsewhere.
        if (result.IsValue && IsSet(node.Type))
            result = Reach.CapturedSet;
        // A captured query is a value together with the operators composed on it, which the splice replaces by its
        // expression (spec §3.7); a parent that reduces it (Any, Count) is structure, never evaluated, which would run it.
        else if (result.IsValue && IsQuery(node.Type))
            result = Reach.CapturedQuery;
        else if (result.IsValue && result.HoldsQuery)
            result = Reach.Structure;
        reach[node] = result;
        return result;
    }

    private static bool IsQuery(Type type) => typeof(IQueryable).IsAssignableFrom(type) && !IsSet(type);

    /// <summary>The entity type of a <c>DbSet&lt;T&gt;</c> type; null for any other type.</summary>
    /// <param name="type">A slot's static type.</param>
    /// <returns><c>T</c>, or null.</returns>
    public static Type? SetEntityType(Type type) => IsSet(type) ? type.GetGenericArguments()[0] : null;

    private static bool IsSet(Type type) => type.IsGenericType && type.GetGenericTypeDefinition().FullName == SetType;

    // What a subtree reaches: a query root (or another node that is never a value) and its free lambda parameters.
    // Captured: the subtree is a captured set, a value itself whose parents are structure. HoldsQuery: the value holds a
    // captured query, so only a parent that is itself a query stays a value.
    private sealed record Reach(bool Root, IReadOnlySet<ParameterExpression> Free, bool Captured = false, bool HoldsQuery = false)
    {
        public static readonly Reach Value = new(false, new HashSet<ParameterExpression>());

        public static readonly Reach Structure = new(true, new HashSet<ParameterExpression>());

        public static readonly Reach CapturedSet = new(false, new HashSet<ParameterExpression>(), Captured: true);

        public static readonly Reach CapturedQuery = new(false, new HashSet<ParameterExpression>(), HoldsQuery: true);

        public bool IsValue => !Root && Free.Count == 0;

        public static Reach Merge(IEnumerable<Reach> parts)
        {
            bool root = false;
            bool query = false;
            HashSet<ParameterExpression>? free = null;
            foreach (Reach part in parts)
            {
                root |= part.Root || part.Captured;
                query |= part.HoldsQuery;
                if (part.Free.Count > 0)
                    (free ??= []).UnionWith(part.Free);
            }
            return free is null
                ? (
                    root ? Structure
                    : query ? CapturedQuery
                    : Value
                )
                : new Reach(root, free, HoldsQuery: query);
        }

        public Reach Without(IReadOnlyList<ParameterExpression> bound)
        {
            if (Free.Count == 0)
                return this;
            var free = new HashSet<ParameterExpression>(Free);
            free.ExceptWith(bound);
            return new Reach(Root, free, Captured, HoldsQuery);
        }
    }

    // Lists a node's direct children in the order ExpressionVisitor visits them.
    private sealed class ChildCollector : ExpressionVisitor
    {
        private readonly List<Expression> found = [];
        private bool started;

        public List<Expression> Of(Expression node)
        {
            found.Clear();
            started = false;
            Visit(node);
            return [.. found];
        }

        public override Expression? Visit(Expression? node)
        {
            if (node is null)
                return null;
            if (started)
            {
                found.Add(node);
                return node;
            }
            started = true;
            return base.Visit(node);
        }
    }

    private sealed class PositionWriter : ExpressionVisitor
    {
        public int Count { get; private set; }

        protected override Expression VisitConstant(ConstantExpression node) => new ValuePosition(Count++, node.Type);
    }
}

/// <summary>
/// Builds the delegate that evaluates one slot from its constants (G2: the only type that compiles an expression). The
/// delegate holds no constant, so a cached shape keeps no captured value alive.
/// </summary>
[Experimental("DRDATA001")]
internal static class ParameterEvaluator
{
    /// <summary>
    /// The evaluator of <paramref name="slot"/>: a bare constant's value as it is, a closure field read by
    /// <see cref="FieldInfo.GetValue"/>, anything else
    /// compiled once over its constants array (the expression interpreter under NativeAOT). A span conversion of an
    /// array is evaluated through the array.
    /// </summary>
    /// <param name="slot">A slot found in a live tree.</param>
    /// <returns>The evaluator, taking the slot's constants in walk order (<see cref="Collect"/>).</returns>
    public static Func<object?[], object?> Build(ValueSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        Expression target = SpanOperand(slot.Subtree) ?? slot.Subtree;
        if (target is MemberExpression { Expression: ConstantExpression, Member: FieldInfo field })
            return values => field.GetValue(values[0]);
        if (target is ConstantExpression)
            return values => values[0];

        ParameterExpression values = Expression.Parameter(typeof(object?[]), "values");
        Expression body = NullWhenQueryIsNull(new ArrayReader(values).Visit(target)!);
        return Expression.Lambda<Func<object?[], object?>>(Expression.Convert(body, typeof(object)), values).Compile();
    }

    // Operators composed on a captured query inside a lambda (recent.Where(…)) are one slot with it: a null query makes
    // the slot's value null, which the splicer refuses, instead of the ArgumentNullException of its first operator.
    private static Expression NullWhenQueryIsNull(Expression body)
    {
        Expression query = body;
        while (
            query is MethodCallExpression { Object: null, Arguments: [{ } source, ..] }
            && typeof(IQueryable).IsAssignableFrom(source.Type)
        )
        {
            query = source;
        }
        if (ReferenceEquals(query, body) || !typeof(IQueryable).IsAssignableFrom(body.Type))
            return body;
        ParameterExpression held = Expression.Variable(query.Type, "query");
        return Expression.Block(
            body.Type,
            [held],
            Expression.Assign(held, query),
            Expression.Condition(
                Expression.ReferenceEqual(held, Expression.Constant(null, query.Type)),
                Expression.Constant(null, body.Type),
                new Replacer(query, held).Visit(body)!,
                body.Type
            )
        );
    }

    private sealed class Replacer(Expression from, Expression to) : ExpressionVisitor
    {
        public override Expression? Visit(Expression? node) => ReferenceEquals(node, from) ? to : base.Visit(node);
    }

    /// <summary>The constants of a live slot's subtree, in walk order: the argument its evaluator takes.</summary>
    /// <param name="subtree">The slot's subtree.</param>
    /// <returns>The constants' values.</returns>
    public static object?[] Collect(Expression subtree)
    {
        ArgumentNullException.ThrowIfNull(subtree);
        var collector = new ConstantCollector();
        collector.Visit(subtree);
        return [.. collector.Values];
    }

    /// <summary>The array operand of a <c>ReadOnlySpan&lt;T&gt;</c> or <c>Span&lt;T&gt;</c> conversion from an array.</summary>
    /// <param name="node">A node.</param>
    /// <returns>The array operand, or null when the node is not such a conversion.</returns>
    public static Expression? SpanOperand(Expression node)
    {
        if (
            node
                is not MethodCallExpression
                {
                    Object: null,
                    Method.Name: "op_Implicit",
                    Arguments: [{ Type.IsArray: true } operand]
                } call
            || !call.Type.IsByRefLike
            || call.Method.DeclaringType is not { IsGenericType: true } owner
        )
        {
            return null;
        }
        Type definition = owner.GetGenericTypeDefinition();
        return definition == typeof(ReadOnlySpan<>) || definition == typeof(Span<>) ? operand : null;
    }

    private sealed class ArrayReader(ParameterExpression values) : ExpressionVisitor
    {
        private int position;

        protected override Expression VisitConstant(ConstantExpression node) =>
            Expression.Convert(Expression.ArrayIndex(values, Expression.Constant(position++)), node.Type);
    }

    private sealed class ConstantCollector : ExpressionVisitor
    {
        public List<object?> Values { get; } = [];

        protected override Expression VisitConstant(ConstantExpression node)
        {
            Values.Add(node.Value);
            return node;
        }
    }
}

/// <summary>A transform a parameter plan applies to its slot's value; its integer is <see cref="ParameterKey.Variant"/>.</summary>
[Experimental("DRDATA001")]
internal enum ValueTransform
{
    None,
    LikeStartsWith,
    LikeEndsWith,
    ClampCount,
    EnumNumber,
    EnumName,
}

/// <summary>How one placeholder's value is taken from the slot values, checked and written.</summary>
/// <param name="Key">The slot and variant the placeholder stands for.</param>
/// <param name="Transform">The transform applied to the value.</param>
/// <param name="Kind">The kind written; a collection's element kind.</param>
/// <param name="StoreType">The store type the parameter is compared with.</param>
/// <param name="Source">What a message names: the column (<c>Patron.Tier</c>) or the printed expression.</param>
[Experimental("DRDATA001")]
internal sealed record ParameterPlan(ParameterKey Key, ValueTransform Transform, ScalarKind Kind, string StoreType, string Source)
{
    private static readonly ConcurrentDictionary<Type, EnumNames> Names = new();

    /// <summary>
    /// Whether the value is a collection written as one array, its null elements removed unless
    /// <see cref="KeepsNullElements"/>.
    /// </summary>
    public bool IsCollection { get; init; }

    /// <summary>
    /// Whether the plan writes a hole of a raw SQL text: a null value is an untyped NULL, and any value must be a scalar,
    /// an enum or an array of them.
    /// </summary>
    public bool IsRawHole { get; init; }

    /// <summary>Whether a collection's null elements are written as NULL elements instead of removed.</summary>
    public bool KeepsNullElements { get; init; }

    /// <summary>
    /// For a collection written as one placeholder per element, how many it writes: its non-null elements, then the last
    /// one again until this many are written. Zero for a collection written as one array.
    /// </summary>
    public int PaddedLength { get; init; }

    /// <summary>
    /// For a collection written as one packed parameter, the dialect that packs it (<see cref="SqlDialect.PackList"/>);
    /// null for any other.
    /// </summary>
    public SqlDialect? PackedBy { get; init; }

    /// <summary>The <see cref="PackedList.Groups"/> the text of a packed collection was written for.</summary>
    public int PackedGroups { get; init; }

    /// <summary>The <see cref="DateTimeKind"/> the compared column takes; null when the value is compared with no column.</summary>
    public DateTimeKind? ColumnKind { get; init; }

    /// <summary>
    /// The entity type whose key part the plan reads from the slot's entity value, through the property's getter when the
    /// parameters are written (<see cref="ParameterKey.Part"/>); null for any other plan.
    /// </summary>
    public RuntimeEntityType? Entity { get; init; }

    /// <summary>The index, among <see cref="Entity"/>'s properties, of the key property the plan reads.</summary>
    public int Property { get; init; }

    /// <summary>The value of a <see cref="ParameterKey.ModuleSlot"/> parameter.</summary>
    public object? ModuleValue { get; init; }

    /// <summary>
    /// The enum whose member names <see cref="ValueTransform.EnumName"/> writes; null to take the value's own type. C#
    /// compares an enum through its underlying integer, so a compared value usually arrives as that integer.
    /// </summary>
    public Type? EnumType { get; init; }

    /// <summary>The wildcards a <c>LIKE</c> pattern made of the value escapes (<see cref="SqlDialect.LikeWildcards"/>).</summary>
    public string LikeWildcards { get; init; } = "%_";

    /// <summary>
    /// The plan of a raw SQL hole whose values have type <paramref name="holeType"/> (<see cref="object"/> for a null):
    /// a scalar or an enum (as its number) typed by its own kind, or a one-dimensional array of them written whole, null
    /// elements included. Its store type is empty: the text decides the type.
    /// </summary>
    /// <param name="slot">The hole's slot.</param>
    /// <param name="holeType">The type of the hole's value.</param>
    /// <param name="source">What a message names: <c>Hole 0 of the SQL text</c>.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="NotSupportedException"><paramref name="holeType"/> is none of these.</exception>
    public static ParameterPlan ForRawHole(int slot, Type holeType, string source)
    {
        ArgumentNullException.ThrowIfNull(holeType);
        ArgumentNullException.ThrowIfNull(source);
        var key = new ParameterKey(slot, (int)ValueTransform.None);
        if (holeType == typeof(object))
            return new ParameterPlan(key, ValueTransform.None, default, "", source) { IsRawHole = true };
        if (ScalarTypes.TryClassify(holeType, out ScalarType scalar))
            return RawPlan(key, scalar, source, collection: false);
        if (
            holeType.IsArray
            && holeType.GetArrayRank() == 1
            && holeType.GetElementType() is { } element
            && ScalarTypes.TryClassify(element, out ScalarType elementScalar)
        )
        {
            return RawPlan(key, elementScalar, source, collection: true);
        }
        throw UnsupportedHole(source, holeType);
    }

    private static ParameterPlan RawPlan(ParameterKey key, ScalarType scalar, string source, bool collection)
    {
        ValueTransform transform = scalar.EnumType is null ? ValueTransform.None : ValueTransform.EnumNumber;
        return new ParameterPlan(key with { Variant = (int)transform }, transform, scalar.Kind, "", source)
        {
            IsRawHole = true,
            IsCollection = collection,
            KeepsNullElements = collection,
            EnumType = scalar.EnumType,
        };
    }

    /// <summary>Refuses a raw hole holding an array where <paramref name="dialect"/> has no array parameter, before any I/O.</summary>
    /// <param name="plan">The hole's plan, from <see cref="ForRawHole"/>.</param>
    /// <param name="dialect">The provider's dialect.</param>
    /// <exception cref="NotSupportedException">The hole holds an array and the dialect cannot send one.</exception>
    public static void CheckRawHole(ParameterPlan plan, SqlDialect dialect)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(dialect);
        if (plan.IsCollection && !dialect.SupportsArrayParameters)
        {
            throw new NotSupportedException(
                $"{plan.Source} is an array, which {dialect.ProductName} cannot send as one parameter: write IN (?, ?, …) "
                    + "with one hole per element, or compose the query with Contains, which sends a padded IN list."
            );
        }
    }

    private static NotSupportedException UnsupportedHole(string source, Type type) =>
        new(
            $"{source} is a {QueryPrinter.TypeName(type)}, which is not a supported parameter type; pass a scalar, an enum or an array of them (a List<T> as .ToArray())."
        );

    /// <summary>Refuses a value the plan cannot write, before any I/O.</summary>
    /// <param name="slotValues">The query's slot values.</param>
    /// <param name="sensitive">
    /// Whether the message may quote the value: the executing context's sensitive data logging, never the plan's, since
    /// every context of the model shares the cached plan.
    /// </param>
    /// <exception cref="ArgumentException">
    /// A <see cref="DateTime"/> whose Kind the column does not take, a Local one compared with no column, or a raw hole's
    /// array mixing Kinds Utc and Unspecified.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A null collection, an enum value with no member name written as text, or an entity value of another type than
    /// <see cref="Entity"/>.
    /// </exception>
    /// <exception cref="NotSupportedException">A raw hole's value that is not a scalar, an enum or an array of them.</exception>
    public void Check(ReadOnlySpan<object?> slotValues, bool sensitive)
    {
        object? value = ValueOf(slotValues);
        if (Entity is { } entity)
        {
            // Names types only: the key is a value.
            if (value is not null && !entity.IsInstance(value))
                throw new InvalidOperationException(
                    $"{Source}: the value is a {QueryPrinter.TypeName(value.GetType())}, not a {entity.DisplayName}, so it cannot be compared with one."
                );
            return;
        }
        if (IsCollection)
        {
            bool utc = false;
            bool unspecified = false;
            foreach (object? item in AsCollection(value))
            {
                if (item is null)
                    continue;
                CheckOne(item, sensitive);
                utc |= item is DateTime { Kind: DateTimeKind.Utc };
                unspecified |= item is DateTime { Kind: DateTimeKind.Unspecified };
            }
            if (IsRawHole && utc && unspecified)
            {
                throw new ArgumentException(
                    $"{Source}: the array mixes DateTime values of Kind Utc and Unspecified, which are different store types; give every element the same Kind."
                );
            }
        }
        else if (value is not null)
        {
            if (IsRawHole && !ScalarTypes.TryClassify(value.GetType(), out _))
                throw UnsupportedHole(Source, value.GetType());
            CheckOne(value, sensitive);
        }
    }

    /// <summary>Writes the transformed value, a NULL, or a collection as one array.</summary>
    /// <param name="writer">The command's parameter writer.</param>
    /// <param name="slotValues">The query's slot values.</param>
    /// <param name="sensitive">Whether a message may quote the value, as for <see cref="Check"/>.</param>
    public void Write(ParameterWriter writer, ReadOnlySpan<object?> slotValues, bool sensitive)
    {
        ArgumentNullException.ThrowIfNull(writer);
        object? value = ValueOf(slotValues);
        if (Entity is { } entity && value is not null)
            entity.WriteProperty(value, Property, writer);
        else if (IsCollection && PackedBy is { } dialect)
        {
            PackedList packed = Pack(dialect, slotValues, sensitive);
            if (packed.Groups != PackedGroups)
                throw ChangedLength();
            writer.Add(packed.Text);
        }
        else if (IsCollection && PaddedLength > 0)
            WritePadded(writer, AsCollection(value), sensitive);
        else if (IsCollection)
            WriteArray(writer, AsCollection(value), sensitive);
        else if (value is null && IsRawHole)
            writer.AddNull();
        else if (value is null)
            writer.AddNull(Kind);
        else
            ToScalar(Apply(value, sensitive)).WriteTo(writer);
    }

    /// <summary>How many non-null elements the collection holds: the placeholders it needs when written one per element.</summary>
    /// <param name="slotValues">The query's slot values.</param>
    public int Length(ReadOnlySpan<object?> slotValues)
    {
        int length = 0;
        foreach (object? item in AsCollection(ValueOf(slotValues)))
        {
            if (item is not null)
                length++;
        }
        return length;
    }

    /// <summary>The collection's non-null elements as one list of <paramref name="dialect"/>'s.</summary>
    /// <param name="dialect">A dialect whose <see cref="SqlDialect.PackList"/> is not null.</param>
    /// <param name="slotValues">The query's slot values.</param>
    /// <param name="sensitive">Whether a message may quote a value, as for <see cref="Check"/>.</param>
    public PackedList Pack(SqlDialect dialect, ReadOnlySpan<object?> slotValues, bool sensitive)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        PackedList packed = dialect.PackList() ?? throw new InvalidOperationException("The dialect packs no list.");
        foreach (object? item in AsCollection(ValueOf(slotValues)))
        {
            if (item is not null)
                ToScalar(Apply(item, sensitive)).WriteTo(packed);
        }
        return packed;
    }

    private void WritePadded(ParameterWriter writer, IEnumerable items, bool sensitive)
    {
        ScalarValue last = default;
        int written = 0;
        foreach (object? item in items)
        {
            if (item is null)
                continue;
            if (written == PaddedLength)
                throw ChangedLength();
            last = ToScalar(Apply(item, sensitive));
            last.WriteTo(writer);
            written++;
        }
        if (written == 0)
            throw ChangedLength();
        for (; written < PaddedLength; written++)
            last.WriteTo(writer);
    }

    private InvalidOperationException ChangedLength() =>
        new($"{Source}: the collection changed while the query was being sent, so Contains cannot be translated.");

    private object? ValueOf(ReadOnlySpan<object?> slotValues) =>
        Key.Slot == ParameterKey.ModuleSlot ? ModuleValue : slotValues[Key.Slot];

    private IEnumerable AsCollection(object? value) =>
        value as IEnumerable
        ?? throw new InvalidOperationException($"{Source}: the collection is null, so Contains cannot be translated.");

    private void CheckOne(object value, bool sensitive)
    {
        if (value is DateTime dateTime)
        {
            if (ColumnKind is { } expected && dateTime.Kind != expected)
            {
                throw new ArgumentException(
                    $"{Source}: a DateTime of Kind {dateTime.Kind} cannot be compared with a column of type {StoreType}, which takes Kind {expected}."
                );
            }
            if (ColumnKind is null && dateTime.Kind == DateTimeKind.Local)
                throw new ArgumentException(
                    $"{Source}: a DateTime of Kind Local cannot be sent; convert it with ToUniversalTime() or give it Kind Unspecified."
                );
        }
        Apply(value, sensitive);
    }

    private object Apply(object value, bool sensitive) =>
        Transform switch
        {
            ValueTransform.None => value,
            ValueTransform.LikeStartsWith => Escape((string)value).Append('%').ToString(),
            ValueTransform.LikeEndsWith => Escape((string)value).Insert(0, '%').ToString(),
            ValueTransform.ClampCount => Math.Max(0L, Convert.ToInt64(value, CultureInfo.InvariantCulture)),
            ValueTransform.EnumNumber => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            ValueTransform.EnumName => NameOf(value, sensitive),
            _ => throw new UnreachableException(),
        };

    // PostgreSQL's default LIKE escape is the backslash.
    private StringBuilder Escape(string value)
    {
        var escaped = new StringBuilder(value.Length + 2);
        foreach (char c in value)
        {
            if (c == '\\' || LikeWildcards.Contains(c))
                escaped.Append('\\');
            escaped.Append(c);
        }
        return escaped;
    }

    private string NameOf(object value, bool sensitive)
    {
        long number = Convert.ToInt64(value, CultureInfo.InvariantCulture);
        Type enumType = EnumType ?? value.GetType();
        if (Names.GetOrAdd(enumType, EnumNames.For).TryGetName(number, out string? name))
            return name;
        throw new InvalidOperationException(
            $"{Source}: the value has no member name in {enumType.Name}, so it cannot be written as text."
                + (sensitive ? $" ({number.ToString(CultureInfo.InvariantCulture)})" : "")
        );
    }

    private ScalarValue ToScalar(object value) =>
        Kind switch
        {
            ScalarKind.Boolean => ScalarValue.From(To<bool>(value)),
            ScalarKind.Int16 => ScalarValue.From(To<short>(value)),
            ScalarKind.Int32 => ScalarValue.From(To<int>(value)),
            ScalarKind.Int64 => ScalarValue.From(To<long>(value)),
            ScalarKind.Single => ScalarValue.From(To<float>(value)),
            ScalarKind.Double => ScalarValue.From(To<double>(value)),
            ScalarKind.Decimal => ScalarValue.From(To<decimal>(value)),
            ScalarKind.String => ScalarValue.From((string)value),
            ScalarKind.Bytes => ScalarValue.From((byte[])value),
            ScalarKind.Guid => ScalarValue.From((Guid)value),
            ScalarKind.DateOnly => ScalarValue.From((DateOnly)value),
            ScalarKind.TimeOnly => ScalarValue.From((TimeOnly)value),
            ScalarKind.DateTime => ScalarValue.From((DateTime)value),
            ScalarKind.DateTimeOffset => ScalarValue.From((DateTimeOffset)value),
            ScalarKind.TimeSpan => ScalarValue.From((TimeSpan)value),
            _ => throw new UnreachableException(),
        };

    // A closed switch over the element kind, so no generic method is constructed at run time.
    private void WriteArray(ParameterWriter writer, IEnumerable items, bool sensitive)
    {
        switch (Kind)
        {
            case ScalarKind.Boolean:
                Values(writer, items, sensitive, To<bool>);
                break;
            case ScalarKind.Int16:
                Values(writer, items, sensitive, To<short>);
                break;
            case ScalarKind.Int32:
                Values(writer, items, sensitive, To<int>);
                break;
            case ScalarKind.Int64:
                Values(writer, items, sensitive, To<long>);
                break;
            case ScalarKind.Single:
                Values(writer, items, sensitive, To<float>);
                break;
            case ScalarKind.Double:
                Values(writer, items, sensitive, To<double>);
                break;
            case ScalarKind.Decimal:
                Values(writer, items, sensitive, To<decimal>);
                break;
            case ScalarKind.String:
                WriteArray(writer, items, sensitive, static value => (string)value);
                break;
            case ScalarKind.Bytes:
                WriteArray(writer, items, sensitive, static value => (byte[])value);
                break;
            case ScalarKind.Guid:
                Values(writer, items, sensitive, static value => (Guid)value);
                break;
            case ScalarKind.DateOnly:
                Values(writer, items, sensitive, static value => (DateOnly)value);
                break;
            case ScalarKind.TimeOnly:
                Values(writer, items, sensitive, static value => (TimeOnly)value);
                break;
            case ScalarKind.DateTime:
                Values(writer, items, sensitive, static value => (DateTime)value);
                break;
            case ScalarKind.DateTimeOffset:
                Values(writer, items, sensitive, static value => (DateTimeOffset)value);
                break;
            case ScalarKind.TimeSpan:
                Values(writer, items, sensitive, static value => (TimeSpan)value);
                break;
            default:
                throw new UnreachableException();
        }
    }

    // A value kind keeping its null elements is written as T?, which the writer sends as NULL elements.
    private void Values<T>(ParameterWriter writer, IEnumerable items, bool sensitive, Func<object, T> convert)
        where T : struct
    {
        if (!KeepsNullElements)
        {
            WriteArray(writer, items, sensitive, convert);
            return;
        }
        List<T?> values = [];
        foreach (object? item in items)
            values.Add(item is null ? null : convert(Apply(item, sensitive)));
        writer.AddArray<T?>(CollectionsMarshal.AsSpan(values));
    }

    // Value kinds reach this only with their nulls removed, so a kept null is always a reference kind's null element.
    private void WriteArray<T>(ParameterWriter writer, IEnumerable items, bool sensitive, Func<object, T> convert)
    {
        List<T> values = [];
        foreach (object? item in items)
        {
            if (item is not null)
                values.Add(convert(Apply(item, sensitive)));
            else if (KeepsNullElements)
                values.Add(default!);
        }
        writer.AddArray<T>(CollectionsMarshal.AsSpan(values));
    }

    // A numeric value of another width, or an enum, converts as Convert does; anything else must already be a T.
    private static T To<T>(object value) =>
        value is T typed ? typed : (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture);
}

/// <summary>Which of a query's values are null: the key, within a shape, of its SQL text.</summary>
[Experimental("DRDATA001")]
internal static class NullPattern
{
    /// <summary>
    /// One bit per slot whose type can hold null (set when the value is null), and one per collection slot (set when it
    /// holds a null element); a slot of a non-nullable, non-collection type contributes no bit.
    /// </summary>
    /// <param name="slots">The query's slots.</param>
    /// <param name="slotValues">Their values, in slot order.</param>
    /// <returns>The bits, 64 to an element.</returns>
    public static ulong[] Of(IReadOnlyList<ValueSlot> slots, ReadOnlySpan<object?> slotValues)
    {
        ArgumentNullException.ThrowIfNull(slots);
        int count = 0;
        foreach (ValueSlot slot in slots)
            count += (CanBeNull(slot.Type) ? 1 : 0) + (IsCollection(slot.Type) ? 1 : 0);

        ulong[] pattern = new ulong[(count + 63) >> 6];
        int bit = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            object? value = slotValues[i];
            if (CanBeNull(slots[i].Type))
            {
                if (value is null)
                    pattern[bit >> 6] |= 1UL << (bit & 63);
                bit++;
            }
            if (IsCollection(slots[i].Type))
            {
                if (value is IEnumerable items && HoldsNull(items))
                    pattern[bit >> 6] |= 1UL << (bit & 63);
                bit++;
            }
        }
        return pattern;
    }

    /// <summary>Which slots hold null, read back from a pattern <see cref="Of"/> made.</summary>
    /// <param name="slots">The query's slots.</param>
    /// <param name="pattern">Their null pattern.</param>
    /// <returns>One entry per slot: true when its value is null.</returns>
    public static bool[] NullSlots(IReadOnlyList<ValueSlot> slots, ulong[] pattern)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(pattern);
        bool[] nulls = new bool[slots.Count];
        int bit = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            if (CanBeNull(slots[i].Type))
            {
                nulls[i] = (pattern[bit >> 6] & (1UL << (bit & 63))) != 0;
                bit++;
            }
            if (IsCollection(slots[i].Type))
                bit++;
        }
        return nulls;
    }

    /// <summary>Which collection slots hold a null element, read back from a pattern <see cref="Of"/> made.</summary>
    /// <param name="slots">The query's slots.</param>
    /// <param name="pattern">Their null pattern.</param>
    /// <returns>One entry per slot: true for a collection holding a null element.</returns>
    public static bool[] NullElements(IReadOnlyList<ValueSlot> slots, ulong[] pattern)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(pattern);
        bool[] nulls = new bool[slots.Count];
        int bit = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            if (CanBeNull(slots[i].Type))
                bit++;
            if (IsCollection(slots[i].Type))
            {
                nulls[i] = (pattern[bit >> 6] & (1UL << (bit & 63))) != 0;
                bit++;
            }
        }
        return nulls;
    }

    /// <summary>
    /// Whether a slot of <paramref name="type"/> is a collection: enumerable, and neither a string, a byte array nor a
    /// query, which the translator refuses as a subquery and enumerating would execute.
    /// </summary>
    /// <param name="type">The slot's value type.</param>
    /// <returns>True for a collection.</returns>
    public static bool IsCollection(Type type) =>
        type != typeof(string)
        && type != typeof(byte[])
        && typeof(IEnumerable).IsAssignableFrom(type)
        && !typeof(IQueryable).IsAssignableFrom(type);

    private static bool CanBeNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

    private static bool HoldsNull(IEnumerable items)
    {
        foreach (object? item in items)
        {
            if (item is null)
                return true;
        }
        return false;
    }
}
