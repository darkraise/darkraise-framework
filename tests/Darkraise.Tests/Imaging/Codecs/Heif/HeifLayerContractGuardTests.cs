using System.Reflection;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heif;

// Holds HeifLayerContractTests to the contract table: every point C1-C14 has a test, and every test names a point.
public sealed class HeifLayerContractGuardTests
{
    [Fact]
    public void The_table_lists_C1_to_C14()
    {
        Assert.Equal(Enumerable.Range(1, 14).Select(n => $"C{n}"), HeifLayerContract.Points.Keys);
        Assert.All(HeifLayerContract.Points.Values, line => Assert.DoesNotContain('\n', line));
    }

    [Fact]
    public void Every_point_has_a_test_and_every_test_names_a_point()
    {
        Dictionary<string, string[]> named = typeof(HeifLayerContractTests)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<FactAttribute>().Any())
            .ToDictionary(m => m.Name, Points);

        Assert.All(named, test => Assert.True(test.Value.Length > 0, $"{test.Key} names no contract point"));
        string[] unknown = [.. named.SelectMany(t => t.Value).Where(p => !HeifLayerContract.Points.ContainsKey(p))];
        Assert.True(unknown.Length == 0, $"tests name points the table lacks: {string.Join(", ", unknown)}");
        string[] untested = [.. HeifLayerContract.Points.Keys.Where(p => !named.Values.Any(v => v.Contains(p)))];
        Assert.True(untested.Length == 0, $"points without a test: {string.Join(", ", untested)}");
    }

    private static string[] Points(MethodInfo method) =>
        [
            .. method
                .GetCustomAttributesData()
                .Where(a => a.AttributeType == typeof(TraitAttribute))
                .Where(a => (string?)a.ConstructorArguments[0].Value == "Contract")
                .Select(a => (string)a.ConstructorArguments[1].Value!),
        ];
}
