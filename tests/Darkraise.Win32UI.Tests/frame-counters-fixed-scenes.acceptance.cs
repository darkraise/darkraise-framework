using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ScenesProgram = Darkraise.Win32UI.Scenes.Program;

namespace Darkraise.Win32UI.Tests;

// Acceptance tests for the frame counters and fixed scenes epic, written from the spec's acceptance statements.

internal static class AcceptanceClocks
{
    internal static long Ticks(double milliseconds) => (long)(milliseconds * (Stopwatch.Frequency / 1000.0));

    internal static void AssertMs(double expectedMs, TimeSpan actual)
    {
        // Stopwatch.GetElapsedTime converts through a double: one tick of rounding is not a difference.
        long expectedTicks = (long)(expectedMs * TimeSpan.TicksPerMillisecond);
        Assert.InRange(Math.Abs(actual.Ticks - expectedTicks), 0, 2);
    }
}

/// <summary>A clock that hands out the listed readings, in milliseconds, one per read.</summary>
internal sealed class ScriptedAcceptanceClock(params double[] readingsMs)
{
    private readonly Queue<double> _readings = new(readingsMs);

    internal int Reads { get; private set; }

    internal long Read()
    {
        Reads++;
        return AcceptanceClocks.Ticks(_readings.Dequeue());
    }
}

/// <summary>A clock that moves forward by a fixed step on every read.</summary>
internal sealed class SteppingAcceptanceClock(double stepMs)
{
    private double _now;

    internal int Reads { get; private set; }

    internal long Read()
    {
        Reads++;
        _now += stepMs;
        return AcceptanceClocks.Ticks(_now);
    }
}

/// <summary>A container that keeps ContainerControl's own layout body, which is the one the counter wraps.</summary>
internal sealed class PlainContainer : ContainerControl;

[Collection("ThemeManager")]
public sealed class FrameCountersAcceptanceTests
{
    public FrameCountersAcceptanceTests() => ThemeManager.Initialize();

    private static Unsubscribe Subscribe(Window window, Action<FrameTimings> handler)
    {
        window.FrameTimed += handler;
        return new Unsubscribe(window, handler);
    }

    private sealed class Unsubscribe(Window window, Action<FrameTimings> handler) : IDisposable
    {
        public void Dispose() => window.FrameTimed -= handler;
    }

    [Fact(DisplayName = "A1: each frame raises the event once with the clock's differences")]
    public void a1_each_frame_raises_once_with_clock_differences()
    {
        var window = new Window();
        // Frame 1: a layout pass read at 100 and 130, then paint 200, end of paint 212, end of present 215.
        // Frame 2: no layout pass; 300, 301, 305.
        var clock = new ScriptedAcceptanceClock(100, 130, 200, 212, 215, 300, 301, 305);
        window.FrameTimer.Clock = clock.Read;
        var frames = new List<FrameTimings>();
        using var subscription = Subscribe(window, frames.Add);

        using (FrameTimer.EnterLayout(window.FrameTimer)) { }
        window.TimeFrameForTest(isPartial: false);

        Assert.Single(frames);
        Assert.Equal(1, frames[0].FrameNumber);
        Assert.Equal(TimeSpan.Zero, frames[0].Record);
        AcceptanceClocks.AssertMs(30, frames[0].Layout);
        AcceptanceClocks.AssertMs(12, frames[0].Paint);
        AcceptanceClocks.AssertMs(3, frames[0].Present);

        window.TimeFrameForTest(isPartial: false);

        Assert.Equal(2, frames.Count);
        Assert.Equal(2, frames[1].FrameNumber);
        Assert.Equal(TimeSpan.Zero, frames[1].Record);
        AcceptanceClocks.AssertMs(1, frames[1].Paint);
        AcceptanceClocks.AssertMs(4, frames[1].Present);
        Assert.Equal(8, clock.Reads);
    }

    [Fact(DisplayName = "A2: with no subscriber nothing reads the timestamp source and nothing is raised")]
    public void a2_no_subscriber_reads_no_timestamp()
    {
        // A second window with a subscriber keeps the process-wide count above zero, which is the harder case.
        var watched = new Window();
        var watchedFrames = new List<FrameTimings>();
        using var watchedSubscription = Subscribe(watched, watchedFrames.Add);

        var window = new Window();
        var child = new PlainContainer();
        window.Add(child);
        var clock = new SteppingAcceptanceClock(3);
        window.FrameTimer.Clock = clock.Read;

        window.ArrangeForHostTest(800, 600);
        child.PerformLayout();
        window.Add(new Panel());
        using (FrameTimer.EnterLayout(window.FrameTimer)) { }
        window.TimeFrameForTest(isPartial: false);
        window.TimeFrameForTest(isPartial: true);

        Assert.Equal(0, clock.Reads);

        // A subscriber that left again puts the window back to the same state.
        var frames = new List<FrameTimings>();
        window.FrameTimed += frames.Add;
        window.FrameTimed -= frames.Add;
        int readsBefore = clock.Reads;
        child.PerformLayout();
        window.TimeFrameForTest(isPartial: false);

        Assert.Equal(readsBefore, clock.Reads);
        Assert.Empty(frames);
        Assert.Empty(watchedFrames);
    }

