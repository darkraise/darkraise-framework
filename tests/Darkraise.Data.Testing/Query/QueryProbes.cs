#if DATA_DRIVER_POSTGRES
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Model;

namespace Darkraise.Data.Testing.Query;

/// <summary>
/// Server-less probes of what queries rely on under NativeAOT: the trees C# writes for <c>Contains</c> over a captured
/// collection, and enum reads and entity materializers reached without naming the entity type.
/// </summary>
public static class QueryProbes
{
    public static Task Contains_trees_evaluate(DatabaseServer server, CancellationToken cancellation)
    {
        int[] ints = [1, 2];
        List<int> list = [1, 2];
        HashSet<int> set = [1, 2];
        Status[] statuses = [Status.Gold];
        Status?[] ranks = [Status.Gold, null];
        int?[] nullableInts = [1, null];
        string[] names = ["Ada"];

        List<string> mismatches = [];
        Probe(
            mismatches,
            p => ints.Contains(p.Id),
            ints,
            "MemoryExtensions.Contains(ReadOnlySpan<Int32>.op_Implicit(Int32[]), Int32)"
        );
        Probe(mismatches, p => list.Contains(p.Id), list, "List<Int32>.Contains(Int32) on List<Int32>");
        Probe(mismatches, p => set.Contains(p.Id), set, "HashSet<Int32>.Contains(Int32) on HashSet<Int32>");
        Probe(
            mismatches,
            p => statuses.Contains(p.Level),
            statuses,
            "MemoryExtensions.Contains(ReadOnlySpan<Status>.op_Implicit(Status[]), Status, Constant null)"
        );
        Probe(
            mismatches,
            p => ranks.Contains(p.Rank),
            ranks,
            "MemoryExtensions.Contains(ReadOnlySpan<Status?>.op_Implicit(Status?[]), Status?, Constant null)"
        );
        Probe(
            mismatches,
            p => nullableInts.Contains(p.Id),
            nullableInts,
            "MemoryExtensions.Contains(ReadOnlySpan<Int32?>.op_Implicit(Int32?[]), Convert(Int32 to Int32?), Constant null)"
        );
        Probe(
            mismatches,
            p => names.Contains(p.Name),
            names,
            "MemoryExtensions.Contains(ReadOnlySpan<String>.op_Implicit(String[]), String)"
        );
        Check.True(mismatches.Count == 0, string.Join("; ", mismatches));
        BulkSetters();
        return Task.CompletedTask;
    }

    // A bulk update's setters over a value-typed, a nullable value-typed and a reference-typed property, through both
    // overloads: each marker call's method is the marker closed on the property's type.
    private static void BulkSetters()
    {
        using QueryShop shop = QueryShop.Offline();
        int years = 1;
        decimal? discount = 0.5m;
        string suffix = "!";
        Expression source = ((IQueryable<Patron>)shop.Patrons).Expression;
        Expression tree = new UpdateSettersBuilder<Patron>()
            .SetProperty(p => p.Age, p => p.Age + years)
            .SetProperty(p => p.Age, 30)
            .SetProperty(p => p.Discount, p => p.Discount * 2)
            .SetProperty(p => p.Discount, discount)
            .SetProperty(p => p.Name, p => p.Name + suffix)
            .SetProperty(p => p.Name, "x")
            .Apply(source);

        List<string> markers = [];
        Expression node = tree;
        while (node is MethodCallExpression call && call.Method.DeclaringType == typeof(BulkMarkers))
        {
            Type[] closedOn = call.Method.GetGenericArguments();
            markers.Add($"{call.Method.Name}<{string.Join(", ", closedOn.Select(Name))}>");
            if (call.Method.Name == nameof(BulkMarkers.SetValue))
                Check.Equal(closedOn[1], call.Arguments[2].Type, $"the type of the constant of {markers[^1]}");
            node = call.Arguments[0];
        }
        Check.Equal(
            "SetValue<Patron, String>; Set<Patron, String>; SetValue<Patron, Decimal?>; Set<Patron, Decimal?>; "
                + "SetValue<Patron, Int32>; Set<Patron, Int32>",
            string.Join("; ", markers),
            "the marker calls of six setters, outermost first"
        );
        Check.True(ReferenceEquals(node, source), "the innermost marker wraps the source");
    }

