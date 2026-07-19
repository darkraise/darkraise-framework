namespace Darkraise.Win32UIShowcase.Dashboard;

using Darkraise.Win32UI.Controls;

public enum RunStatus
{
    Running,
    Completed,
    Failed,
    Queued,
    Retrying,
}

/// <summary>One row of the "Recent runs" grid (dashboard spec §4).</summary>
public sealed record JobRun(
    string Job,
    IconKind Icon,
    string Trigger,
    RunStatus Status,
    TimeSpan? Duration,
    double? Progress,
    string Started
);

/// <summary>One KPI stat card: the Stat control's fields plus the trend-badge row below it.</summary>
public sealed record StatSeed(
    string Label,
    string Value,
    IconKind Icon,
    string BadgeText,
    IconKind BadgeIcon,
    Badge.BadgeVariant BadgeVariant,
    string Caption
);

/// <summary>One segmented-picker range for the "Jobs per hour" chart.</summary>
public sealed record ChartRange(string Label, string[] XLabels, double[] Completed, double[] Failed, double YMax);

/// <summary>
/// Deterministic seed data for the Darkraise Jobs dashboard (spec §4): literal tables, no I/O,
/// no clock reads, no randomness — captures must be reproducible run over run.
/// </summary>
public static class DashboardSeed
{
    // ── Recent runs ──

    private static readonly JobRun[] BaseRuns =
    [
        new("Nightly index rebuild", IconKind.AlignLeft, "0 2 * * *", RunStatus.Running, null, 0.64, "02:00"),
        new("Sync product catalog", IconKind.RotateCw, "Manual", RunStatus.Completed, new TimeSpan(0, 2, 14), null, "01:47"),
        new("Send digest emails", IconKind.Mail, "30 1 * * *", RunStatus.Completed, new TimeSpan(0, 0, 48), null, "01:30"),
        new("Retry failed webhooks", IconKind.Bell, "Continuation", RunStatus.Failed, new TimeSpan(0, 0, 12), null, "01:12"),
        new("Clean temp storage", IconKind.Trash2, "0 3 * * 0", RunStatus.Queued, null, null, "—"),
        new("Import exchange rates", IconKind.TrendingUp, "0 1 * * *", RunStatus.Completed, new TimeSpan(0, 1, 3), null, "01:00"),
        new("Generate usage report", IconKind.FileText, "Manual", RunStatus.Retrying, new TimeSpan(0, 3, 40), null, "00:45"),
    ];

    // Padding rotates through the terminal/waiting statuses only — the 64% "Nightly index
    // rebuild" row stays the single Running row, matching the mockup's visible set.
    private static readonly RunStatus[] PadStatuses =
    [
        RunStatus.Completed,
        RunStatus.Failed,
        RunStatus.Queued,
        RunStatus.Retrying,
    ];

    private static readonly TimeSpan[] PadDurations =
    [
        new(0, 0, 42),
        new(0, 1, 58),
        new(0, 3, 5),
        new(0, 0, 26),
        new(0, 2, 47),
        new(0, 0, 55),
        new(0, 1, 21),
    ];

    /// <summary>
    /// The seven mockup rows followed by 21 deterministic batch variations — 28 total, so the
    /// grid is visibly longer than one screen and the literal "128" toolbar badge stays plausible.
    /// </summary>
    public static List<JobRun> CreateRuns()
    {
        var runs = new List<JobRun>(BaseRuns);
        for (int batch = 2; batch <= 4; batch++)
        {
            for (int i = 0; i < BaseRuns.Length; i++)
            {
                var b = BaseRuns[i];
                var status = PadStatuses[(i + batch) % PadStatuses.Length];
                int k = (batch - 2) * BaseRuns.Length + i;
                int minutes = 40 - k * 2;
                runs.Add(
                    b with
                    {
                        Job = $"{b.Job} · batch {batch}",
                        Status = status,
                        Duration = status == RunStatus.Queued ? null : PadDurations[(i * batch) % PadDurations.Length],
                        Progress = null,
                        Started = status == RunStatus.Queued ? "—" : $"00:{minutes:00}",
                    }
                );
            }
        }
        return runs;
    }

    /// <summary>"2 m 14 s" / "48 s" formatting used by the Duration column.</summary>
    public static string FormatDuration(TimeSpan duration) =>
        duration.TotalMinutes >= 1 ? $"{(int)duration.TotalMinutes} m {duration.Seconds:00} s" : $"{duration.Seconds} s";