    [Fact(DisplayName = "A3: a layout pass inside another adds nothing of its own")]
    public void a3_nested_pass_adds_nothing()
    {
        var window = new Window();
        var clock = new SteppingAcceptanceClock(10);
        window.FrameTimer.Clock = clock.Read;
        var frames = new List<FrameTimings>();
        using var subscription = Subscribe(window, frames.Add);

        using (FrameTimer.EnterLayout(window.FrameTimer))
        {
            using (FrameTimer.EnterLayout(window.FrameTimer)) { }
            using (FrameTimer.EnterLayout(window.FrameTimer))
            {
                using (FrameTimer.EnterLayout(window.FrameTimer)) { }
            }
        }

        // The outermost pass was read at 10 ms and 20 ms; no nested pass read the clock.
        Assert.Equal(2, clock.Reads);
        window.TimeFrameForTest(isPartial: false);

        var frame = Assert.Single(frames);
        AcceptanceClocks.AssertMs(10, frame.Layout);
        Assert.Equal(1, frame.LayoutPasses);
    }

    [Fact(DisplayName = "A4: three outermost passes give one frame with their sum, the next frame has none")]
    public void a4_three_passes_then_a_frame()
    {
        var window = new Window();
        // Passes: 0..5, 10..22, 30..33 (5 + 12 + 3 = 20 ms), then a frame, then a frame.
        var clock = new ScriptedAcceptanceClock(0, 5, 10, 22, 30, 33, 100, 101, 102, 200, 201, 202);
        window.FrameTimer.Clock = clock.Read;
        var frames = new List<FrameTimings>();
        using var subscription = Subscribe(window, frames.Add);

        using (FrameTimer.EnterLayout(window.FrameTimer)) { }
        using (FrameTimer.EnterLayout(window.FrameTimer)) { }
        using (FrameTimer.EnterLayout(window.FrameTimer)) { }
        window.TimeFrameForTest(isPartial: false);

        var first = Assert.Single(frames);
        Assert.Equal(3, first.LayoutPasses);
        AcceptanceClocks.AssertMs(20, first.Layout);

        window.TimeFrameForTest(isPartial: false);

        Assert.Equal(2, frames.Count);
        Assert.Equal(TimeSpan.Zero, frames[1].Layout);
        Assert.Equal(0, frames[1].LayoutPasses);
    }

    [Fact(DisplayName = "A4: three container layout passes on a window's child are counted as three")]
    public void a4_container_layout_passes_are_counted()
    {
        var window = new Window();
        var child = new PlainContainer();
        window.Add(child);
        window.ArrangeForHostTest(800, 600);
        var clock = new SteppingAcceptanceClock(4);
        window.FrameTimer.Clock = clock.Read;
        var frames = new List<FrameTimings>();
        using var subscription = Subscribe(window, frames.Add);

        child.PerformLayout();
        child.PerformLayout();
        child.PerformLayout();
        window.TimeFrameForTest(isPartial: false);

        var frame = Assert.Single(frames);
        Assert.Equal(3, frame.LayoutPasses);
        // Each pass is one read at its start and one at its end: 4 ms apiece.
        AcceptanceClocks.AssertMs(12, frame.Layout);
    }

    [Fact(DisplayName = "A5: a frame reports whether it repainted a region or the whole client area")]
    public void a5_partial_and_whole_frames()
    {
        var window = new Window();
        window.FrameTimer.Clock = new SteppingAcceptanceClock(1).Read;
        var frames = new List<FrameTimings>();
        using var subscription = Subscribe(window, frames.Add);

        window.TimeFrameForTest(isPartial: true);
        window.TimeFrameForTest(isPartial: false);

        Assert.Equal(2, frames.Count);
        Assert.True(frames[0].IsPartial);
        Assert.False(frames[1].IsPartial);
    }

    [Fact(DisplayName = "A7: a subscriber added late counts only the passes that began after it subscribed")]
    public void a7_late_subscriber_counts_only_later_passes()
    {
        var window = new Window();
        var clock = new SteppingAcceptanceClock(10);
        window.FrameTimer.Clock = clock.Read;

        // Two passes before there is a subscriber, and one that is still open when the subscriber arrives.
        window.ArrangeForHostTest(800, 600);
        using (FrameTimer.EnterLayout(window.FrameTimer)) { }
        var frames = new List<FrameTimings>();
        Unsubscribe subscription;
        var openPass = FrameTimer.EnterLayout(window.FrameTimer);
        try
        {
            subscription = Subscribe(window, frames.Add);
        }
        finally
        {
            openPass.Dispose();
        }

        using (subscription)
        {
            window.TimeFrameForTest(isPartial: false);

            var first = Assert.Single(frames);
            Assert.Equal(TimeSpan.Zero, first.Layout);
            Assert.Equal(0, first.LayoutPasses);

            using (FrameTimer.EnterLayout(window.FrameTimer)) { }
            window.TimeFrameForTest(isPartial: false);

            Assert.Equal(1, frames[1].LayoutPasses);
            AcceptanceClocks.AssertMs(10, frames[1].Layout);
        }
    }
}

