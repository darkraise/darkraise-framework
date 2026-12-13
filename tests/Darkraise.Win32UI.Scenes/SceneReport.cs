using System.Globalization;
using System.Runtime;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Win32UI.Diagnostics;

namespace Darkraise.Win32UI.Scenes;

internal sealed record Summary(double Median, double P10, double P90, double? P95 = null, double? P99 = null)
{
    internal static Summary Of(IReadOnlyList<double> values) =>
        new(
            Math.Round(SceneStatistics.Median(values), 3),
            Math.Round(SceneStatistics.Percentile(values, 10), 3),
            Math.Round(SceneStatistics.Percentile(values, 90), 3),
            Math.Round(SceneStatistics.Percentile(values, 95), 3),
            Math.Round(SceneStatistics.Percentile(values, 99), 3)
        );
}

internal sealed record SceneResult(
    string Id,
    bool Failed,
    string? Error,
    int Controls,
    int Frames,
    int Warmup,
    double PartialShare,
    double LayoutPasses,
    double? LayoutShare,
    Summary? Layout,
    Summary? Record,
    Summary? Paint,
    Summary? Present,
    Summary? Frame,
    Summary? Action
)
{
    private const string LayoutShareScene = "cards-50";

    internal static SceneResult FromFrames(
        string id,
        int controls,
        int warmup,
        IReadOnlyList<FrameTimings> frames,
        IReadOnlyList<TimeSpan> actions
    )
    {
        double? layoutShare = null;
        if (id == LayoutShareScene)
        {
            double[] shares =
            [
                .. frames.Select((frame, index) => actions[index] == TimeSpan.Zero ? 0 : frame.Layout / actions[index]),
            ];
            layoutShare = Math.Round(SceneStatistics.Median(shares), 3);
        }

        return new SceneResult(
            id,
            Failed: false,
            Error: null,
            controls,
            frames.Count,
            warmup,
            PartialShare: Math.Round(frames.Count(frame => frame.IsPartial) / (double)frames.Count, 3),
            LayoutPasses: SceneStatistics.Median([.. frames.Select(frame => (double)frame.LayoutPasses)]),
            layoutShare,
            Layout: Summarise(frames, frame => frame.Layout),
            Record: Summarise(frames, frame => frame.Record),
            Paint: Summarise(frames, frame => frame.Paint),
            Present: Summarise(frames, frame => frame.Present),
            Frame: Summarise(frames, frame => frame.Layout + frame.Record + frame.Paint + frame.Present),
            Action: Summary.Of([.. actions.Select(action => action.TotalMilliseconds)])
        );
    }

    internal static SceneResult Failure(string id, string error) =>
        new(id, true, error, 0, 0, 0, 0, 0, null, null, null, null, null, null, null);

    private static Summary Summarise(IReadOnlyList<FrameTimings> frames, Func<FrameTimings, TimeSpan> counter) =>
        Summary.Of([.. frames.Select(frame => counter(frame).TotalMilliseconds)]);
}

internal sealed record ReportHeader(
    string Build,
    string Machine,
    string Commit,
    int ClientWidth,
    int ClientHeight,
    double Scale,
    string Windows,
    string Processor,
    int ProcessorCount,
    bool SoftwareRender
)
{
    internal const string Jit = "jit";

    internal static string CurrentBuild() => JitInfo.GetCompiledMethodCount() == 0 ? "nativeaot" : Jit;
}

internal sealed record SceneReport(int Schema, ReportHeader Header, IReadOnlyList<SceneResult> Scenes);

internal sealed record ReportDocument(
    int Schema,
    string Build,
    string Machine,
    string Commit,
    int ClientWidth,
    int ClientHeight,
    double Scale,
    string Windows,
    string Processor,
    int ProcessorCount,
    bool SoftwareRender,
    IReadOnlyList<SceneResult> Scenes
);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ReportDocument))]
internal sealed partial class ReportJsonContext : JsonSerializerContext;

internal static class ReportJson
{
    internal static void Write(string path, SceneReport report)
    {
        var header = report.Header;
        var document = new ReportDocument(
            report.Schema,
            header.Build,
            header.Machine,
            header.Commit,
            header.ClientWidth,
            header.ClientHeight,
            header.Scale,
            header.Windows,
            header.Processor,
            header.ProcessorCount,
            header.SoftwareRender,
            report.Scenes
        );
        File.WriteAllText(path, JsonSerializer.Serialize(document, ReportJsonContext.Default.ReportDocument));
    }

    internal static SceneReport Read(string path)
    {
        var document =
            JsonSerializer.Deserialize(File.ReadAllText(path), ReportJsonContext.Default.ReportDocument)
            ?? throw new InvalidDataException($"'{path}' holds no report.");
        var header = new ReportHeader(
            document.Build,
            document.Machine,
            document.Commit,
            document.ClientWidth,
            document.ClientHeight,
            document.Scale,
            document.Windows,
            document.Processor,
            document.ProcessorCount,
            document.SoftwareRender
        );
        return new SceneReport(document.Schema, header, document.Scenes);
    }
}

internal static class ReportTable
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal static void WriteHeader(TextWriter writer, ReportHeader header, bool withWindow)
    {
        writer.WriteLine($"build: {header.Build}");
        if (header.Build == ReportHeader.Jit)
            writer.WriteLine("figures from a JIT build do not count");
        writer.WriteLine($"machine: {header.Machine}");
        writer.WriteLine($"commit: {header.Commit}");
        writer.WriteLine($"windows: {header.Windows}");
        writer.WriteLine(string.Create(Invariant, $"processor: {header.Processor} x{header.ProcessorCount}"));
        writer.WriteLine($"software render: {(header.SoftwareRender ? "yes" : "no")}");
        if (!withWindow)
            return;
        writer.WriteLine(string.Create(Invariant, $"client: {header.ClientWidth}x{header.ClientHeight} px"));
        writer.WriteLine(string.Create(Invariant, $"scale: {header.Scale}"));
    }

    internal static void WriteScene(TextWriter writer, SceneResult scene)
    {
        if (
            scene
            is not {
                Failed: false,
                Layout: { } layout,
                Record: { } record,
                Paint: { } paint,
                Present: { } present,
                Frame: { } frame,
                Action: { } action
            }
        )
        {
            writer.WriteLine($"FAILED {scene.Id}: {scene.Error}");
            return;
        }

        string line = string.Create(
            Invariant,
            $"{scene.Id} controls={scene.Controls} frames={scene.Frames} warmup={scene.Warmup} layout={Figures(layout)} record={Figures(record)} paint={Figures(paint)} present={Figures(present)} frame={Figures(frame)} action={Figures(action)} passes={scene.LayoutPasses:0.0} partial={scene.PartialShare:0.000}"
        );
        if (scene.LayoutShare is { } share)
            line += string.Create(Invariant, $" layout/action={share:0.000}");
        writer.WriteLine(line);
    }

    private static string Figures(Summary summary) =>
        string.Create(Invariant, $"{summary.Median:0.000}/{summary.P10:0.000}/{summary.P90:0.000}");
}
