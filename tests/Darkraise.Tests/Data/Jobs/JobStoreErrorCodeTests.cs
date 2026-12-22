using Darkraise.Data.Drivers;
using Darkraise.Jobs.Storage.Database;

namespace Darkraise.Tests.Data.Jobs;

public sealed class JobStoreErrorCodeTests
{
    [Theory]
    [InlineData("42P01", null, true, false, false)]
    [InlineData("42S02", 1146, true, false, false)]
    [InlineData("42S02", 208, true, false, false)]
    [InlineData("42703", null, false, true, false)]
    [InlineData("42S22", 1054, false, true, false)]
    [InlineData("42S22", 207, false, true, false)]
    [InlineData("23505", null, false, false, true)]
    [InlineData("23000", 1062, false, false, true)]
    [InlineData("23000", 2627, false, false, true)]
    [InlineData("23000", 2601, false, false, true)]
    [InlineData("23000", 547, false, false, false)]
    [InlineData("23000", 515, false, false, false)]
    [InlineData("23000", 1452, false, false, false)]
    [InlineData("23000", 1048, false, false, false)]
    [InlineData("23000", null, false, false, false)]
    [InlineData("42000", 1146, false, false, false)]
    [InlineData("HY000", 1062, false, false, false)]
    [InlineData("HY000", 2627, false, false, false)]
    [InlineData("40001", null, false, false, false)]
    public void Codes(string sqlState, int? errorNumber, bool missingTable, bool missingColumn, bool uniqueViolation)
    {
        var error = new DatabaseServerException("ERROR", sqlState, "ERROR", "text", errorNumber: errorNumber);

        Assert.Equal(missingTable, DatabaseJobStorage.IsMissingTable(error));
        Assert.Equal(missingColumn, DatabaseJobStorage.IsMissingColumn(error));
        Assert.Equal(uniqueViolation, DatabaseJobStorage.IsUniqueViolation(error));
    }
}
