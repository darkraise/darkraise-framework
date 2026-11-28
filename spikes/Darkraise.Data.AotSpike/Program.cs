using System.Diagnostics;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Data.AotSpike;

const int RowCount = 100_000;
var failures = 0;

Console.WriteLine($"runtime: {RuntimeInformation.FrameworkDescription} on {RuntimeInformation.RuntimeIdentifier}");
Console.WriteLine($"dynamic code supported: {RuntimeFeature.IsDynamicCodeSupported}, compiled: {RuntimeFeature.IsDynamicCodeCompiled}");

var rows = MakeRows(RowCount);
var reader = new RowReader();
var sink = new object[RowCount];

EntityShape<Customer>? typed = null;
EntityShape<Customer>? boxedEnum = null;
ReflectionMaterializer<Customer>? reflection = null;

Step("build typed accessors, enum registered", () =>
{
    var watch = Stopwatch.StartNew();
    typed = EntityShapeBuilder.Build<Customer>(new EnumRegistry().Register<OrderStatus>());
    watch.Stop();
    var enumBinder = typed.Binders.First(b => b.Property.PropertyType.IsEnum).GetType().Name;
    return $"{watch.Elapsed.TotalMicroseconds:F0} us for {typed.Binders.Length} binders; enum binder {enumBinder}";
});

Step("build typed accessors, enum not registered", () =>
{
    boxedEnum = EntityShapeBuilder.Build<Customer>(new EnumRegistry());
    return "enum binder " + boxedEnum.Binders.First(b => b.Property.PropertyType.IsEnum).GetType().Name;
});

EntityShape<Customer>? underlyingEnum = null;
Step("build typed accessors, enum through its underlying type", () =>
{
    try
    {
        underlyingEnum = EntityShapeBuilder.Build<Customer>(new EnumRegistry { UseUnderlyingType = true });
        return "bound: enum binder " + underlyingEnum.Binders.First(b => b.Property.PropertyType.IsEnum).GetType().Name;
    }
    catch (Exception exception)
    {
        return $"refused by the runtime: {exception.GetType().Name}: {exception.Message}";
    }
});

Step("nullable enum through its underlying type", () =>
{
    var property = typeof(NullableEnumHolder).GetProperty(nameof(NullableEnumHolder.Value))!;
    try
    {
        var setter = property.SetMethod!.CreateDelegate<Action<NullableEnumHolder, int?>>();
        var getter = property.GetMethod!.CreateDelegate<Func<NullableEnumHolder, int?>>();
        var holder = new NullableEnumHolder();
        setter(holder, 1);
        Check(holder.Value == OrderStatus.Paid && getter(holder) == 1, "value through int?");
        setter(holder, null);
        Check(holder.Value is null && getter(holder) is null, "null through int?");
        return "bound";
    }
    catch (ArgumentException exception)
    {
        return $"refused by the runtime: {exception.Message}";
    }
});

Step("build boxed reflection materializer", () =>
{
    reflection = new ReflectionMaterializer<Customer>();
    return "ok";
});

Step("every path materializes the same entity", () =>
{
    foreach (var index in new[] { 7, 15, 30 })
    {
        reader.MoveTo(rows[index]);
        var expected = Handwritten(reader);
        Check(Same(expected, typed!.Materialize(reader)), $"typed, row {index}");
        Check(Same(expected, boxedEnum!.Materialize(reader)), $"boxed enum, row {index}");
        Check(Same(expected, reflection!.Materialize(reader)), $"reflection, row {index}");
        if (underlyingEnum is not null)
        {
            Check(Same(expected, underlyingEnum.Materialize(reader)), $"underlying enum, row {index}");
        }

        var snapshot = typed.Snapshot(expected);
        Check(typed.AllEqual(expected, snapshot), $"snapshot equal, row {index}");
        snapshot.Balance += 1;
        Check(!typed.AllEqual(expected, snapshot), $"snapshot change detected, row {index}");
    }

    return "equal, snapshots detect a change";
});

Step("context: sets from expression-bodied properties", () =>
{
    var context = new GetterContext(new SpikeOptions<GetterContext>());
    reader.MoveTo(rows[7]);
    var product = context.Products.Shape.Materialize(reader);
    Check(product.Id == 7 && product.Name == "Name7" && product.Balance == 8.75m, "materialized product");
    return string.Join("; ", context.Discovery);
});

