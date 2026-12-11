using System.Reflection;
using Darkraise.Data.Drivers;

namespace Darkraise.Tests.Data.Drivers;

public sealed class ContractTests
{
    private static readonly (ScalarKind Kind, Type Clr)[] Kinds =
    [
        (ScalarKind.Boolean, typeof(bool)),
        (ScalarKind.Int16, typeof(short)),
        (ScalarKind.Int32, typeof(int)),
        (ScalarKind.Int64, typeof(long)),
        (ScalarKind.Single, typeof(float)),
        (ScalarKind.Double, typeof(double)),
        (ScalarKind.Decimal, typeof(decimal)),
        (ScalarKind.String, typeof(string)),
        (ScalarKind.Bytes, typeof(byte[])),
        (ScalarKind.Guid, typeof(Guid)),
        (ScalarKind.DateOnly, typeof(DateOnly)),
        (ScalarKind.TimeOnly, typeof(TimeOnly)),
        (ScalarKind.DateTime, typeof(DateTime)),
        (ScalarKind.DateTimeOffset, typeof(DateTimeOffset)),
        (ScalarKind.TimeSpan, typeof(TimeSpan)),
    ];

    [Fact]
    public void Every_scalar_kind_has_one_parameter_overload_and_one_getter()
    {
        Assert.Equal(Kinds.Select(k => k.Kind), Enum.GetValues<ScalarKind>());

        Type[] addTypes = PublicMethods(typeof(ParameterWriter), "Add")
            .Select(m => m.GetParameters().Single().ParameterType)
            .ToArray();
        Assert.Equal(Kinds.Select(k => k.Clr).OrderBy(t => t.FullName), addTypes.OrderBy(t => t.FullName));

        foreach ((ScalarKind kind, Type clr) in Kinds)
        {
            MethodInfo getter = Assert.Single(PublicMethods(typeof(RowReader), "Get" + kind));
            Assert.Equal(clr, getter.ReturnType);
            Assert.Equal([typeof(int)], getter.GetParameters().Select(p => p.ParameterType));
        }
    }

    [Fact]
    public void ParameterWriter_takes_no_store_type()
    {
        string[] storeTypeNames = ["storetype", "datatypename", "typename", "storetypename"];
        IEnumerable<ParameterInfo> parameters = typeof(ParameterWriter)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .SelectMany(m => m.GetParameters());

        Assert.DoesNotContain(
            parameters,
            p => p.ParameterType == typeof(string) && storeTypeNames.Contains(p.Name!.ToLowerInvariant())
        );

        Assert.Equal(
            ["", nameof(ScalarKind)],
            PublicMethods(typeof(ParameterWriter), "AddNull")
                .Select(m => string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name)))
                .Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void Exception_flags_default_to_false_and_carry_through()
    {
        var flagged = new DatabaseConnectionException("refused", isTransient: true, outcomeUnknown: false);
        Assert.True(flagged.IsTransient);
        Assert.False(flagged.OutcomeUnknown);

        var unknown = new DatabaseConnectionException("broken", isTransient: false, outcomeUnknown: true);
        Assert.False(unknown.IsTransient);
        Assert.True(unknown.OutcomeUnknown);

        var plain = new DatabaseConnectionException("refused");
        Assert.False(plain.IsTransient);
        Assert.False(plain.OutcomeUnknown);
        Assert.IsAssignableFrom<DatabaseException>(plain);

        var server = new DatabaseServerException(
            "23505: duplicate key",
            sqlState: "23505",
            severity: "ERROR",
            messageText: "duplicate key",
            detail: "d",
            hint: "h",
            position: 7,
            schemaName: "s",
            tableName: "t",
            columnName: "c",
            constraintName: "k"
        );
        Assert.Equal(
            ["23505", "ERROR", "duplicate key", "d", "h", 7, "s", "t", "c", "k", null, null],
            new object?[]
            {
                server.SqlState,
                server.Severity,
                server.MessageText,
                server.Detail,
                server.Hint,
                server.Position,
                server.SchemaName,
                server.TableName,
                server.ColumnName,
                server.ConstraintName,
                server.StatementIndex,
                server.ErrorNumber,
            }
        );
        Assert.Equal(
            [
                "ColumnName",
                "ConstraintName",
                "Detail",
                "ErrorNumber",
                "Hint",
                "MessageText",
                "Position",
                "SchemaName",
                "Severity",
                "SqlState",
                "StatementIndex",
                "TableName",
            ],
            typeof(DatabaseServerException)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(p => p.Name)
                .Order(StringComparer.Ordinal)
        );
        Assert.Equal(typeof(int?), typeof(DatabaseServerException).GetProperty("Position")!.PropertyType);
        Assert.Equal(typeof(int?), typeof(DatabaseServerException).GetProperty("StatementIndex")!.PropertyType);
        Assert.Equal(typeof(int?), typeof(DatabaseServerException).GetProperty("ErrorNumber")!.PropertyType);
    }

    [Fact]
    public void Contract_classes_cannot_be_subclassed_outside_the_module()
    {
        Type[] contract =
        [
            typeof(DatabaseSource),
            typeof(DatabaseConnection),
            typeof(DatabaseCommand),
            typeof(DatabaseBatch),
            typeof(ParameterWriter),
            typeof(RowReader),
            typeof(DatabaseTransaction),
        ];

        foreach (Type type in contract)
        {
            Assert.True(type.IsAbstract, type.Name);
            ConstructorInfo[] constructors = type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );
            Assert.All(
                constructors,
                c => Assert.True(c.IsFamilyAndAssembly, $"{type.Name} constructor is not private protected")
            );
        }

        Assert.Equal(typeof(TimeSpan?), typeof(DatabaseCommand).GetProperty("Timeout")!.PropertyType);
    }

    private static MethodInfo[] PublicMethods(Type type, string name) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.Name == name)
            .ToArray();
}