[Collection("ThemeManager")]
public sealed class FixedScenesAcceptanceTests
{
    public FixedScenesAcceptanceTests() => ThemeManager.Initialize();

    private static IEnumerable<Control> Descendants(Control root)
    {
        yield return root;
        if (root is not ContainerControl container)
            yield break;
        foreach (Control child in container.Children)
        {
            foreach (Control descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static BuiltScene Build(string id) => SceneCatalog.All.Single(scene => scene.Id == id).Build();

    [Fact(DisplayName = "A8: --list prints the five scene ids and exits 0 without a window")]
    public void a8_list_prints_the_five_scenes()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        bool started = false;

        int code = ScenesProgram.Run(
            ["--list"],
            output,
            error,
            _ =>
            {
                started = true;
                return 1;
            }
        );

        Assert.Equal(0, code);
        Assert.False(started);
        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["cards-50", "list-scroll", "animation", "code-edit-10mb", "grid-sort-100k"], lines);
    }

    [Fact(DisplayName = "A9: cards-50 holds 50 cards and at least 1,400 controls")]
    public void a9_cards_scene_contents()
    {
        var all = Descendants(Build("cards-50").Root).ToList();
        Assert.Equal(50, all.Count(control => control is Card));
        Assert.True(all.Count >= 1400, $"cards-50 holds {all.Count} controls");
    }

    [Theory(DisplayName = "A9: building a scene twice gives the same control count and data")]
    [InlineData("cards-50")]
    [InlineData("list-scroll")]
    [InlineData("animation")]
    public void a9_light_scenes_build_the_same_twice(string id)
    {
        var first = Descendants(Build(id).Root).ToList();
        var second = Descendants(Build(id).Root).ToList();
        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first.OfType<Label>().Select(label => label.Text), second.OfType<Label>().Select(label => label.Text));
    }

    [Fact(DisplayName = "A9: code-edit-10mb holds a document of 10,485,760 characters")]
    public void a9_code_edit_scene_holds_the_document()
    {
        var editor = Assert.IsType<CodeDisplay>(Build("code-edit-10mb").Root, exactMatch: false);
        Assert.Equal(10_485_760, editor.Code.Length);
    }

    [Fact(DisplayName = "A9: grid-sort-100k holds 100,000 rows and six columns")]
    public void a9_grid_scene_holds_the_rows()
    {
        var grid = Assert.IsType<DataGrid>(Build("grid-sort-100k").Root, exactMatch: false);
        Assert.Equal(100_000, grid.ItemsSource!.Count);
        Assert.Equal(6, grid.Columns.Count);
    }

    [Fact(DisplayName = "A9: the generated data of the heavy scenes is the same twice")]
    public void a9_generated_data_is_the_same_twice()
    {
        string source = SceneData.Source();
        Assert.Equal(10_485_760, source.Length);
        Assert.True(source.AsSpan().SequenceEqual(SceneData.Source()));
        var rows = SceneData.Rows();
        Assert.Equal(100_000, rows.Count);
        Assert.Equal(rows, SceneData.Rows());
    }

    [Fact(DisplayName = "A10: list-scroll is a ScrollViewer over 2,000 rows that are not virtualized")]
    public void a10_list_scroll_shape()
    {
        var built = Build("list-scroll");
        Assert.IsType<ScrollViewer>(built.Root, exactMatch: false);

        var list = Descendants(built.Root).OfType<ContainerControl>().First(container => container.Children.Count >= 1000);
        Assert.Equal(2000, list.Children.Count);
        Assert.All(list.Children, row => Assert.NotNull(row));
    }

    [Fact(DisplayName = "A10: the step of list-scroll scrolls 120 pixels")]
    public void a10_list_scroll_step()
    {
        var built = Build("list-scroll");
        var window = new Window();
        window.Add(built.Root);
        window.ArrangeForHostTest(960, 640);
        var viewer = (ScrollViewer)built.Root;
        Assert.Equal(0, viewer.ScrollY);

        built.Step(0);

        Assert.Equal(120, viewer.ScrollY);
    }

    [Fact(DisplayName = "A11: the runner's statistics")]
    public void a11_statistics()
    {
        double[] ten = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        Assert.Equal(5.5, SceneStatistics.Median(ten));
        Assert.Equal(1, SceneStatistics.Percentile(ten, 10));
        Assert.Equal(9, SceneStatistics.Percentile(ten, 90));

        double[] five = [1, 2, 3, 4, 5];
        Assert.Equal(3, SceneStatistics.Median(five));
        Assert.Equal(1, SceneStatistics.Percentile(five, 10));
        Assert.Equal(5, SceneStatistics.Percentile(five, 90));

        double[] shuffled = [9, 3, 7, 1, 10, 5, 2, 8, 4, 6];
        Assert.Equal(5.5, SceneStatistics.Median(shuffled));
        Assert.Equal(9, SceneStatistics.Percentile(shuffled, 90));
    }

