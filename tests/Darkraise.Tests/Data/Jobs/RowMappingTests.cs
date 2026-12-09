using System.Reflection;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;

namespace Darkraise.Tests.Data.Jobs;

public sealed class RowMappingTests
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private static readonly DateTime Sample = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567);

    private static DateTime Day(int day) => new(2026, 3, day, 10, 20, 30, 123, 456, DateTimeKind.Utc);

    private static JobRecord FullJob() =>
        new()
        {
            Id = "0123456789abcdef0123456789abcdef",
            JobTypeName = "Sample.Job, Sample",
            ArgsTypeName = "Sample.Args, Sample",
            SerializedArgs = "{\"year\":2026}",
            State = JobState.Processing,
            CreatedAt = Day(1),
            ScheduledAt = Day(2),
            StartedAt = Day(3),
            CompletedAt = Day(4),
            RetryCount = 2,
            MaxRetries = 5,
            NextRetryAt = Day(5),
            LastError = "the error",
            LastErrorStackTrace = "at Sample.Job.Run()",
            ParentJobId = "fedcba9876543210fedcba9876543210",
            RecurringJobId = "daily",
            ServerName = "server-1",
            TimeoutSeconds = 30,
            RetryBaseDelaySeconds = 7,
            CancellationRequestedAt = Day(6),
            ClaimId = "00112233445566778899aabbccddeeff",
            HeartbeatAt = Day(7),
        };

    private static RecurringJobRecord FullRecurring() =>
        new()
        {
            Id = "daily",
            JobTypeName = "Sample.Job, Sample",
            ArgsTypeName = "Sample.Args, Sample",
            SerializedArgs = "{\"year\":2026}",
            CronExpression = "0 3 * * *",
            CreatedAt = Day(1),
            LastExecutedAt = Day(2),
            NextExecutionAt = Day(3),
            LastJobId = "0123456789abcdef0123456789abcdef",
            LastJobState = JobState.Succeeded,
        };

    private static JobHistoryEntry FullHistory() =>
        new()
        {
            State = JobState.Failed,
            Timestamp = Day(1),
            ServerName = "server-1",
            Reason = "the reason",
            Duration = TimeSpan.FromMilliseconds(1500),
        };

    // Every public and internal instance property: set on the expected object, equal on the actual one, and a time Utc.
    private static void AssertSame<T>(T expected, T actual)
        where T : class
    {
        PropertyInfo[] properties = typeof(T).GetProperties(Instance);
        Assert.NotEmpty(properties);
        List<object> values = [];
        foreach (PropertyInfo property in properties)
        {
            object? value = property.GetValue(expected);
            Assert.True(value is not null, $"{typeof(T).Name}.{property.Name} is not set by the test");
            Assert.False(
                property.PropertyType.IsValueType && value.Equals(Activator.CreateInstance(property.PropertyType)),
                $"{typeof(T).Name}.{property.Name} is not set by the test"
            );
            Assert.Equal(value, property.GetValue(actual));
            if (property.GetValue(actual) is DateTime time)
                Assert.Equal(DateTimeKind.Utc, time.Kind);
            values.Add(value);
        }
        // Distinct values per type, so two properties swapped by the mapping do not compare equal.
        foreach (IGrouping<Type, object> sameType in values.GroupBy(value => value.GetType()))
            Assert.Equal(sameType.Count(), sameType.Distinct().Count());
    }

    private static IEnumerable<DateTime> Times(object row) =>
        row.GetType().GetProperties(Instance).Select(property => property.GetValue(row)).OfType<DateTime>();

    [Fact]
    public void ToStored_gives_a_utc_instant_truncated_to_the_microsecond()
    {
        DateTime truncated = Sample.AddTicks(-7);
        Assert.Equal(1234560, truncated.Ticks % TimeSpan.TicksPerSecond);

        foreach (DateTimeKind kind in (DateTimeKind[])[DateTimeKind.Utc, DateTimeKind.Unspecified])
        {
            DateTime stored = StoreValues.ToStored(DateTime.SpecifyKind(Sample, kind));
            Assert.Equal(DateTimeKind.Utc, stored.Kind);
            Assert.Equal(truncated.Ticks, stored.Ticks);
        }

        DateTime local = DateTime.SpecifyKind(Sample, DateTimeKind.Local);
        DateTime storedLocal = StoreValues.ToStored(local);
        Assert.Equal(DateTimeKind.Utc, storedLocal.Kind);
        Assert.Equal(local.ToUniversalTime().Ticks - 7, storedLocal.Ticks);

        Assert.Null(StoreValues.ToStored((DateTime?)null));
        Assert.Equal(truncated, StoreValues.ToStored((DateTime?)Sample));

        // Every time of every row is stored that way.
        JobRecord job = FullJob();
        RecurringJobRecord recurring = FullRecurring();
        JobHistoryEntry history = FullHistory();
        foreach (object record in (object[])[job, recurring, history])
        {
            foreach (PropertyInfo property in record.GetType().GetProperties(Instance))
            {
                if (property.PropertyType == typeof(DateTime) || property.PropertyType == typeof(DateTime?))
                    property.SetValue(record, DateTime.SpecifyKind(Sample, DateTimeKind.Unspecified));
            }
        }
        object[] rows = [RowMapping.ToRow(job, out _), RowMapping.ToRow(recurring), RowMapping.ToRow("id", history, out _)];
        Assert.Equal([7, 3, 1], rows.Select(row => Times(row).Count()));
        Assert.All(
            rows.SelectMany(Times),
            time =>
            {
                Assert.Equal(DateTimeKind.Utc, time.Kind);
                Assert.Equal(truncated.Ticks, time.Ticks);
            }
        );
    }

    [Fact]
    public void Clean_replaces_what_text_cannot_store()
    {
        (string Text, string Cleaned, int Replaced)[] cases =
        [
            ("a\0b", "a�b", 1),
            ("end\uD83D", "end�", 1),
            ("\uDE00start", "�start", 1),
            ("a 😀 b", "a 😀 b", 0),
            ("\0\uDE00\uD83D😀\uD83D", "���😀�", 4),
            ("", "", 0),
        ];
        foreach ((string text, string cleaned, int count) in cases)
        {
            int replaced = 0;
            Assert.Equal(cleaned, StoreValues.Clean(text, ref replaced));
            Assert.Equal(count, replaced);
        }

        int none = 0;
        Assert.Null(StoreValues.Clean(null, ref none));
        Assert.Equal(0, none);
        string clean = "clean";
        Assert.Same(clean, StoreValues.Clean(clean, ref none));

        // The count adds to what the caller already holds, and the rows clean exactly the three texts of the spec.
        int running = 2;
        StoreValues.Clean("a\0b", ref running);
        Assert.Equal(3, running);

        JobRecord job = FullJob();
        job.LastError = "a\0b";
        job.LastErrorStackTrace = "cut\uD83D";
        JobRow jobRow = RowMapping.ToRow(job, out int inJob);
        Assert.Equal("a�b", jobRow.LastError);
        Assert.Equal("cut�", jobRow.LastErrorStackTrace);
        Assert.Equal(2, inJob);

        JobHistoryEntry history = FullHistory();
        history.Reason = "\0";
        JobHistoryRow historyRow = RowMapping.ToRow("id", history, out int inHistory);
        Assert.Equal("�", historyRow.Reason);
        Assert.Equal(1, inHistory);
    }

    [Fact]
    public void A_record_survives_the_round_trip_through_its_row()
    {
        JobRecord job = FullJob();
        JobRow jobRow = RowMapping.ToRow(job, out int inJob);
        Assert.Equal(0, inJob);
        AssertSame(job, RowMapping.ToRecord(jobRow));

        RecurringJobRecord recurring = FullRecurring();
        AssertSame(recurring, RowMapping.ToRecord(RowMapping.ToRow(recurring)));

        JobHistoryEntry history = FullHistory();
        JobHistoryRow historyRow = RowMapping.ToRow(job.Id, history, out int inHistory);
        Assert.Equal(0, inHistory);
        Assert.Equal(job.Id, historyRow.JobId);
        Assert.Equal(0, historyRow.Id);
        AssertSame(history, RowMapping.ToRecord(historyRow));

        // A row read with another kind still gives a record whose times are Utc.
        jobRow.CreatedAt = DateTime.SpecifyKind(jobRow.CreatedAt, DateTimeKind.Unspecified);
        jobRow.HeartbeatAt = DateTime.SpecifyKind(jobRow.HeartbeatAt!.Value, DateTimeKind.Unspecified);
        JobRecord read = RowMapping.ToRecord(jobRow);
        Assert.Equal(DateTimeKind.Utc, read.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, read.HeartbeatAt!.Value.Kind);
        Assert.Equal(job.CreatedAt, read.CreatedAt);
    }
}
