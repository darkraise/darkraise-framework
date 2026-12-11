using System.Reflection;
using Darkraise.Jobs;

namespace Darkraise.Tests.Portability;

public class JobRecordSurfaceTests
{
    [Fact]
    public void Public_properties_are_exactly_the_twenty()
    {
        string[] expected =
        [
            "ArgsTypeName",
            "CancellationRequestedAt",
            "CompletedAt",
            "CreatedAt",
            "Id",
            "JobTypeName",
            "LastError",
            "LastErrorStackTrace",
            "MaxRetries",
            "NextRetryAt",
            "ParentJobId",
            "RecurringJobId",
            "RetryBaseDelaySeconds",
            "RetryCount",
            "ScheduledAt",
            "SerializedArgs",
            "ServerName",
            "StartedAt",
            "State",
            "TimeoutSeconds",
        ];

        var actual = typeof(JobRecord)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected, actual);
    }
}