    [Theory(DisplayName = "A12: a bad argument exits 2 naming it, before any window")]
    [InlineData("--scene", "no-such-scene", "no-such-scene")]
    [InlineData("--frames", "0", "--frames")]
    [InlineData("--frames", "x", "--frames")]
    [InlineData("--bogus", "", "--bogus")]
    public void a12_bad_arguments_exit_2(string option, string value, string named)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        bool started = false;
        string[] args = value.Length == 0 ? [option] : [option, value];

        int code = ScenesProgram.Run(
            args,
            output,
            error,
            _ =>
            {
                started = true;
                return 0;
            }
        );

        Assert.Equal(2, code);
        Assert.False(started);
        Assert.Contains(named, error.ToString() + output.ToString());
    }

    [Fact(DisplayName = "A12: an unknown scene among valid ones, and a unknown option after valid ones, still exit 2")]
    public void a12_bad_argument_among_good_ones()
    {
        foreach (
            string[] args in new[] { new[] { "--scene", "cards-50,nope", "--frames", "3" }, new[] { "--frames", "3", "--wat" } }
        )
        {
            bool started = false;
            int code = ScenesProgram.Run(
                args,
                new StringWriter(),
                new StringWriter(),
                _ =>
                {
                    started = true;
                    return 0;
                }
            );
            Assert.Equal(2, code);
            Assert.False(started);
        }
    }

    private static FrameTimings Frame(long number, double layout, int passes, double paint, double present, bool partial) =>
        new(
            number,
            TimeSpan.FromMilliseconds(layout),
            passes,
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(paint),
            TimeSpan.FromMilliseconds(present),
            partial
        );

    private static JsonElement Member(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }

        throw new Xunit.Sdk.XunitException(
            $"no member '{name}' in {element.GetRawText()[..Math.Min(200, element.GetRawText().Length)]}"
        );
    }

    private static JsonElement MemberContaining(JsonElement element, string fragment)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }

        throw new Xunit.Sdk.XunitException($"no member containing '{fragment}'");
    }

    [Fact(DisplayName = "A13: the JSON report holds the header and every counter's statistics and reads back equal")]
    public void a13_json_report_round_trip()
    {
        FrameTimings[] frames =
        [
            Frame(1, layout: 1, passes: 1, paint: 4, present: 7, partial: true),
            Frame(2, layout: 2, passes: 2, paint: 5, present: 8, partial: false),
            Frame(3, layout: 3, passes: 3, paint: 6, present: 9, partial: true),
        ];
        TimeSpan[] actions = [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(30)];
        var scene = SceneResult.FromFrames("cards-50", 1852, 30, frames, actions);
        var header = new ReportHeader("nativeaot", "box-7", "abc123", 960, 640, 1.5, "Windows 11", "CPU", 8, false);
        var report = new SceneReport(1, header, [scene]);
        string path = Path.Combine(Path.GetTempPath(), $"scenes-acceptance-{Guid.NewGuid():N}.json");
        try
        {
            ReportJson.Write(path, report);

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            Assert.Equal(1, Member(root, "schema").GetInt32());
            Assert.Equal("nativeaot", Member(root, "build").GetString());
            Assert.Equal("box-7", Member(root, "machine").GetString());
            Assert.Equal("abc123", Member(root, "commit").GetString());
            Assert.Equal(960, MemberContaining(root, "width").GetInt32());
            Assert.Equal(640, MemberContaining(root, "height").GetInt32());
            Assert.Equal(1.5, Member(root, "scale").GetDouble());

            var scenes = Member(root, "scenes");
            var written = Assert.Single(scenes.EnumerateArray());
            Assert.Equal("cards-50", Member(written, "id").GetString());
            Assert.Equal(3, Member(written, "frames").GetInt32());
            Assert.Equal(30, Member(written, "warmup").GetInt32());
            Assert.Equal(1852, Member(written, "controls").GetInt32());

            // layout 1,2,3; record 0; paint 4,5,6; present 7,8,9; frame 12,15,18; action 10,20,30.
            (string Name, double Median, double P10, double P90)[] expected =
            [
                ("layout", 2, 1, 3),
                ("record", 0, 0, 0),
                ("paint", 5, 4, 6),
                ("present", 8, 7, 9),
                ("frame", 15, 12, 18),
                ("action", 20, 10, 30),
            ];
            foreach (var (name, median, p10, p90) in expected)
            {
                var counter = Member(written, name);
                Assert.Equal(median, Member(counter, "median").GetDouble());
                Assert.Equal(p10, Member(counter, "p10").GetDouble());
                Assert.Equal(p90, Member(counter, "p90").GetDouble());
            }

            var read = ReportJson.Read(path);
            Assert.Equal(report.Schema, read.Schema);
            Assert.Equal(report.Header, read.Header);
            var readScene = Assert.Single(read.Scenes);
            Assert.Equal(scene, readScene);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class FakeHost((int Width, int Height) client, Func<int, bool> raisesTimings) : ISceneHost
    {
        private long _frameNumber;
        private int _mounted;

        public (int Width, int Height) LogicalClientSize => client;

        public List<string> Log { get; } = [];

        public void Mount(Control root)
        {
            _mounted++;
            Log.Add("mount");
        }

        public void Unmount() => Log.Add("unmount");

        public void Advance(TimeSpan duration) { }

        public FrameTimings? Paint()
        {
            if (!raisesTimings(_mounted))
                return null;
            return new FrameTimings(
                ++_frameNumber,
                TimeSpan.FromMilliseconds(1),
                1,
                TimeSpan.Zero,
                TimeSpan.FromMilliseconds(2),
                TimeSpan.FromMilliseconds(3),
                false
            );
        }
    }

    private static SceneDefinition[] TwoScenes() =>
        [
            new SceneDefinition("first-scene", 4, () => new BuiltScene(new Panel(), _ => { })),
            new SceneDefinition("second-scene", 4, () => new BuiltScene(new Panel(), _ => { })),
        ];

    private static ReportHeader Header() => new("nativeaot", "box", "abc", 960, 640, 1, "Windows", "CPU", 4, false);

    [Fact(DisplayName = "A23: a client area that is not 960 by 640 fails every scene by name with no figures, exit 1")]
    public void a23_wrong_client_area_fails_the_scenes()
    {
        string path = Path.Combine(Path.GetTempPath(), $"scenes-acceptance-{Guid.NewGuid():N}.json");
        try
        {
            var output = new StringWriter();
            var host = new FakeHost((900, 600), _ => true);

            int code = SceneRunner.Run(
                host,
                TwoScenes(),
                new RunOptions(null, 1, path, TimeSpan.FromSeconds(300)),
                Header(),
                output
            );

            Assert.Equal(1, code);
            string text = output.ToString();
            var failed = text.Split('\n').Where(line => line.Contains("FAILED", StringComparison.Ordinal)).ToArray();
            Assert.Equal(2, failed.Length);
            Assert.Contains("first-scene", failed[0]);
            Assert.Contains("second-scene", failed[1]);
            Assert.All(failed, line => Assert.DoesNotContain("layout=", line));

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var scenes = Member(document.RootElement, "scenes").EnumerateArray().ToArray();
            Assert.Equal(2, scenes.Length);
            Assert.All(scenes, scene => Assert.True(Member(scene, "failed").GetBoolean()));
            Assert.All(scenes, scene => Assert.Equal(JsonValueKind.Null, Member(scene, "layout").ValueKind));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact(DisplayName = "A23: a frame with no FrameTimings fails its scene by name, the next scene still reports, exit 1")]
    public void a23_missing_timings_fail_one_scene_and_the_rest_report()
    {
        string path = Path.Combine(Path.GetTempPath(), $"scenes-acceptance-{Guid.NewGuid():N}.json");
        try
        {
            var output = new StringWriter();
            // The first scene mounted gets no FrameTimings; the second gets them.
            var host = new FakeHost((960, 640), mounted => mounted != 1);

            int code = SceneRunner.Run(
                host,
                TwoScenes(),
                new RunOptions(null, 1, path, TimeSpan.FromSeconds(300)),
                Header(),
                output
            );

            Assert.Equal(1, code);
            string[] lines = output.ToString().Split('\n');
            string failed = Assert.Single(lines, line => line.Contains("FAILED", StringComparison.Ordinal));
            Assert.Contains("first-scene", failed);
            Assert.DoesNotContain("layout=", failed);
            string second = Assert.Single(lines, line => line.StartsWith("second-scene", StringComparison.Ordinal));
            Assert.Contains("layout=", second);
            Assert.DoesNotContain("FAILED second-scene", output.ToString());

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var scenes = Member(document.RootElement, "scenes").EnumerateArray().ToArray();
            Assert.Equal(2, scenes.Length);
            Assert.True(Member(scenes[0], "failed").GetBoolean());
            Assert.Equal(JsonValueKind.Null, Member(scenes[0], "frame").ValueKind);
            Assert.False(Member(scenes[1], "failed").GetBoolean());
            Assert.Contains("unmount", host.Log);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact(DisplayName = "A23: when every frame has FrameTimings and the client area is right, the run exits 0")]
    public void a23_a_good_run_exits_zero()
    {
        var output = new StringWriter();
        var host = new FakeHost((960, 640), _ => true);

        int code = SceneRunner.Run(host, TwoScenes(), new RunOptions(null, 1, null, TimeSpan.FromSeconds(300)), Header(), output);

        Assert.Equal(0, code);
        Assert.DoesNotContain("FAILED", output.ToString());
    }

    [Fact(DisplayName = "A24: the JIT build, started as a child process, reports build jit and the warning line")]
    public async Task a24_the_jit_build_reports_jit()
    {
        string dll = typeof(ScenesProgram).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(dll);
        start.ArgumentList.Add("--machine");
        start.ArgumentList.Add("acceptance");
        // The header is the part of a run that needs no window; this keeps the child from opening one.
        start.Environment["DARKRAISE_SCENES_HEADER_ONLY"] = "1";

        using var process = Process.Start(start)!;
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60_000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("the runner did not end within 60 seconds");
        }

        string output = await outputTask;
        Assert.True(process.ExitCode == 0, $"exit {process.ExitCode}; stderr: {await errorTask}");
        string[] lines = output.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Contains("build: jit", lines);
        Assert.Contains("figures from a JIT build do not count", lines);
    }
}

[Collection("ThemeManager")]
public sealed class MotionOverrideAcceptanceTests : IDisposable
{
    public MotionOverrideAcceptanceTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        MotionSettings.Override = null;
        MotionSettings.AnimationsEnabledForTests = true;
        MotionSettings.InvalidateCacheForTests();
    }

    // The test assembly pins a seam that stands in for the system, and the seam is read before the override. To see the
    // override against "the system", the system's value is cached through the seam and the seam is then removed.
    private static void SystemSays(bool enabled)
    {
        MotionSettings.Override = null;
        MotionSettings.AnimationsEnabledForTests = enabled;
        MotionSettings.InvalidateCacheForTests();
        Assert.Equal(enabled, MotionSettings.AnimationsEnabled);
        MotionSettings.AnimationsEnabledForTests = null;
    }

    [Theory(DisplayName = "A19: the override wins over the system setting and null follows it again")]
    [InlineData(true)]
    [InlineData(false)]
    public void a19_override_wins_and_null_follows_the_system(bool system)
    {
        SystemSays(system);
        Assert.Equal(system, MotionSettings.AnimationsEnabled);

        MotionSettings.Override = true;
        Assert.True(MotionSettings.AnimationsEnabled);

        MotionSettings.Override = false;
        Assert.False(MotionSettings.AnimationsEnabled);

        MotionSettings.Override = true;
        MotionSettings.Override = null;
        Assert.Equal(system, MotionSettings.AnimationsEnabled);
    }

    [Fact(DisplayName = "A19: a change of the effective value raises Changed once")]
    public void a19_changed_is_raised_once_per_change()
    {
        SystemSays(false);
        int raised = 0;
        void OnChanged() => raised++;
        MotionSettings.Changed += OnChanged;
        try
        {
            MotionSettings.Override = true; // false -> true
            Assert.Equal(1, raised);

            MotionSettings.Override = true; // no change
            Assert.Equal(1, raised);

            MotionSettings.Override = false; // true -> false
            Assert.Equal(2, raised);

            MotionSettings.Override = null; // false -> the system's false: no change
            Assert.Equal(2, raised);

            MotionSettings.Override = true; // false -> true
            Assert.Equal(3, raised);

            MotionSettings.Override = null; // true -> the system's false
            Assert.Equal(4, raised);
        }
        finally
        {
            MotionSettings.Changed -= OnChanged;
        }
    }

    [Fact(DisplayName = "A19: Refresh raises nothing while the override is set")]
    public void a19_refresh_raises_nothing_under_an_override()
    {
        SystemSays(false);
        MotionSettings.Override = true;
        int raised = 0;
        void OnChanged() => raised++;
        MotionSettings.Changed += OnChanged;
        try
        {
            // Whatever the system reports now, the effective value is the override's.
            MotionSettings.Refresh();
            MotionSettings.Refresh();

            Assert.Equal(0, raised);
            Assert.True(MotionSettings.AnimationsEnabled);
        }
        finally
        {
            MotionSettings.Changed -= OnChanged;
        }
    }
}

public sealed class FrameCountersDocumentationAcceptanceTests
{
    private static string RepositoryRoot([CallerFilePath] string path = "")
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(path)!);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Darkraise Framework.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;

    private static Dictionary<string, XElement> DocumentedMembers()
    {
        string xml = Path.ChangeExtension(typeof(Darkraise.Win32UI.Controls.Window).Assembly.Location, ".xml");
        Assert.True(File.Exists(xml), $"{xml} does not exist: the documentation file is not generated");
        return XDocument
            .Load(xml)
            .Descendants("member")
            .ToDictionary(member => (string)member.Attribute("name")!, member => member);
    }

    private static bool HasDocumentation(XElement member)
    {
        if (member.Element("inheritdoc") is not null)
            return true;
        return !string.IsNullOrWhiteSpace(member.Element("summary")?.Value);
    }

    [Fact(DisplayName = "A20: every public type and member the epic adds has an XML documentation comment")]
    public void a20_added_public_api_is_documented()
    {
        var members = DocumentedMembers();
        string[] ids =
        [
            "T:Darkraise.Win32UI.Diagnostics.FrameTimings",
            "P:Darkraise.Win32UI.Diagnostics.FrameTimings.FrameNumber",
            "P:Darkraise.Win32UI.Diagnostics.FrameTimings.Layout",
            "P:Darkraise.Win32UI.Diagnostics.FrameTimings.LayoutPasses",
            "P:Darkraise.Win32UI.Diagnostics.FrameTimings.Record",
            "P:Darkraise.Win32UI.Diagnostics.FrameTimings.Paint",
            "P:Darkraise.Win32UI.Diagnostics.FrameTimings.Present",
            "P:Darkraise.Win32UI.Diagnostics.FrameTimings.IsPartial",
            "E:Darkraise.Win32UI.Controls.Window.FrameTimed",
            "P:Darkraise.Win32UI.Theming.MotionSettings.Override",
        ];
        foreach (string id in ids)
        {
            Assert.True(members.ContainsKey(id), $"{id} has no entry in the documentation file");
            Assert.True(HasDocumentation(members[id]), $"{id} has an empty documentation comment");
        }

        // Every public member of the new type that the compiler did not synthesize.
        var type = typeof(FrameTimings);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (property.Name == "EqualityContract")
                continue;
            string id = $"P:{type.FullName}.{property.Name}";
            Assert.True(members.TryGetValue(id, out var member) && HasDocumentation(member), $"{id} is not documented");
        }
    }

    [Fact(DisplayName = "A21: the README's Frame timings sample equals the test body between the markers")]
    public void a21_readme_sample_equals_the_test_body()
    {
        string readme = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Darkraise.Win32UI", "README.md"));
        int heading = readme.IndexOf("## Frame timings", StringComparison.Ordinal);
        Assert.True(heading >= 0, "the README has no 'Frame timings' section");
        int next = readme.IndexOf("\n## ", heading + 5, StringComparison.Ordinal);
        string section = next < 0 ? readme[heading..] : readme[heading..next];
        int open = section.IndexOf("```csharp", StringComparison.Ordinal);
        Assert.True(open >= 0, "the section holds no C# sample");
        int bodyStart = section.IndexOf('\n', open) + 1;
        int close = section.IndexOf("```", bodyStart, StringComparison.Ordinal);
        string sample = Dedent(section[bodyStart..close]);

        string[] lines = File.ReadAllLines(ThisFile());
        int begin = Array.FindIndex(lines, line => line.Trim() == "// README:frame-timings");
        int end = Array.FindIndex(lines, begin + 1, line => line.Trim() == "// README:end");
        Assert.True(begin >= 0 && end > begin, "the markers are missing from this file");
        string body = Dedent(string.Join('\n', lines[(begin + 1)..end]));

        Assert.Equal(body, sample);

        // The body is real code: it ran against a window with the public API.
        SampleBody(new Darkraise.Win32UI.Controls.Window());
    }

    private static void SampleBody(Darkraise.Win32UI.Controls.Window window)
    {
        // README:frame-timings
        var frames = new List<FrameTimings>();
        window.FrameTimed += frames.Add;

        if (frames.Count > 0)
        {
            FrameTimings last = frames[^1];
            Console.WriteLine($"layout {last.Layout.TotalMilliseconds} ms, paint {last.Paint.TotalMilliseconds} ms");
            Console.WriteLine($"present {last.Present.TotalMilliseconds} ms");
        }
        // README:end
        window.FrameTimed -= frames.Add;
    }

    private static string Dedent(string text)
    {
        string[] lines = text.Replace("\r\n", "\n").Split('\n').Select(line => line.TrimEnd()).ToArray();
        int indent = lines
            .Where(line => line.Length > 0)
            .Select(line => line.Length - line.TrimStart().Length)
            .DefaultIfEmpty(0)
            .Min();
        return string.Join('\n', lines.Select(line => line.Length >= indent ? line[indent..] : line)).Trim('\n');
    }

    [Fact(DisplayName = "A22: the runner references Darkraise and Darkraise.Win32UI only, and Win32UI grants it no internals")]
    public void a22_the_runner_references_only_the_framework()
    {
        string project = Path.Combine(RepositoryRoot(), "tests", "Darkraise.Win32UI.Scenes", "Darkraise.Win32UI.Scenes.csproj");
        var document = XDocument.Load(project);

        var references = document
            .Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!))
            .Order()
            .ToArray();
        Assert.Equal(["Darkraise", "Darkraise.Win32UI"], references);
        Assert.Empty(document.Descendants("PackageReference"));
        Assert.Empty(document.Descendants("Reference"));

        var grants = typeof(Darkraise.Win32UI.Controls.Window)
            .Assembly.GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName.Split(',')[0])
            .ToArray();
        string runnerName = typeof(ScenesProgram).Assembly.GetName().Name!;
        Assert.DoesNotContain(runnerName, grants);
        Assert.DoesNotContain("Darkraise.Win32UI.Scenes", grants);
        Assert.DoesNotContain("win32ui-scenes", grants);

        var sourceGrants = Directory
            .EnumerateFiles(Path.Combine(RepositoryRoot(), "src", "Darkraise.Win32UI"), "*.*", SearchOption.AllDirectories)
            .Where(file =>
                !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
            )
            .Where(file =>
                file.EndsWith(".cs", StringComparison.Ordinal)
                || file.EndsWith(".csproj", StringComparison.Ordinal)
                || file.EndsWith(".props", StringComparison.Ordinal)
            )
            .SelectMany(File.ReadLines)
            .Where(line => line.Contains("InternalsVisibleTo", StringComparison.Ordinal))
            .ToArray();
        Assert.DoesNotContain(sourceGrants, line => line.Contains("Scenes", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPublicOrProtected(SyntaxTokenList modifiers) =>
        modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PublicKeyword) || modifier.IsKind(SyntaxKind.ProtectedKeyword));

    private static bool IsExternallyVisible(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case InterfaceDeclarationSyntax @interface when !IsPublicOrProtected(@interface.Modifiers):
                    return false;
                case BaseTypeDeclarationSyntax type when !IsPublicOrProtected(type.Modifiers):
                    return false;
                case DelegateDeclarationSyntax:
                    return false;
            }
        }

        return true;
    }

    [Fact(DisplayName = "A25: Diagnostics is under a CS1591 error rule and every public declaration in it is documented")]
    public void a25_diagnostics_is_documented_under_an_error_rule()
    {
        string folder = Path.Combine(RepositoryRoot(), "src", "Darkraise.Win32UI", "Diagnostics");

        string config = Path.Combine(folder, ".editorconfig");
        Assert.True(File.Exists(config), "the folder has no .editorconfig");
        string[] configLines = File.ReadAllLines(config).Select(line => line.Trim()).ToArray();
        Assert.Contains(configLines, line => line.StartsWith('[') && line.Contains("*.cs", StringComparison.Ordinal));
        Assert.Contains(
            configLines,
            line =>
                line.Replace(" ", "", StringComparison.Ordinal)
                    .Equals("dotnet_diagnostic.CS1591.severity=error", StringComparison.OrdinalIgnoreCase)
        );

        // The project no longer switches CS1591 off for the whole assembly.
        string project = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Darkraise.Win32UI", "Darkraise.Win32UI.csproj"));
        Assert.DoesNotContain("CS1591", project);

        var undocumented = new List<string>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            var tree = CSharpSyntaxTree.ParseText(
                File.ReadAllText(file),
                new CSharpParseOptions(documentationMode: DocumentationMode.Diagnose)
            );
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                (SyntaxTokenList Modifiers, string Name)? declared = node switch
                {
                    BaseTypeDeclarationSyntax type => (type.Modifiers, type.Identifier.Text),
                    DelegateDeclarationSyntax @delegate => (@delegate.Modifiers, @delegate.Identifier.Text),
                    MethodDeclarationSyntax method when method.ExplicitInterfaceSpecifier is null => (
                        method.Modifiers,
                        method.Identifier.Text
                    ),
                    ConstructorDeclarationSyntax constructor => (constructor.Modifiers, constructor.Identifier.Text),
                    PropertyDeclarationSyntax property when property.ExplicitInterfaceSpecifier is null => (
                        property.Modifiers,
                        property.Identifier.Text
                    ),
                    IndexerDeclarationSyntax indexer => (indexer.Modifiers, "this[]"),
                    EventDeclarationSyntax @event => (@event.Modifiers, @event.Identifier.Text),
                    EventFieldDeclarationSyntax eventField => (
                        eventField.Modifiers,
                        eventField.Declaration.Variables[0].Identifier.Text
                    ),
                    FieldDeclarationSyntax field => (field.Modifiers, field.Declaration.Variables[0].Identifier.Text),
                    OperatorDeclarationSyntax @operator => (@operator.Modifiers, @operator.OperatorToken.Text),
                    EnumMemberDeclarationSyntax member => (default, member.Identifier.Text),
                    _ => null,
                };
                if (declared is not { } found)
                    continue;

                bool isPublic =
                    node is EnumMemberDeclarationSyntax
                        ? node.Parent is EnumDeclarationSyntax enumeration && IsPublicOrProtected(enumeration.Modifiers)
                        : IsPublicOrProtected(found.Modifiers)
                            || (
                                node.Parent is InterfaceDeclarationSyntax @interface
                                && IsPublicOrProtected(@interface.Modifiers)
                                && node is not BaseTypeDeclarationSyntax
                            );
                if (!isPublic || !IsExternallyVisible(node))
                    continue;

                bool documented = node.GetLeadingTrivia()
                    .Any(trivia =>
                        trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                        || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    );
                if (!documented)
                    undocumented.Add($"{Path.GetFileName(file)}: {found.Name}");
            }
        }

        Assert.True(undocumented.Count == 0, "undocumented public declarations: " + string.Join(", ", undocumented));
        Assert.True(File.Exists(Path.Combine(folder, "CrashDump.cs")));
    }
}
