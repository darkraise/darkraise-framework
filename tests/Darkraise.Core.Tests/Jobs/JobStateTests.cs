namespace Darkraise.Tests.Jobs;

using Darkraise.Jobs;

public class JobStateTests
{
    [Fact]
    public void ExistingStates_KeepTheirPersistedValues()
    {
        Assert.Equal(0, (int)JobState.Enqueued);
        Assert.Equal(1, (int)JobState.Scheduled);
        Assert.Equal(2, (int)JobState.Processing);
        Assert.Equal(3, (int)JobState.Succeeded);
        Assert.Equal(4, (int)JobState.Failed);
        Assert.Equal(5, (int)JobState.Deleted);
        Assert.Equal(6, (int)JobState.AwaitingParent);
    }

    [Fact]
    public void Cancelled_IsAppendedAfterAwaitingParent()
    {
        Assert.Equal(7, (int)JobState.Cancelled);
    }

    [Fact]
    public void JobRecord_DefaultsCancellationRequestedAtToNull()
    {
        var job = new JobRecord { Id = "j1", JobTypeName = "T" };

        Assert.Null(job.CancellationRequestedAt);
    }

    [Fact]
    public void JobStatistics_DefaultsCancelledToZero()
    {
        Assert.Equal(0, new JobStatistics().Cancelled);
    }
}
