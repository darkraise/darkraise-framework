namespace Darkraise.Win32UI.Tests.Scenes;

using System.Text.Json;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Scenes;

public class SceneReportTests
{
    private static readonly ReportHeader Header = new(
        "jit",
        "machine-1",
        "abc1234",
        960,
        640,
        1.25,
        "10.0.26100",
        "Test CPU",
        8,
        false
    );

    private static SceneResult Reported(string id)
    {
        static TimeSpan Ms(double value) => TimeSpan.FromMilliseconds(value);
        FrameTimings[] frames =
        [
            new(1, Ms(1), 1, TimeSpan.Zero, Ms(4), Ms(1), true),
            new(2, Ms(2), 1, TimeSpan.Zero, Ms(5), Ms(1), true),
            new(3, Ms(3), 2, TimeSpan.Zero, Ms(6), Ms(1), false),
        ];
        return SceneResult.FromFrames(id, 10, 30, frames, [Ms(2), Ms(2), Ms(4)]);
    }

    [Fact]
    public void FromFrames_SummarisesInMilliseconds()
    {
        var result = Reported("cards-50");

        Assert.Equal("cards-50", result.Id);
        Assert.False(result.Failed);
        Assert.Null(result.Error);
        Assert.Equal(10, result.Controls);
        Assert.Equal(3, result.Frames);
        Assert.Equal(30, result.Warmup);
        Assert.Equal(new Summary(2, 1, 3, 3, 3), result.Layout);
        Assert.Equal(new Summary(5, 4, 6, 6, 6), result.Paint);
        Assert.Equal(new Summary(1, 1, 1, 1, 1), result.Present);
        Assert.Equal(new Summary(0, 0, 0, 0, 0), result.Record);
        Assert.Equal(new Summary(8, 6, 10, 10, 10), result.Frame);
        Assert.Equal(new Summary(2, 2, 4, 4, 4), result.Action);
        Assert.Equal(1, result.LayoutPasses);
        Assert.Equal(0.667, result.PartialShare);
        Assert.Equal(0.75, result.LayoutShare);

        Assert.Null(Reported("animation").LayoutShare);
    }

    [Fact]
    public void Json_HoldsTheSchema_AndReadsBack()
    {
        var report = new SceneReport(1, Header, [Reported("cards-50"), SceneResult.Failure("list-scroll", "boom")]);
        string path = Path.Combine(Path.GetTempPath(), $"scene-report-{Guid.NewGuid():N}.json");
        try
        {
            ReportJson.Write(path, report);

            using (var document = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var root = document.RootElement;
                Assert.Equal(JsonValueKind.Number, root.GetProperty("schema").ValueKind);
                Assert.Equal(1, root.GetProperty("schema").GetInt32());
                Assert.Equal("jit", root.GetProperty("build").GetString());
                Assert.Equal("machine-1", root.GetProperty("machine").GetString());
                Assert.Equal("abc1234", root.GetProperty("commit").GetString());
                Assert.Equal(960, root.GetProperty("clientWidth").GetInt32());
                Assert.Equal(640, root.GetProperty("clientHeight").GetInt32());
                Assert.Equal(1.25, root.GetProperty("scale").GetDouble());

                var scenes = root.GetProperty("scenes");
                Assert.Equal(2, scenes.GetArrayLength());
                var first = scenes[0];
                Assert.Equal(3, first.GetProperty("frames").GetInt32());
                Assert.Equal(30, first.GetProperty("warmup").GetInt32());
                Assert.Equal(10, first.GetProperty("controls").GetInt32());
                foreach (string counter in new[] { "layout", "record", "paint", "present", "frame", "action" })
                {
                    var summary = first.GetProperty(counter);
                    foreach (string figure in new[] { "median", "p10", "p90", "p95", "p99" })
                        Assert.Equal(JsonValueKind.Number, summary.GetProperty(figure).ValueKind);
                }

                Assert.Equal(8, first.GetProperty("frame").GetProperty("median").GetDouble());
                var second = scenes[1];
                Assert.True(second.GetProperty("failed").GetBoolean());
                Assert.Equal("boom", second.GetProperty("error").GetString());
                Assert.Equal(JsonValueKind.Null, second.GetProperty("layout").ValueKind);
            }

            var read = ReportJson.Read(path);
            Assert.Equal(1, read.Schema);
            Assert.Equal(Header, read.Header);
            Assert.Equal(report.Scenes.Count, read.Scenes.Count);
            for (int index = 0; index < report.Scenes.Count; index++)
                Assert.Equal(report.Scenes[index], read.Scenes[index]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TailsUseNearestRankOnTheMeasuredFrames()
    {
        var stats = Summary.Of(Enumerable.Range(1, 100).Reverse().Select(i => (double)i).ToArray());
        var json = JsonSerializer.SerializeToElement(stats, ReportJsonContext.Default.Summary);
        Assert.True(json.TryGetProperty("p95", out var p95));
        Assert.Equal(95, p95.GetDouble());
        Assert.Equal(99, json.GetProperty("p99").GetDouble());
    }

    [Fact]
    public void Text_PrintsTheHeaderAndTheRows()
    {
        var jit = Lines(writer => ReportTable.WriteHeader(writer, Header, withWindow: false));
        Assert.Equal(
            [
                "build: jit",
                "figures from a JIT build do not count",
                "machine: machine-1",
                "commit: abc1234",
                "windows: 10.0.26100",
                "processor: Test CPU x8",
                "software render: no",
            ],
            jit
        );

        var native = Lines(writer =>
            ReportTable.WriteHeader(writer, Header with { Build = "nativeaot", SoftwareRender = true }, withWindow: true)
        );
        Assert.Equal(
            [
                "build: nativeaot",
                "machine: machine-1",
                "commit: abc1234",
                "windows: 10.0.26100",
                "processor: Test CPU x8",
                "software render: yes",
                "client: 960x640 px",
                "scale: 1.25",
            ],
            native
        );

        const string Fields =
            " controls=10 frames=3 warmup=30 layout=2.000/1.000/3.000 record=0.000/0.000/0.000 paint=5.000/4.000/6.000"
            + " present=1.000/1.000/1.000 frame=8.000/6.000/10.000 action=2.000/2.000/4.000 passes=1.0 partial=0.667";
        Assert.Equal(
            ["cards-50" + Fields + " layout/action=0.750"],
            Lines(writer => ReportTable.WriteScene(writer, Reported("cards-50")))
        );
        Assert.Equal(["animation" + Fields], Lines(writer => ReportTable.WriteScene(writer, Reported("animation"))));
        Assert.Equal(
            ["FAILED list-scroll: boom"],
            Lines(writer => ReportTable.WriteScene(writer, SceneResult.Failure("list-scroll", "boom")))
        );
    }

    [Fact]
    public void CurrentBuild_IsJitUnderTheTestHost() => Assert.Equal("jit", ReportHeader.CurrentBuild());

    private static string[] Lines(Action<TextWriter> write)
    {
        var writer = new StringWriter();
        write(writer);
        return writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }
}
