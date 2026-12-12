using Darkraise.Jobs;

namespace Darkraise.Tests.Jobs;

public sealed class JobsOptionsTests
{
    [Fact]
    public void ShutdownTimeout_accepts_only_usable_values()
    {
        var options = new JobsOptions();
        Assert.Equal(TimeSpan.FromSeconds(30), options.ShutdownTimeout);

        foreach (var accepted in new[] { TimeSpan.Zero, Timeout.InfiniteTimeSpan, TimeSpan.FromMilliseconds(4294967294) })
        {
            options.ShutdownTimeout = accepted;
            Assert.Equal(accepted, options.ShutdownTimeout);
        }

        foreach (
            var refused in new[]
            {
                TimeSpan.FromMilliseconds(-2),
                TimeSpan.FromSeconds(-1),
                TimeSpan.FromMilliseconds(4294967295),
            }
        )
        {
            options.ShutdownTimeout = TimeSpan.FromSeconds(5);
            var exception = Assert.Throws<ArgumentOutOfRangeException>(() => options.ShutdownTimeout = refused);
            Assert.Equal(nameof(JobsOptions.ShutdownTimeout), exception.ParamName);
            Assert.Equal(TimeSpan.FromSeconds(5), options.ShutdownTimeout);
        }
    }
}
