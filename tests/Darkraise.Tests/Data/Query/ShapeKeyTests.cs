using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;
using Darkraise.Data.Testing.Model;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class ShapeKeyTests
{
    public static TheoryData<string> PairNames =>
        ["member", "captured type", "terminal", "tracking", "entity type", "operator order", "constant type"];

    [Fact]
    public void Same_shape_different_values_match()
    {
        using QueryShop shop = QueryShop.Offline();

        ShapeKey key = ShapeKey.Capture(Older(shop, 1), TerminalOperator.ToList);

        Expression second = Older(shop, 2);
        Assert.Equal(key.Hash, ShapeKey.HashOf(second, TerminalOperator.ToList));
        Assert.True(key.Matches(second, TerminalOperator.ToList));
        Assert.True(key.TryMatch(second, TerminalOperator.ToList, out object?[] values));
        Assert.Equal([2], values);
        Assert.True(key.Tracking);
    }

    [Theory]
    [MemberData(nameof(PairNames))]
    public void Different_shapes_do_not_match(string name)
    {
        using QueryShop shop = QueryShop.Offline();
        int x = 1;
        long y = 1;
        (Expression first, TerminalOperator firstTerminal, Expression second, TerminalOperator secondTerminal) = name switch
        {
            "member" => (
                shop.Patrons.Where(p => p.Age > x).Expression,
                TerminalOperator.ToList,
                shop.Patrons.Where(p => p.Points > x).Expression,
                TerminalOperator.ToList
            ),
            "captured type" => (
                shop.Patrons.Where(p => p.Points > x).Expression,
                TerminalOperator.ToList,
                shop.Patrons.Where(p => p.Points > y).Expression,
                TerminalOperator.ToList
            ),
            "terminal" => (Older(shop, 1), TerminalOperator.First, Older(shop, 1), TerminalOperator.Single),
            "tracking" => (
                shop.Patrons.Where(p => p.Id > x).Expression,
                TerminalOperator.ToList,
                shop.Patrons.AsNoTracking().Where(p => p.Id > x).Expression,
                TerminalOperator.ToList
            ),
            "entity type" => (
                shop.Patrons.Where(e => e.Id > x).Expression,
                TerminalOperator.ToList,
                shop.Visits.Where(e => e.Id > x).Expression,
                TerminalOperator.ToList
            ),
            "operator order" => (
                shop.Patrons.Where(p => p.Age > x).OrderBy(p => p.Id).Expression,
                TerminalOperator.ToList,
                shop.Patrons.OrderBy(p => p.Id).Where(p => p.Age > x).Expression,
                TerminalOperator.ToList
            ),
            "constant type" => (
                shop.Patrons.Where(p => p.Nickname == "a").Expression,
                TerminalOperator.ToList,
                shop.Patrons.Where(p => p.Nickname == Nothing()).Expression,
                TerminalOperator.ToList
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        ShapeKey key = ShapeKey.Capture(first, firstTerminal);

        Assert.False(key.Matches(second, secondTerminal));
        Assert.True(key.Matches(first, firstTerminal));
        if (name == "tracking")
            Assert.False(ShapeKey.Capture(second, secondTerminal).Tracking);
    }

    [Fact]
    public void Each_occurrence_is_a_slot()
    {
        using QueryShop shop = QueryShop.Offline();
        Expression<Func<Patron, bool>> one = OlderThan(1);

        Expression shared = shop.Patrons.Where(one).Where(one).Expression;
        IReadOnlyList<ValueSlot> slots = ValueSlots.Find(shared);

        Assert.Equal(2, slots.Count);
        Assert.Equal([0, 1], slots.Select(s => s.Index));
        Assert.Equal([1, 1], slots.Select(Evaluate));

        ShapeKey key = ShapeKey.Capture(shared, TerminalOperator.ToList);
        Expression twoClosures = shop.Patrons.Where(OlderThan(1)).Where(OlderThan(2)).Expression;
        Assert.True(key.TryMatch(twoClosures, TerminalOperator.ToList, out object?[] values));
        Assert.Equal([1, 2], values);
        Assert.Equal([1, 2], ValueSlots.Find(twoClosures).Select(Evaluate));
    }

    [Fact]
    public void Slots_evaluate()
    {
        using QueryShop shop = QueryShop.Offline();
        int x = 5;
        var request = new Request(7);
        int[] ids = [1, 2];
        var lookup = new Dictionary<string, int>();

        Assert.Equal(5, Evaluate(Single(shop.Patrons.Where(p => p.Age > x))));
        Assert.Equal(7, Evaluate(Single(shop.Patrons.Where(p => p.Id == request.CustomerId))));

        DateTime before = DateTime.UtcNow;
        DateTime now = Assert.IsType<DateTime>(Evaluate(Single(shop.Patrons.Where(p => p.Created > DateTime.UtcNow))));
        Assert.InRange(now, before, DateTime.UtcNow);

        ValueSlot span = Single(shop.Patrons.Where(p => ids.Contains(p.Id)));
        Assert.Equal(typeof(int[]), span.Type);
        Assert.Same(ids, Evaluate(span));

        ValueSlot missing = Single(shop.Patrons.Where(p => p.Id == lookup["missing"]));
        Func<object?[], object?> evaluate = ParameterEvaluator.Build(missing);
        Assert.Throws<KeyNotFoundException>(() => evaluate(ParameterEvaluator.Collect(missing.Subtree)));
    }

    [Fact]
    public void Compiled_slot_reads_each_execution()
    {
        using QueryShop shop = QueryShop.Offline();
        (Func<object?[], object?> evaluate, WeakReference first) = BuildFromFirstRequest(shop);

        Collect();

        Assert.False(first.IsAlive);
        ValueSlot slot = Single(ById(shop, new Request(2)));
        Assert.Equal(2, evaluate(ParameterEvaluator.Collect(slot.Subtree)));
    }

    [Fact]
    public void Null_pattern()
    {
        using QueryShop shop = QueryShop.Offline();

        Assert.NotEqual(Pattern(shop, null, 1, [Status.Gold]), Pattern(shop, "a", 1, [Status.Gold]));
        Assert.NotEqual(Pattern(shop, "a", 1, [Status.Gold]), Pattern(shop, "a", 1, [Status.Gold, null]));
        Assert.Equal(Pattern(shop, "a", 1, [Status.Gold]), Pattern(shop, "a", 2, [Status.Silver]));

        int n = 3;
        Expression ints = shop.Patrons.Where(p => p.Age > n).Expression;
        Assert.Empty(NullPattern.Of(ValueSlots.Find(ints), [n]));
    }

    [Fact]
    public void Captured_object_is_not_retained()
    {
        (ShapeKey key, WeakReference holder, WeakReference context) = CaptureAndDrop();

        Collect();

        Assert.False(holder.IsAlive);
        Assert.False(context.IsAlive);
        Assert.Equal(2, key.Slots.Count);
        GC.KeepAlive(key);
    }

    [Theory]
    [InlineData(nameof(ValueTransform.None), ScalarKind.Int32, 7, 7)]
    [InlineData(nameof(ValueTransform.LikeStartsWith), ScalarKind.String, @"a%b_c\", @"a\%b\_c\\%")]
    [InlineData(nameof(ValueTransform.LikeEndsWith), ScalarKind.String, @"a%b_c\", @"%a\%b\_c\\")]
    [InlineData(nameof(ValueTransform.ClampCount), ScalarKind.Int32, -1, 0)]
    [InlineData(nameof(ValueTransform.ClampCount), ScalarKind.Int32, 4, 4)]
    [InlineData(nameof(ValueTransform.EnumNumber), ScalarKind.Int32, Status.Gold, 3)]
    [InlineData(nameof(ValueTransform.EnumName), ScalarKind.String, Status.Gold, "Gold")]
    public void Transforms(string transform, ScalarKind kind, object input, object expected)
    {
        ParameterPlan plan = Plan(Enum.Parse<ValueTransform>(transform), kind);
        var writer = new RecordingParameterWriter();

        plan.Check([input], sensitive: false);
        plan.Write(writer, [input], sensitive: false);

        Assert.Equal([(kind, expected)], writer.Written);
    }

    [Fact]
    public void Enum_without_a_name()
    {
        ParameterPlan plan = Plan(ValueTransform.EnumName, ScalarKind.String);
        object[] values = [(Status)9];

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            plan.Write(new RecordingParameterWriter(), values, sensitive: false)
        );
        Assert.Equal("Patron.Tier: the value has no member name in Status, so it cannot be written as text.", error.Message);
        Assert.Throws<InvalidOperationException>(() => plan.Check(values, sensitive: false));

        InvalidOperationException sensitive = Assert.Throws<InvalidOperationException>(() => plan.Check(values, sensitive: true));
        Assert.Equal(
            "Patron.Tier: the value has no member name in Status, so it cannot be written as text. (9)",
            sensitive.Message
        );
    }

    private static ParameterPlan Plan(ValueTransform transform, ScalarKind kind) =>
        new(new ParameterKey(0, (int)transform), transform, kind, kind == ScalarKind.String ? "text" : "integer", "Patron.Tier");

    private static Expression Older(QueryShop shop, int age) => shop.Patrons.Where(OlderThan(age)).Expression;

    private static Expression<Func<Patron, bool>> OlderThan(int age) => p => p.Age > age;

    private static string? Nothing() => null;

    private static IQueryable<Patron> ById(QueryShop shop, Request request) =>
        shop.Patrons.Where(p => p.Id == request.CustomerId);

    private static ValueSlot Single<T>(IQueryable<T> query) => Assert.Single(ValueSlots.Find(query.Expression));

    private static object? Evaluate(ValueSlot slot) => ParameterEvaluator.Build(slot)(ParameterEvaluator.Collect(slot.Subtree));

    private static ulong[] Pattern(QueryShop shop, string? nickname, int age, List<Status?> ranks)
    {
        Expression tree = shop.Patrons.Where(p => p.Nickname == nickname && p.Age > age && ranks.Contains(p.Rank)).Expression;
        IReadOnlyList<ValueSlot> slots = ValueSlots.Find(tree);
        return NullPattern.Of(slots, [.. slots.Select(Evaluate)]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Func<object?[], object?> Evaluate, WeakReference First) BuildFromFirstRequest(QueryShop shop)
    {
        var first = new Request(1);
        ValueSlot slot = Single(ById(shop, first));
        Func<object?[], object?> evaluate = ParameterEvaluator.Build(slot);
        Assert.Equal(1, evaluate(ParameterEvaluator.Collect(slot.Subtree)));
        return (evaluate, new WeakReference(first));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (ShapeKey Key, WeakReference Holder, WeakReference Context) CaptureAndDrop()
    {
        var holder = new Request(4);
        QueryShop shop = QueryShop.Offline();
        object context = shop;
        ShapeKey key = ShapeKey.Capture(
            shop.Patrons.Where(p => p.Id == holder.CustomerId && context != null).Expression,
            TerminalOperator.ToList
        );
        shop.Dispose();
        return (key, new WeakReference(holder), new WeakReference(shop));
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private sealed record Request(int CustomerId);
}
