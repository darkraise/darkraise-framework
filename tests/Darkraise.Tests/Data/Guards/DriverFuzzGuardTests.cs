using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Data.Drivers.Postgres.Types;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;

namespace Darkraise.Tests.Data.Guards;

// A35: every driver reads untrusted server bytes, so each one has a fuzz target in the register.
public sealed class DriverFuzzGuardTests
{
    private const string DriversNamespace = "Darkraise.Data.Drivers";

    // The pool is shared driver infrastructure that reads nothing from a server.
    private static readonly string[] Excluded = ["Pooling"];

    [Fact]
    public void Every_driver_namespace_has_a_fuzz_target()
    {
        string[] namespaces =
        [
            .. typeof(DatabaseSource).Assembly.GetTypes().Select(t => t.Namespace).OfType<string>().Distinct(),
        ];
        string[] assets = [.. VerificationAssets.Locate().Register.Assets.Select(a => a.Id)];

        Assert.Contains($"{DriversNamespace}.Postgres", DriverNamespaces(namespaces));
        Assert.Empty(MissingTargets(namespaces, assets));
    }

    [Fact]
    public void A_driver_without_a_fuzz_asset_is_reported()
    {
        string[] namespaces =
        [
            "Darkraise.Data.Drivers",
            "Darkraise.Data.Drivers.Pooling",
            "Darkraise.Data.Drivers.Postgres",
            "Darkraise.Data.Drivers.Postgres.Types",
        ];

        Assert.Equal(["Darkraise.Data.Drivers.Postgres"], MissingTargets(namespaces, ["fuzz.png-decode", "fuzz.data-mysql-x"]));
        Assert.Empty(MissingTargets(namespaces, ["fuzz.data-postgres-messages"]));
    }

    // A type the driver names and the values target does not serve has codec arms no campaign reaches.
    [Fact]
    public void The_postgres_values_target_serves_every_type_the_driver_names()
    {
        uint[] named =
        [
            .. typeof(TypeOids)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.FieldType == typeof(uint))
                .Select(field => (uint)field.GetRawConstantValue()!),
        ];

        Assert.NotEmpty(named);
        Assert.Empty(named.Except(PostgresValuesTarget.Types.ToArray()).Select(TypeOids.Describe));
    }

    [Fact]
    public void The_mysql_values_target_serves_every_type_the_driver_names()
    {
        byte[] named =
        [
            .. typeof(ColumnTypes)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.FieldType == typeof(byte))
                .Select(field => (byte)field.GetRawConstantValue()!),
        ];

        Assert.NotEmpty(named);
        Assert.Empty(named.Except(MySqlValuesTarget.Types.ToArray()).Select(ColumnTypes.Describe));
    }

    // The direct child namespaces of Darkraise.Data.Drivers, one per driver, without the excluded ones.
    private static IEnumerable<string> DriverNamespaces(IEnumerable<string> namespaces) =>
        namespaces
            .Where(n => n.StartsWith(DriversNamespace + ".", StringComparison.Ordinal))
            .Select(n => n[(DriversNamespace.Length + 1)..].Split('.')[0])
            .Where(name => !Excluded.Contains(name))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .Select(name => $"{DriversNamespace}.{name}");

    private static string[] MissingTargets(IEnumerable<string> namespaces, IReadOnlyCollection<string> assetIds) =>
        [
            .. DriverNamespaces(namespaces)
                .Where(n =>
                {
                    string prefix = $"fuzz.data-{n[(DriversNamespace.Length + 1)..].ToLowerInvariant()}-";
                    return !assetIds.Any(id => id.StartsWith(prefix, StringComparison.Ordinal));
                }),
        ];
}