Step("context: sets from auto-properties", () =>
{
    var context = new AutoContext(new SpikeOptions<AutoContext>());
    var found = string.Join("; ", context.Discovery);
    if (context.Suppliers is null)
    {
        return found + " | Suppliers was not created";
    }

    reader.MoveTo(rows[7]);
    var supplier = context.Suppliers.Shape.Materialize(reader);
    Check(supplier.Id == 7 && supplier.Name == "Name7" && supplier.Score == 3.5, "materialized supplier");
    return found;
});

var model = new EntityModel();
Step("fluent model from expression trees", () =>
{
    var builder = new EntityTypeBuilder<Customer>(model).ToTable("customers");
    builder.Property(c => c.Id).HasColumnName("id");
    builder.Property(c => c.Name).HasColumnName("full_name");
    Check(model.Column("Name") == "full_name" && model.Column("Id") == "id" && model.Column("Balance") == "Balance", "column mapping");
    return "ok";
});

var minBalance = 100m;
var prefix = "Al";
var status = OrderStatus.Paid;
int? minAge = 21;
IQueryable<Customer> customers = new SpikeQuery<Customer>(new SpikeProvider());

Step("LINQ through System.Linq.Queryable to SQL", () =>
{
    var translated = new SqlTranslator(model).Translate(BuildQuery());
    Check(translated.Parameters.Count == 4, "parameter count");
    Check(translated.Parameters[0] is decimal balance && balance == 100m, "parameter 1");
    Check(translated.Parameters[1] is string pattern && pattern == "Al%", "parameter 2");
    Check(translated.Parameters[2] is OrderStatus.Paid, "parameter 3");
    Check(translated.Parameters[3] is int age && age == 21, "parameter 4");
    Check(translated.Sql.Contains("\"full_name\" LIKE $2", StringComparison.Ordinal), "LIKE");
    Check(translated.Sql.Contains("IS NOT NULL", StringComparison.Ordinal), "IS NOT NULL");
    Check(translated.Sql.EndsWith("LIMIT 50", StringComparison.Ordinal), "LIMIT");
    return translated.Sql + " | " + string.Join(", ", translated.Parameters.Select(p => $"{p} ({p?.GetType().Name})"));
});

Step("cost of building and translating one query", () =>
{
    const int Iterations = 20_000;
    for (var i = 0; i < 2_000; i++)
    {
        new SqlTranslator(model).Translate(BuildQuery());
    }

    var build = Stopwatch.StartNew();
    Expression last = BuildQuery();
    for (var i = 0; i < Iterations; i++)
    {
        last = BuildQuery();
    }

    build.Stop();
    var translate = Stopwatch.StartNew();
    for (var i = 0; i < Iterations; i++)
    {
        new SqlTranslator(model).Translate(last);
    }

    translate.Stop();
    return $"build tree {build.Elapsed.TotalMicroseconds / Iterations:F2} us, translate {translate.Elapsed.TotalMicroseconds / Iterations:F2} us";
});

Console.WriteLine();
Probe("decimal >= (rooted)", () => Tree((decimal a, decimal b) => a >= b));
Probe("decimal + (rooted)", () => Tree((decimal a, decimal b) => a + b));
Probe("decimal? >= (rooted)", () => Tree((decimal? a, decimal? b) => a >= b));
Probe("int? >", () => Tree((int? a, int? b) => a > b));
Probe("string ==", () => Tree((string a, string b) => a == b));
Probe("string +", () => Tree((string a, string b) => a + b));
Probe("DateTime >", () => Tree((DateTime a, DateTime b) => a > b));
Probe("DateTimeOffset >", () => Tree((DateTimeOffset a, DateTimeOffset b) => a > b));
Probe("TimeSpan >", () => Tree((TimeSpan a, TimeSpan b) => a > b));
Probe("DateOnly >", () => Tree((DateOnly a, DateOnly b) => a > b));
Probe("TimeOnly >", () => Tree((TimeOnly a, TimeOnly b) => a > b));
Probe("Guid ==", () => Tree((Guid a, Guid b) => a == b));
Probe("enum ==", () => Tree((OrderStatus a, OrderStatus b) => a == b));

Console.WriteLine();
var entityBase = Bench("entity: hand-written straight-line", () => Loop(Handwritten));
Bench("entity: typed delegates, enum registered", () => Loop(typed!.Materialize), entityBase);
Bench("entity: typed delegates, enum boxed fallback", () => Loop(boxedEnum!.Materialize), entityBase);
if (underlyingEnum is not null)
{
    Bench("entity: typed delegates, enum through its underlying type", () => Loop(underlyingEnum!.Materialize), entityBase);
}

Bench("entity: boxed reflection (PropertyInfo.SetValue)", () => Loop(reflection!.Materialize), entityBase);

