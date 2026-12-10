using System.Reflection;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;

namespace Darkraise.Tests.Data.Jobs;

public sealed class RowParityTests
{
    // The record properties the database store does not persist, each with its reason. Empty today.
    private static readonly Dictionary<Type, (string Name, string Reason)[]> Unpersisted = new()
    {
        [typeof(JobRecord)] = [],
        [typeof(RecurringJobRecord)] = [],
        [typeof(JobHistoryEntry)] = [],
    };

    private sealed class FixtureRecord
    {
        public string Id { get; set; } = "";

        public int Count { get; set; }

        internal string? Extra { get; set; }
    }

    private sealed class FixtureRow
    {
        public string Id { get; set; } = "";

        public long Count { get; set; }
    }

    // The names of the record's public and internal instance properties that the row lacks (by name and type) and the
    // list does not excuse.
    private static IReadOnlyList<string> Missing(Type record, Type row, IReadOnlyList<(string Name, string Reason)> unpersisted)
    {
        Dictionary<string, Type> columns = row.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(property => property.Name, property => property.PropertyType);
        return
        [
            .. record
                .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(property => property.GetMethod is { IsPublic: true } or { IsAssembly: true })
                .Where(property => columns.GetValueOrDefault(property.Name) != property.PropertyType)
                .Select(property => property.Name)
                .Where(name => !unpersisted.Any(entry => entry.Name == name))
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string Message(Type record, Type row, IReadOnlyList<string> missing) =>
        $"{record.Name} has properties that {row.Name} lacks: {string.Join(", ", missing)}. The shape of the job tables "
        + "is frozen: a new record property is either listed among the unpersisted properties of this guard, with its "
        + "reason, or becomes a column, which is a breaking change of shape for databases already created.";

    [Fact]
    public void Every_record_property_has_a_row_property()
    {
        (Type Record, Type Row)[] pairs =
        [
            (typeof(JobRecord), typeof(JobRow)),
            (typeof(RecurringJobRecord), typeof(RecurringJobRow)),
            (typeof(JobHistoryEntry), typeof(JobHistoryRow)),
        ];
        Assert.Equal(pairs.Select(pair => pair.Record), Unpersisted.Keys);
        foreach ((Type record, Type row) in pairs)
        {
            IReadOnlyList<string> missing = Missing(record, row, Unpersisted[record]);
            Assert.True(missing.Count == 0, Message(record, row, missing));
        }
        Assert.Equal(
            22,
            typeof(JobRecord).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Length
        );

        // The guard's function on a pair that breaks the rule: an internal property with no column, and a column of
        // another type.
        IReadOnlyList<string> broken = Missing(typeof(FixtureRecord), typeof(FixtureRow), []);
        Assert.Equal(["Count", "Extra"], broken);
        string message = Message(typeof(FixtureRecord), typeof(FixtureRow), broken);
        Assert.Contains("Extra", message, StringComparison.Ordinal);
        Assert.Contains(
            "becomes a column, which is a breaking change of shape for databases already created",
            message,
            StringComparison.Ordinal
        );
        Assert.Equal(["Count"], Missing(typeof(FixtureRecord), typeof(FixtureRow), [("Extra", "a fixture reason")]));
    }
}