    /// <summary>
    /// Duration-cell text for a queued row: "Starts HH:MM" derived from a cron trigger's
    /// minute/hour fields, or plain "Queued" for Manual/Continuation triggers.
    /// </summary>
    public static string QueuedCellText(string trigger)
    {
        var fields = trigger.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 5 && int.TryParse(fields[0], out int minute) && int.TryParse(fields[1], out int hour))
            return $"Starts {hour:00}:{minute:00}";
        return "Queued";
    }

    // ── Stat cards ──

    public static IReadOnlyList<StatSeed> Stats { get; } =
    [
        new("Runs today", "1,284", IconKind.Activity, "+12.4%", IconKind.TrendingUp, Badge.BadgeVariant.Green, "vs yesterday"),
        new(
            "Running now",
            "3",
            IconKind.CirclePlay,
            "In progress",
            IconKind.LoaderCircle,
            Badge.BadgeVariant.Sky,
            "across 4 workers"
        ),
        new(
            "Failed (24 h)",
            "7",
            IconKind.CircleX,
            "+3",
            IconKind.TrendingUp,
            Badge.BadgeVariant.Destructive,
            "vs previous 24 h"
        ),
        new("Queue depth", "42", IconKind.Inbox, "18%", IconKind.TrendingDown, Badge.BadgeVariant.Green, "vs an hour ago"),
    ];

    // ── "Jobs per hour" chart ──

    public static IReadOnlyList<ChartRange> ChartRanges { get; } =
    [
        new(
            "24 hours",
            ["00:00", "02:00", "04:00", "06:00", "08:00", "10:00", "12:00", "14:00", "16:00", "18:00", "20:00", "22:00", "24:00"],
            [40, 34, 42, 66, 86, 109, 125, 144, 118, 128, 99, 77, 86],
            [6, 5, 8, 10, 14, 11, 18, 12, 22, 16, 19, 13, 16],
            YMax: 160
        ),
        new(
            "7 days",
            ["Jul 1", "Jul 2", "Jul 3", "Jul 4", "Jul 5", "Jul 6", "Jul 7"],
            [820, 932, 1105, 1284, 1198, 764, 903],
            [45, 52, 71, 103, 66, 38, 49],
            YMax: 1400
        ),
        new(
            "30 days",
            ThirtyDayLabels(),
            [
                742,
                810,
                903,
                861,
                954,
                1010,
                968,
                890,
                1042,
                1105,
                1068,
                990,
                1150,
                1213,
                1177,
                1094,
                1240,
                1198,
                1122,
                1057,
                1189,
                1246,
                1210,
                1130,
                1264,
                1198,
                1105,
                1220,
                1180,
                1284,
            ],
            [
                38,
                45,
                52,
                41,
                60,
                71,
                55,
                47,
                66,
                78,
                61,
                50,
                84,
                92,
                73,
                58,
                95,
                81,
                69,
                54,
                88,
                97,
                79,
                63,
                101,
                85,
                70,
                93,
                76,
                103,
            ],
            YMax: 1400
        ),
    ];

    // Fixed calendar window ending at the seed anchor date (Jul 7) — no clock reads.
    private static string[] ThirtyDayLabels()
    {
        var labels = new string[30];
        int i = 0;
        for (int d = 8; d <= 30; d++)
            labels[i++] = $"Jun {d}";
        for (int d = 1; d <= 7; d++)
            labels[i++] = $"Jul {d}";
        return labels;
    }

    // ── "Run outcomes" donut ──

    public static string[] DonutLabels { get; } = ["Completed", "Failed", "Queued"];
    public static double[] DonutValues { get; } = [976, 103, 205];
    public const string DonutCenterCaption = "runs";

    // ── Toolbar / status-bar literals ──

    public const string RunsBadgeText = "128";
    public static readonly DateTime FilterDate = new(2026, 7, 7);

    public static IReadOnlyList<string> StatusFilters { get; } =
    ["All statuses", "Running", "Completed", "Failed", "Queued", "Retrying"];

    public const string StatusConnected = "Connected to job server";
    public const string StatusWorkers = "4 workers · 1 busy";
    public const string StatusQueue = "Queue 42";
    public const string StatusStorage = "Storage: EF Core (SQLite)";
    public const string StatusRefreshed = "Refreshed 09:41:22";
}
