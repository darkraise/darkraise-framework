namespace Darkraise.Win32UI.Tests.Scenes;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Scenes;

public sealed class SceneRunnerTests : IDisposable
{
    private static readonly ReportHeader Header = new(
        "jit",
        "machine-1",
        "abc1234",
        960,
        640,
        1,
        "10.0.26100",
        "Test CPU",
        8,
        false
    );

    private static readonly string[] HealthySceneEvents =
    [
        "mount",
        "advance:1000",
        "advance:15",
        "advance:15",
        "advance:15",
        "unmount",
    ];

    private readonly string _jsonPath = Path.Combine(Path.GetTempPath(), $"scene-runner-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_jsonPath);

    [Fact]
    public void ObservationHasOneStepOfHistory()
    {
        var span = new StepFrames();
        span.Observe(FakeHost.Frame(1));
        span.Begin(44);
        Assert.Equal(44, span.Index);
        Assert.Null(span.End());
        span.Begin(45);
        var first = FakeHost.Frame(2);
        span.Observe(first);
        Assert.Equal(first, span.End());
        span.Observe(FakeHost.Frame(3));
        Assert.Equal(1, span.Count);
        Assert.Equal(2L, span.FirstNumber);
        span.Begin(46);
        Assert.Equal(0, span.Count);
        Assert.Null(span.FirstNumber);
        span.Observe(FakeHost.Frame(4));
        span.Observe(FakeHost.Frame(5));
        Assert.Equal(2, span.Count);
        Assert.Equal(4L, span.FirstNumber);
        Assert.Null(span.End());
    }

    [Fact]
    public void HealthyScenes_ReportAndExitZero()
    {
        var host = new FakeHost();
        var a = new CountingScene("a");
        var b = new CountingScene("b");
        var output = new StringWriter();

        int code = SceneRunner.Run(host, [a.Definition, b.Definition], Options(), Header, output);

        Assert.Equal(0, code);
        Assert.Equal([0, 1, 2], a.Steps);
        Assert.Equal([0, 1, 2], b.Steps);
        Assert.Equal([.. HealthySceneEvents, .. HealthySceneEvents], host.Events);
        Assert.Equal(new Control?[] { a.Root, b.Root }, host.Mounted);

        string[] lines = Lines(output);
        Assert.Equal("build: jit", lines[0]);
        Assert.Single(lines, line => line.StartsWith("client: ", StringComparison.Ordinal));
        Assert.Single(lines, line => line.StartsWith("a controls=1 frames=2 warmup=1 ", StringComparison.Ordinal));
        Assert.Single(lines, line => line.StartsWith("b controls=1 frames=2 warmup=1 ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("FAILED", StringComparison.Ordinal));

        var report = ReportJson.Read(_jsonPath);
        Assert.Equal(1, report.Schema);
        Assert.Equal(Header, report.Header);
        Assert.Equal(["a", "b"], report.Scenes.Select(scene => scene.Id));
        Assert.All(
            report.Scenes,
            scene =>
            {
                Assert.False(scene.Failed);
                Assert.Equal(2, scene.Frames);
                Assert.Equal(1, scene.Warmup);
                Assert.Equal(new Summary(2, 2, 2, 2, 2), scene.Paint);
            }
        );
    }

    [Theory]
    [InlineData(true, false, true, false, true)]
    [InlineData(false, true, true, false, true)]
    [InlineData(true, true, true, false, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(false, true, true, true, true)]
    [InlineData(false, false, true, true, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(false, true, false, true, false)]
    public void RealRedrawBoundary(bool early, bool during, bool success, bool strict, bool valid)
    {
        var frames = new StepFrames();
        frames.Begin(44);
        if (early)
            frames.Observe(FakeHost.Frame(45));
        int calls = 0;
        var result = frames.CompleteRedraw(
            () =>
            {
                calls++;
                if (during)
                    frames.Observe(FakeHost.Frame(early ? 46 : 45));
                return success;
            },
            strict
        );
        Assert.Equal(1, calls);
        Assert.Equal(valid, result.HasValue);
        if (valid)
            Assert.Equal(45L, result!.Value.FrameNumber);
        int count = frames.Count;
        frames.Observe(FakeHost.Frame(99));
        Assert.Equal(count, frames.Count);
    }

    [Fact]
    public void ProductionHostRejectsAnEarlyOnlyFrame()
    {
        using var window = new Window();
        int redraws = 0;
        var boundary = new WindowSceneHost(
            window,
            () =>
            {
                if (redraws++ == 0)
                    window.TimeFrameForTest(false); // settlement
                return true;
            }
        );
        var scene = new CountingScene("early");
        var host = new FakeHost
        {
            OnBegin = boundary.BeginStep,
            OnAdvance = _ =>
            {
                if (redraws == 1)
                    window.TimeFrameForTest(false);
            },
            Script = _ => boundary.Paint(),
        };
        var output = new StringWriter();
        Assert.Equal(1, SceneRunner.Run(host, [scene.Definition], Options(), Header, output));
        Assert.Equal(2, redraws);
        Assert.Equal([0], scene.Steps);
        Assert.Contains("frame 0", output.ToString(), StringComparison.Ordinal);
        AssertFailedWithoutFigures(Assert.Single(ReportJson.Read(_jsonPath).Scenes));
    }

    [Fact]
    public void RedrawExceptionClosesTheStep()
    {
        var frames = new StepFrames();
        frames.Begin(44);
        Assert.Throws<InvalidOperationException>(() =>
            frames.CompleteRedraw(() => throw new InvalidOperationException(), requireDuringRedraw: true)
        );
        frames.Observe(FakeHost.Frame(45));
        Assert.Equal(0, frames.Count);
    }

    [Theory]
    [InlineData(-1, "settling")]
    [InlineData(0, "frame 0")]
    [InlineData(1, "frame 1")]
    public void AdvanceAndRedrawInOneStepFailWithoutFigures(int duplicateAt, string location)
    {
        var frames = new StepFrames();
        var scene = new CountingScene("duplicate");
        int step = -1;
        scene.OnStep = index => step = index;
        var host = new FakeHost
        {
            OnBegin = frames.Begin,
            OnAdvance = _ =>
            {
                if (step == duplicateAt)
                    frames.Observe(FakeHost.Frame(step + 2));
            },
            Script = i =>
                frames.CompleteRedraw(
                    () =>
                    {
                        frames.Observe(FakeHost.Frame(i + 1));
                        return true;
                    },
                    requireDuringRedraw: true
                ),
        };
        var output = new StringWriter();
        Assert.Equal(1, SceneRunner.Run(host, [scene.Definition], Options(), Header, output));
        Assert.Equal(2, frames.Count);
        Assert.Equal(duplicateAt, frames.Index);
        Assert.Contains(location, output.ToString(), StringComparison.Ordinal);
        Assert.Equal(Enumerable.Range(0, duplicateAt + 1), scene.Steps);
        AssertFailedWithoutFigures(Assert.Single(ReportJson.Read(_jsonPath).Scenes));
    }

    [Theory]
    [InlineData("settle-missing", "settling")]
    [InlineData("warm-repeat", "frame 0")]
    [InlineData("warm-missing", "frame 0")]
    [InlineData("repeat", "frame 1")]
    [InlineData("double", "frame 1")]
    [InlineData("null-paint", "FrameTimings")]
    [InlineData("skipped-number", "FrameNumber")]
    [InlineData("zero-paint", "Paint")]
    [InlineData("zero-present", "Present")]
    [InlineData("nonzero-record", "Record")]
    [InlineData("step-throws", "boom")]
    [InlineData("build-throws", "no build")]
    [InlineData("pointer-settle", "settling redraw: the pointer was over the window")]
    [InlineData("pointer-measured", "frame 1: the pointer was over the window")]
    public void FailedScene_IsNamed_HasNoFigures_AndTheNextStillReports(string fault, string text)
    {
        // Paint calls of scene a: 0 settles, 1 is the warm-up frame, 2 and 3 are the measured frames.
        const int FirstMeasured = 2;
        var healthy = FakeHost.Frame(FirstMeasured + 1);
        var host = new FakeHost();
        var a = new CountingScene("a");
        var b = new CountingScene("b");
        switch (fault)
        {
            case "settle-missing":
                host.Script = i => i == 0 ? null : FakeHost.Frame(i + 1);
                break;
            case "warm-repeat":
                host.Script = i => FakeHost.Frame(i == 1 ? 1 : i + 1);
                break;
            case "warm-missing":
                host.Script = i => i == 1 ? null : FakeHost.Frame(i + 1);
                break;
            case "repeat":
                host.Script = i => FakeHost.Frame(i == FirstMeasured ? i : i + 1);
                break;
            case "double":
                host.Script = i =>
                {
                    var frames = new StepFrames();
                    frames.Begin(i);
                    frames.Observe(FakeHost.Frame(i + 1));
                    if (i == FirstMeasured)
                        frames.Observe(FakeHost.Frame(i + 2));
                    return frames.End();
                };
                break;
            case "null-paint":
                host.Script = index => index == FirstMeasured + 1 ? null : FakeHost.Frame(index + 1);
                break;
            case "skipped-number":
                host.Script = index => FakeHost.Frame(index < FirstMeasured ? index + 1 : index + 2);
                break;
            case "zero-paint":
                host.Script = index =>
                    index == FirstMeasured ? healthy with { Paint = TimeSpan.Zero } : FakeHost.Frame(index + 1);
                break;
            case "zero-present":
                host.Script = index =>
                    index == FirstMeasured ? healthy with { Present = TimeSpan.Zero } : FakeHost.Frame(index + 1);
                break;
            case "nonzero-record":
                host.Script = index =>
                    index == FirstMeasured ? healthy with { Record = TimeSpan.FromMilliseconds(1) } : FakeHost.Frame(index + 1);
                break;
            case "step-throws":
                a.OnStep = _ => throw new InvalidOperationException("boom");
                break;
            case "build-throws":
                a.OnBuild = () => throw new InvalidOperationException("no build");
                break;
            case "pointer-settle":
                host.Interference = paint => paint == 0 ? "the pointer was over the window" : null;
                break;
            case "pointer-measured":
                host.Interference = paint => paint == FirstMeasured ? "the pointer was over the window" : null;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(fault), fault, null);
        }

        var output = new StringWriter();

        int code = SceneRunner.Run(host, [a.Definition, b.Definition], Options(), Header, output);

        Assert.Equal(1, code);
        string[] lines = Lines(output);
        string failed = Assert.Single(lines, line => line.StartsWith("FAILED a: ", StringComparison.Ordinal));
        Assert.Contains(text, failed, StringComparison.Ordinal);
        Assert.DoesNotContain(lines, line => line.StartsWith("a ", StringComparison.Ordinal));
        Assert.Single(lines, line => line.StartsWith("b controls=1 frames=2 warmup=1 ", StringComparison.Ordinal));

        var report = ReportJson.Read(_jsonPath);
        Assert.Equal(["a", "b"], report.Scenes.Select(scene => scene.Id));
        AssertFailedWithoutFigures(report.Scenes[0]);
        Assert.False(report.Scenes[1].Failed);
        Assert.Equal(2, report.Scenes[1].Frames);

        if (fault == "build-throws")
        {
            Assert.Equal(new Control?[] { b.Root }, host.Mounted);
            Assert.Equal(HealthySceneEvents, host.Events);
        }
        else
        {
            Assert.Equal(new Control?[] { a.Root, b.Root }, host.Mounted);
            Assert.Equal(2, host.Events.Count(name => name == "unmount"));
            int firstUnmount = host.Events.IndexOf("unmount");
            Assert.Equal(firstUnmount + 1, host.Events.LastIndexOf("mount"));
        }
    }

    [Fact]
    public void WrongClientArea_FailsEveryScene()
    {
        var host = new FakeHost { LogicalClientSize = (800, 600) };
        var a = new CountingScene("a");
        var b = new CountingScene("b");
        var output = new StringWriter();

        int code = SceneRunner.Run(host, [a.Definition, b.Definition], Options(), Header, output);

        Assert.Equal(1, code);
        string[] lines = Lines(output);
        foreach (string id in new[] { "a", "b" })
        {
            string failed = Assert.Single(lines, line => line.StartsWith($"FAILED {id}: ", StringComparison.Ordinal));
            Assert.Contains("960 by 640", failed, StringComparison.Ordinal);
            Assert.Contains("800 by 600", failed, StringComparison.Ordinal);
        }

        Assert.Equal(0, a.Builds + b.Builds);
        Assert.Empty(host.Events);
        var report = ReportJson.Read(_jsonPath);
        Assert.Equal(2, report.Scenes.Count);
        Assert.All(report.Scenes, AssertFailedWithoutFigures);
    }

    [Fact]
    public void SceneOverItsLimit_FailsWithFramesAndSeconds()
    {
        var host = new FakeHost();
        var a = new CountingScene("a");
        var output = new StringWriter();

        int code = SceneRunner.Run(host, [a.Definition], Options() with { SceneLimit = TimeSpan.Zero }, Header, output);

        Assert.Equal(1, code);
        string failed = Assert.Single(Lines(output), line => line.StartsWith("FAILED a: ", StringComparison.Ordinal));
        Assert.Contains("0 frames", failed, StringComparison.Ordinal);
        Assert.Contains("seconds", failed, StringComparison.Ordinal);
        Assert.Empty(a.Steps);
        Assert.Equal(["mount", "advance:1000", "unmount"], host.Events);
    }

    [Fact]
    public void SceneOverItsLimitMidRun_StopsBetweenFrames()
    {
        var host = new FakeHost();
        var a = new CountingScene("a") { OnStep = _ => Thread.Sleep(250) };
        var output = new StringWriter();
        var options = Options() with { Warmup = 0, SceneLimit = TimeSpan.FromMilliseconds(100) };

        int code = SceneRunner.Run(host, [a.Definition], options, Header, output);

        Assert.Equal(1, code);
        string failed = Assert.Single(Lines(output), line => line.StartsWith("FAILED a: ", StringComparison.Ordinal));
        Assert.Contains("after 1 frames", failed, StringComparison.Ordinal);
        Assert.Equal([0], a.Steps);
    }

    [Fact]
    public void Json_IsWrittenAsEachSceneEnds()
    {
        var host = new FakeHost();
        var a = new CountingScene("a");
        var b = new CountingScene("b");
        SceneReport? seenByB = null;
        b.OnBuild = () => seenByB = ReportJson.Read(_jsonPath);

        SceneRunner.Run(host, [a.Definition, b.Definition], Options(), Header, new StringWriter());

        Assert.NotNull(seenByB);
        var only = Assert.Single(seenByB.Scenes);
        Assert.Equal("a", only.Id);
        Assert.False(only.Failed);
    }

    [Fact]
    public void FramesOption_ReplacesEveryCount()
    {
        var host = new FakeHost();
        var a = new CountingScene("a");
        var b = new CountingScene("b");
        var output = new StringWriter();

        int code = SceneRunner.Run(host, [a.Definition, b.Definition], Options() with { Frames = 5, Warmup = 0 }, Header, output);

        Assert.Equal(0, code);
        Assert.Equal([0, 1, 2, 3, 4], a.Steps);
        Assert.Equal([0, 1, 2, 3, 4], b.Steps);
        var report = ReportJson.Read(_jsonPath);
        Assert.Equal(2, report.Scenes.Count);
        Assert.All(
            report.Scenes,
            scene =>
            {
                Assert.False(scene.Failed);
                Assert.Equal(5, scene.Frames);
                Assert.Equal(0, scene.Warmup);
            }
        );
    }

    [Fact]
    public void AdvanceIsTheAction_WhenTheSceneSaysSo()
    {
        double advanceMedian = ActionMedian(actionIsAdvance: true);
        double stepMedian = ActionMedian(actionIsAdvance: false);

        Assert.True(advanceMedian >= 15, $"the action median was {advanceMedian} ms with the advance as the action");
        Assert.True(stepMedian < 15, $"the action median was {stepMedian} ms with the step as the action");
    }

    private double ActionMedian(bool actionIsAdvance)
    {
        var frameAdvance = TimeSpan.FromMilliseconds(15);
        var host = new FakeHost
        {
            OnAdvance = duration =>
            {
                if (duration == frameAdvance)
                    Thread.Sleep(20);
            },
        };
        var scene = new SceneDefinition("a", 2, () => new BuiltScene(new Panel(), _ => { }, actionIsAdvance));

        int code = SceneRunner.Run(host, [scene], Options(), Header, new StringWriter());

        Assert.Equal(0, code);
        var action = ReportJson.Read(_jsonPath).Scenes[0].Action;
        Assert.NotNull(action);
        return action.Median;
    }

    private RunOptions Options() => new(null, 1, _jsonPath, TimeSpan.FromSeconds(300));

    private static string[] Lines(StringWriter writer) =>
        writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    private static void AssertFailedWithoutFigures(SceneResult scene)
    {
        Assert.True(scene.Failed);
        Assert.Null(scene.Layout);
        Assert.Null(scene.Record);
        Assert.Null(scene.Paint);
        Assert.Null(scene.Present);
        Assert.Null(scene.Frame);
        Assert.Null(scene.Action);
        Assert.Null(scene.LayoutShare);
    }

    private sealed class CountingScene
    {
        internal CountingScene(string id) => Definition = new SceneDefinition(id, 2, Build);

        internal SceneDefinition Definition { get; }

        internal Panel? Root { get; private set; }

        internal int Builds { get; private set; }

        internal List<int> Steps { get; } = [];

        internal Action? OnBuild { get; set; }

        internal Action<int>? OnStep { get; set; }

        private BuiltScene Build()
        {
            Builds++;
            OnBuild?.Invoke();
            Root = new Panel();
            return new BuiltScene(
                Root,
                index =>
                {
                    Steps.Add(index);
                    OnStep?.Invoke(index);
                }
            );
        }
    }

    private sealed class FakeHost : ISceneHost
    {
        private int _paints;

        public (int Width, int Height) LogicalClientSize { get; set; } = (960, 640);

        internal List<string> Events { get; } = [];

        internal List<Control> Mounted { get; } = [];

        internal Func<int, FrameTimings?>? Script { get; set; }

        internal Action<TimeSpan>? OnAdvance { get; set; }

        internal Action<int>? OnBegin { get; init; }

        // Keyed by the index of the paint just made.
        internal Func<int, string?>? Interference { get; set; }

        public void BeginStep(int index) => OnBegin?.Invoke(index);

        string? ISceneHost.Interference() => Interference?.Invoke(_paints - 1);

        internal static FrameTimings Frame(int number) =>
            new(
                number,
                TimeSpan.FromMilliseconds(1),
                1,
                TimeSpan.Zero,
                TimeSpan.FromMilliseconds(2),
                TimeSpan.FromMilliseconds(1),
                false
            );

        public void Mount(Control root)
        {
            Events.Add("mount");
            Mounted.Add(root);
        }

        public void Unmount() => Events.Add("unmount");

        public void Advance(TimeSpan duration)
        {
            Events.Add(FormattableString.Invariant($"advance:{duration.TotalMilliseconds}"));
            OnAdvance?.Invoke(duration);
        }

        public FrameTimings? Paint()
        {
            int index = _paints++;
            return Script is null ? Frame(index + 1) : Script(index);
        }
    }
}