Console.WriteLine();
var originals = new Customer[RowCount];
var snapshots = new Customer[RowCount];
Step("prepare snapshots", () =>
{
    for (var i = 0; i < RowCount; i++)
    {
        reader.MoveTo(rows[i]);
        originals[i] = Handwritten(reader);
        snapshots[i] = typed!.Snapshot(originals[i]);
    }

    return "ok";
});
var compareBase = Bench("change detection: hand-written compare", () =>
{
    long equal = 0;
    for (var i = 0; i < RowCount; i++)
    {
        equal += Same(originals[i], snapshots[i]) ? 1 : 0;
    }

    return equal;
});
Bench("change detection: typed delegates", () =>
{
    long equal = 0;
    for (var i = 0; i < RowCount; i++)
    {
        equal += typed!.AllEqual(originals[i], snapshots[i]) ? 1 : 0;
    }

    return equal;
}, compareBase);

Console.WriteLine();
var target = new Customer();
var reflectedSetter = typeof(Customer).GetProperty(nameof(Customer.Id))!.SetMethod!.CreateDelegate<Action<Customer, int>>();
Action<Customer, int> lambdaSetter = static (c, v) => c.Id = v;
var setterBase = Bench("one setter call: direct", () =>
{
    for (var i = 0; i < RowCount; i++)
    {
        target.Id = i;
    }

    return target.Id;
});
Bench("one setter call: lambda delegate", () =>
{
    for (var i = 0; i < RowCount; i++)
    {
        lambdaSetter(target, i);
    }

    return target.Id;
}, setterBase);
Bench("one setter call: delegate created by reflection", () =>
{
    for (var i = 0; i < RowCount; i++)
    {
        reflectedSetter(target, i);
    }

    return target.Id;
}, setterBase);

Console.WriteLine();
var dtoBase = BenchProjector("dto: hand-written", () => Direct(r => new CustomerDto { Id = r.GetInt32(0), Name = r.GetString(1), Balance = r.GetDecimal(4) }));
BenchProjector("dto: Expression.Compile", () => Projections.Compiled((Customer c) => new CustomerDto { Id = c.Id, Name = c.Name, Balance = c.Balance }), dtoBase);
BenchProjector("dto: ConstructorInfo.Invoke + SetValue", () => Projections.Reflected((Customer c) => new CustomerDto { Id = c.Id, Name = c.Name, Balance = c.Balance }), dtoBase);
BenchProjector("dto: ConstructorInvoker + typed binders", () => Projections.Bound((Customer c) => new CustomerDto { Id = c.Id, Name = c.Name, Balance = c.Balance }, new EnumRegistry()), dtoBase);
Console.WriteLine($"dto getters removed by the trimmer: {Projections.MissingGetters} of 3");

Console.WriteLine();
var recordBase = BenchProjector("record: hand-written", () => Direct(r => new CustomerRecord(r.GetInt32(0), r.GetString(1), r.GetDecimal(4))));
BenchProjector("record: Expression.Compile", () => Projections.Compiled((Customer c) => new CustomerRecord(c.Id, c.Name, c.Balance)), recordBase);
BenchProjector("record: ConstructorInfo.Invoke", () => Projections.Reflected((Customer c) => new CustomerRecord(c.Id, c.Name, c.Balance)), recordBase);
BenchProjector("record: ConstructorInvoker", () => Projections.Invoker((Customer c) => new CustomerRecord(c.Id, c.Name, c.Balance)), recordBase);

Console.WriteLine();
var anonymousBase = BenchProjector("anonymous: hand-written", () => Direct(r => new { Id = r.GetInt32(0), Name = r.GetString(1), Balance = r.GetDecimal(4) }));
BenchProjector("anonymous: Expression.Compile", () => Projections.Compiled((Customer c) => new { c.Id, c.Name, c.Balance }), anonymousBase);
BenchProjector("anonymous: ConstructorInfo.Invoke", () => Projections.Reflected((Customer c) => new { c.Id, c.Name, c.Balance }), anonymousBase);
BenchProjector("anonymous: ConstructorInvoker", () => Projections.Invoker((Customer c) => new { c.Id, c.Name, c.Balance }), anonymousBase);

Console.WriteLine();
Console.WriteLine(failures == 0 ? "RESULT: every step passed" : $"RESULT: {failures} step(s) failed");
return failures == 0 ? 0 : 1;

