namespace Darkraise.Tests.Jobs;

using System.Text.Json;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;

public class JobRecordClaimTests
{
    [Fact]
    public void Claim_fields_round_trip_through_the_storage_context()
    {
        var heartbeat = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(7);
        var job = new JobRecord
        {
            Id = "j1",
            JobTypeName = "T",
            ClaimId = "c1",
            HeartbeatAt = heartbeat,
        };

        var json = JsonSerializer.Serialize(job, JobStorageJsonContext.Default.JobRecord);
        var read = JsonSerializer.Deserialize(json, JobStorageJsonContext.Default.JobRecord)!;

        Assert.Contains("\"claimId\": \"c1\"", json);
        Assert.Contains("\"heartbeatAt\"", json);
        Assert.Equal("c1", read.ClaimId);
        Assert.Equal(heartbeat.Ticks, read.HeartbeatAt!.Value.Ticks);
    }

    [Fact]
    public void A_record_written_before_the_claim_reads_null()
    {
        const string json = """{ "id": "j1", "jobTypeName": "T", "state": 2 }""";

        var read = JsonSerializer.Deserialize(json, JobStorageJsonContext.Default.JobRecord)!;

        Assert.Null(read.ClaimId);
        Assert.Null(read.HeartbeatAt);
    }
}
