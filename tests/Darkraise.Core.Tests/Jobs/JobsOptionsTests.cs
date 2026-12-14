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

    public static TheoryData<long> RefusedTimeouts =>
        new() { 0, -1, TimeSpan.FromMilliseconds(-2).Ticks, TimeSpan.MinValue.Ticks };

    [Theory]
    [MemberData(nameof(RefusedTimeouts))]
    public void AbandonedJobTimeout_accepts_only_positive_or_infinite(long refusedTicks)
    {
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.FromMinutes(7) };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            options.AbandonedJobTimeout = TimeSpan.FromTicks(refusedTicks)
        );

        Assert.Equal(nameof(JobsOptions.AbandonedJobTimeout), exception.ParamName);
        Assert.StartsWith("AbandonedJobTimeout must be Timeout.InfiniteTimeSpan or positive.", exception.Message);
        Assert.Equal(TimeSpan.FromMinutes(7), options.AbandonedJobTimeout);
        foreach (var accepted in new[] { Timeout.InfiniteTimeSpan, TimeSpan.FromTicks(1), TimeSpan.MaxValue })
        {
            options.AbandonedJobTimeout = accepted;
            Assert.Equal(accepted, options.AbandonedJobTimeout);
        }
    }

    public static TheoryData<string, long> RefusedIntervals
    {
        get
        {
            var data = new TheoryData<string, long>();
            foreach (
                var property in new[] { nameof(JobsOptions.MaintenanceInterval), nameof(JobsOptions.AbandonedJobSweepInterval) }
            )
            {
                foreach (
                    var ticks in new[] { 0, 1, TimeSpan.FromMilliseconds(-2).Ticks, TimeSpan.FromMilliseconds(4294967295).Ticks }
                )
                {
                    data.Add(property, ticks);
                }
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RefusedIntervals))]
    public void Maintenance_intervals_accept_only_usable_values(string property, long refusedTicks)
    {
        var options = new JobsOptions();
        Action<TimeSpan> set =
            property == nameof(JobsOptions.MaintenanceInterval)
                ? value => options.MaintenanceInterval = value
                : value => options.AbandonedJobSweepInterval = value;
        Func<TimeSpan> get =
            property == nameof(JobsOptions.MaintenanceInterval)
                ? () => options.MaintenanceInterval
                : () => options.AbandonedJobSweepInterval;
        set(TimeSpan.FromMinutes(7));

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => set(TimeSpan.FromTicks(refusedTicks)));

        Assert.Equal(property, exception.ParamName);
        Assert.StartsWith(
            $"{property} must be Timeout.InfiniteTimeSpan or between 1 and 4294967294 milliseconds.",
            exception.Message
        );
        Assert.Equal(TimeSpan.FromMinutes(7), get());
        foreach (
            var accepted in new[]
            {
                TimeSpan.FromMilliseconds(1),
                TimeSpan.FromMilliseconds(4294967294),
                Timeout.InfiniteTimeSpan,
            }
        )
        {
            set(accepted);
            Assert.Equal(accepted, get());
        }
    }
}