Expression BuildQuery() =>
    customers
        .Where(c => c.IsActive && c.Balance >= minBalance && c.Name.StartsWith(prefix) && c.Email != null && c.Status == status && c.Age > minAge)
        .OrderByDescending(c => c.CreatedAt)
        .ThenBy(c => c.Id)
        .Take(50)
        .Select(c => new { c.Id, c.Name, c.Balance })
        .Expression;

void Step(string name, Func<string> body)
{
    try
    {
        Console.WriteLine($"ok   {name}: {body()}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.WriteLine($"FAIL {name}: {exception.GetType().Name}: {exception.Message}");
    }
}

void Probe(string name, Func<Expression> build)
{
    try
    {
        build();
        Console.WriteLine($"probe {name}: ok");
    }
    catch (Exception exception)
    {
        Console.WriteLine($"probe {name}: {exception.GetType().Name}: {exception.Message}");
    }
}

double Bench(string name, Func<long> body, double baseline = 0)
{
    try
    {
        body();
        body();
        var best = double.MaxValue;
        long checksum = 0;
        for (var run = 0; run < 7; run++)
        {
            var watch = Stopwatch.StartNew();
            checksum += body();
            watch.Stop();
            best = Math.Min(best, watch.Elapsed.TotalNanoseconds / RowCount);
        }

        var ratio = baseline > 0 ? $"  {best / baseline:F2}x" : "";
        Console.WriteLine($"bench {name}: {best:F1} ns/row{ratio}  [checksum {checksum}]");
        return best;
    }
    catch (Exception exception)
    {
        failures++;
        Console.WriteLine($"FAIL {name}: {exception.GetType().Name}: {exception.Message}");
        return 0;
    }
}

long Loop(Func<RowReader, Customer> materialize)
{
    long sum = 0;
    for (var i = 0; i < rows.Length; i++)
    {
        reader.MoveTo(rows[i]);
        var customer = materialize(reader);
        sink[i] = customer;
        sum += customer.Id;
    }

    return sum;
}

double BenchProjector<TResult>(string name, Func<Func<RowReader, TResult>> build, double baseline = 0)
{
    Func<RowReader, TResult> projector;
    try
    {
        projector = build();
    }
    catch (Exception exception)
    {
        failures++;
        Console.WriteLine($"FAIL {name} (building): {exception.GetType().Name}: {exception.Message}");
        return 0;
    }

    return Bench(
        name,
        () =>
        {
            long count = 0;
            for (var i = 0; i < rows.Length; i++)
            {
                reader.MoveTo(rows[i]);
                sink[i] = projector(reader)!;
                count++;
            }

            return count;
        },
        baseline
    );
}

static Expression Tree<TLeft, TRight, TResult>(Expression<Func<TLeft, TRight, TResult>> tree) => tree;

static Func<RowReader, TResult> Direct<TResult>(Func<RowReader, TResult> projector) => projector;

static void Check(bool condition, string what)
{
    if (!condition)
    {
        throw new InvalidOperationException($"check failed: {what}");
    }
}

static Customer Handwritten(RowReader r) =>
    new()
    {
        Id = r.GetInt32(0),
        Name = r.GetString(1),
        Email = r.IsNull(2) ? null : r.GetString(2),
        CreatedAt = r.GetDateTime(3),
        Balance = r.GetDecimal(4),
        IsActive = r.GetBoolean(5),
        ExternalId = r.GetGuid(6),
        Age = r.IsNull(7) ? null : r.GetInt32(7),
        Visits = r.GetInt64(8),
        Score = r.GetDouble(9),
        Status = (OrderStatus)r.GetInt32(10),
    };

static bool Same(Customer a, Customer b) =>
    a.Id == b.Id
    && a.Name == b.Name
    && a.Email == b.Email
    && a.CreatedAt == b.CreatedAt
    && a.Balance == b.Balance
    && a.IsActive == b.IsActive
    && a.ExternalId == b.ExternalId
    && a.Age == b.Age
    && a.Visits == b.Visits
    && a.Score == b.Score
    && a.Status == b.Status;

static Row[] MakeRows(int count)
{
    var result = new Row[count];
    for (var i = 0; i < count; i++)
    {
        result[i] = new Row
        {
            Id = i,
            Name = "Name" + (i % 1000),
            Email = i % 3 == 0 ? null : "user" + i + "@example.com",
            CreatedAt = new DateTime(2020, 1, 1).AddMinutes(i),
            Balance = i * 1.25m,
            IsActive = i % 2 == 0,
            ExternalId = new Guid(i, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10),
            Age = i % 5 == 0 ? null : 18 + (i % 60),
            Visits = i * 3L,
            Score = i * 0.5,
            Status = i % 3,
        };
    }

    return result;
}