    public static async Task Enum_reads_and_entity_materializer_by_visitor(DatabaseServer server, CancellationToken cancellation)
    {
        using QueryShop shop = QueryShop.Offline();
        RuntimeEntityType type =
            shop.GetModel().FindEntityType(typeof(Patron)) ?? throw new BehaviourFailedException("Patron: not in the model");
        TestRowReader rows = new([.. type.Properties.Select(property => property.Column)], [Row(type.Properties)]);
        await rows.ReadAsync(cancellation).ConfigureAwait(false);
        Materializing visitor = new(rows);
        type.Accept(visitor);
        Check.True(visitor.Entity is Patron { Id: 7, Tier: Status.Gold }, "the visitor's materializer reads the row as a Patron");

        TestRowReader enums = new(
            ["Level", "Rank"],
            [
                [3, null],
            ]
        );
        await enums.ReadAsync(cancellation).ConfigureAwait(false);
        Check.Equal(Status.Gold, ScalarRead<Status>.Read(enums, 0), "an enum read from its integer");
        Check.Equal<Status?>(null, ScalarRead<Status?>.Read(enums, 1), "a nullable enum read from NULL");
    }

    private static void Probe(
        List<string> mismatches,
        Expression<Func<Patron, bool>> predicate,
        object collection,
        string expected
    )
    {
        if (predicate.Body is not MethodCallExpression call)
            throw new BehaviourFailedException($"{predicate.Body.NodeType}: the predicate is not a call");
        string observed = Describe(call);
        if (observed != expected)
            mismatches.Add($"the tree of {Name(collection.GetType())}.Contains: expected {expected}, actual {observed}");

        Expression operand = call.Object ?? call.Arguments[0];
        if (operand is MethodCallExpression { Method.Name: "op_Implicit" } implicitCall)
            operand = implicitCall.Arguments[0];
        else if (operand is UnaryExpression { Method.Name: "op_Implicit" } implicitConversion)
            operand = implicitConversion.Operand;
        object evaluated = Expression.Lambda<Func<object>>(Expression.Convert(operand, typeof(object))).Compile()();
        Check.True(ReferenceEquals(collection, evaluated), $"the operand of {observed} evaluates to the captured collection");
    }

    private static string Describe(MethodCallExpression call)
    {
        StringBuilder text = new();
        text.Append(Name(call.Method.DeclaringType!)).Append('.').Append(call.Method.Name).Append('(');
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            if (i > 0)
                text.Append(", ");
            text.Append(Operand(call.Arguments[i]));
        }
        text.Append(')');
        if (call.Object is not null)
            text.Append(" on ").Append(Name(call.Object.Type));
        return text.ToString();
    }

    private static string Operand(Expression argument) =>
        argument switch
        {
            MethodCallExpression { Method.Name: "op_Implicit" } call =>
                $"{Name(call.Method.DeclaringType!)}.op_Implicit({Name(call.Arguments[0].Type)})",
            UnaryExpression { Method: { } method } unary =>
                $"{Name(method.DeclaringType!)}.{method.Name}({Name(unary.Operand.Type)})",
            UnaryExpression unary => $"{unary.NodeType}({Name(unary.Operand.Type)} to {Name(unary.Type)})",
            ConstantExpression constant => $"Constant {constant.Value ?? "null"}",
            _ => Name(argument.Type),
        };

    private static string Name(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return $"{Name(underlying)}?";
        if (type.IsArray)
            return $"{Name(type.GetElementType()!)}[]";
        if (!type.IsGenericType)
            return type.Name;
        string name = type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)];
        return $"{name}<{string.Join(", ", type.GenericTypeArguments.Select(Name))}>";
    }

    private static object?[] Row(IReadOnlyList<RuntimeProperty> properties) =>
        [.. properties.Select(property => property.IsNullable ? null : Value(property))];

    private static object Value(RuntimeProperty property) =>
        property.Kind switch
        {
            ScalarKind.Boolean => true,
            ScalarKind.Int16 => (short)1,
            ScalarKind.Int32 => property.Name == nameof(Patron.Id) ? 7 : 1,
            ScalarKind.Int64 => 1L,
            ScalarKind.Single => 1f,
            ScalarKind.Double => 1d,
            ScalarKind.Decimal => 1m,
            ScalarKind.String => property.EnumAsString ? nameof(Status.Gold) : "x",
            ScalarKind.Guid => Guid.Empty,
            ScalarKind.DateTime => new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            _ => throw new BehaviourFailedException($"{property.Name}: no sample value of kind {property.Kind}"),
        };

    private sealed class Materializing(RowReader reader) : IEntityTypeVisitor
    {
        public object? Entity { get; private set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class => Entity = EntityMaterializer<TEntity>.For(type, reader).Materialize(reader);
    }
}
#endif
