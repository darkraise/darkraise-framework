using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Data.Metadata;
using Darkraise.Data.Testing.Model;
using Darkraise.Data.Testing.Model.Relationships;
#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Query;
#endif

namespace Darkraise.Data.Testing;

/// <summary>
/// The server-less checks: they run in both hosts as rows of server <c>local</c>, whether or not a database server is
/// announced. A check that builds a model needs the PostgreSQL provider: it is listed only under
/// <c>DATA_DRIVER_POSTGRES</c>, and left out of a run whose announced servers are all other providers'.
/// </summary>
public static class LocalChecks
{
    public static IReadOnlyList<BehaviourTest> All { get; } =
    [
        BehaviourSuite.Test(BinderChecks.Every_form_round_trips),
        BehaviourSuite.Test(BinderChecks.Narrowing_enum_reads_throw_without_the_value),
        BehaviourSuite.Test(BinderChecks.Enum_text_is_exact),
        BehaviourSuite.Test(ScannerChecks.Member_reads_match_the_jit),
#if DATA_DRIVER_POSTGRES
        BehaviourSuite.Test(ModelChecks.Every_kind_model, "postgres"),
        BehaviourSuite.Test(ModelChecks.Startup_failures_under_aot, "postgres"),
        BehaviourSuite.Test(ModelChecks.Anonymous_key, "postgres"),
        BehaviourSuite.Test(ReadmeModel.Model_sample, "postgres"),
        BehaviourSuite.Test(QueryProbes.Contains_trees_evaluate, "postgres"),
        BehaviourSuite.Test(QueryProbes.Enum_reads_and_entity_materializer_by_visitor, "postgres"),
#endif
        BehaviourSuite.Test(ModelChecks.Scalar_values),
        BehaviourSuite.Test(Navigation_accessors),
        BehaviourSuite.Test(CollectionChecks.Collections_build_without_runtime_generics),
    ];

    /// <summary>A reference and the created collections through the typed accessors, natively under NativeAOT too.</summary>
    public static Task Navigation_accessors(DatabaseServer server, CancellationToken cancellation)
    {
        RuntimeEntityType<Customer> customers = new(nameof(Customer), null, [], null, [], []);
        RuntimeEntityType<Order> orders = new(nameof(Order), null, [], null, [], []);
        RuntimeEntityType<Line> lines = new(nameof(Line), null, [], null, [], []);

        NavigationAccessor reference = orders.CreateNavigationAccessor(Property<Order>(nameof(Order.Customer)), customers);
        Order order = new();
        Customer customer = new();
        reference.Set(order, customer);
        Check.True(ReferenceEquals(customer, reference.Get(order)), "the reference reads back what was set");

        CollectionAccessor collection = (CollectionAccessor)
            customers.CreateNavigationAccessor(Property<Customer>(nameof(Customer.Orders)), orders);
        customer.Orders = null!;
        Check.True(collection.Add(customer, order), "the first add adds");
        Check.True(!collection.Add(customer, order), "a second add of the same order adds nothing");
        Check.True(customer.Orders is HashSet<Order>, "a missing ICollection<T> is created as a HashSet<T>");
        Check.Equal(1, collection.Members(customer).Count(), "members");

        CollectionAccessor list = (CollectionAccessor)
            orders.CreateNavigationAccessor(Property<Order>(nameof(Order.Lines)), lines);
        order.Lines = null!;
        Line line = new();
        Check.True(list.Add(order, line), "the line is added");
        Check.True(order.Lines is { Count: 1 }, "a missing List<T> is created as a List<T>");
        Check.True(list.Remove(order, line) && order.Lines.Count == 0, "the line is removed");
        return Task.CompletedTask;
    }

    private static PropertyInfo Property<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
        string name
    ) => typeof(T).GetProperty(name)!;
}
