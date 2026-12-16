using System.Diagnostics;
using System.Globalization;
using Darkraise.Win32UI.Diagnostics;

namespace Darkraise.Win32UI.Scenes;

internal sealed record RunOptions(int? Frames, int Warmup, string? JsonPath, TimeSpan SceneLimit);

internal static class SceneRunner
{
    internal const int ClientWidth = 960;
    internal const int ClientHeight = 640;
    internal static readonly TimeSpan SettleAdvance = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan FrameAdvance = TimeSpan.FromMilliseconds(15);
    internal static readonly TimeSpan DefaultSceneLimit = TimeSpan.FromSeconds(300);

    private const int ReportSchema = 1;

    internal static int Run(
        ISceneHost host,
        IReadOnlyList<SceneDefinition> scenes,
        RunOptions options,
        ReportHeader header,
        TextWriter output
    )
    {
        ReportTable.WriteHeader(output, header, withWindow: true);
        List<SceneResult> results = [];
        foreach (var scene in scenes)
        {
            var result = RunScene(host, scene, options);
            results.Add(result);
            ReportTable.WriteScene(output, result);
            if (options.JsonPath is { } path)
                ReportJson.Write(path, new SceneReport(ReportSchema, header, [.. results]));
        }

        return results.Exists(result => result.Failed) ? 1 : 0;
    }

    private static SceneResult RunScene(ISceneHost host, SceneDefinition scene, RunOptions options)
    {
        var (width, height) = host.LogicalClientSize;
        if (width != ClientWidth || height != ClientHeight)
        {
            return Failure(scene, $"the client area is {width} by {height} logical pixels, not {ClientWidth} by {ClientHeight}");
        }

        int measured = options.Frames ?? scene.Frames;
        bool mounted = false;
        try
        {
            var elapsed = Stopwatch.StartNew();
            var built = scene.Build();
            int controls = SceneTree.Count(built.Root);
            host.Mount(built.Root);
            mounted = true;
            host.BeginStep(-1);
            host.Advance(SettleAdvance);
            if (host.Paint() is not { } settled)
                return SceneResult.Failure(scene.Id, "settling redraw did not yield one valid FrameTimings sample");
            if (host.Interference() is { } settleInterference)
                return Failure(scene, $"settling redraw: {settleInterference}");
            long previous = settled.FrameNumber;

            List<FrameTimings> frames = new(measured);
            List<TimeSpan> actions = new(measured);
            for (int index = 0; index < options.Warmup + measured; index++)
            {
                if (elapsed.Elapsed >= options.SceneLimit)
                {
                    return Failure(scene, $"stopped after {frames.Count} frames and {elapsed.Elapsed.TotalSeconds:0.0} seconds");
                }

                host.BeginStep(index);
                long beforeStep = Stopwatch.GetTimestamp();
                built.Step(index);
                long beforeAdvance = Stopwatch.GetTimestamp();
                host.Advance(FrameAdvance);
                long afterAdvance = Stopwatch.GetTimestamp();

                if (host.Paint() is not { } timings)
                    return Failure(scene, $"frame {index} did not yield one valid FrameTimings sample during synchronous redraw");
                if (host.Interference() is { } interference)
                    return Failure(scene, $"frame {index}: {interference}");
                if (timings.FrameNumber != previous + 1)
                    return Failure(scene, $"frame {index} has FrameNumber {timings.FrameNumber} after {previous}");

                if (index >= options.Warmup)
                {
                    if (Fault(timings) is { } fault)
                        return Failure(scene, $"frame {index} {fault}");
                    frames.Add(timings);
                    actions.Add(
                        built.ActionIsAdvance
                            ? Stopwatch.GetElapsedTime(beforeAdvance, afterAdvance)
                            : Stopwatch.GetElapsedTime(beforeStep, beforeAdvance)
                    );
                }

                previous = timings.FrameNumber;
            }

            return SceneResult.FromFrames(scene.Id, controls, options.Warmup, frames, actions);
        }
        catch (Exception exception)
        {
            return SceneResult.Failure(scene.Id, exception.Message);
        }
        finally
        {
            if (mounted)
            {
                host.Unmount();
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
    }

    private static string? Fault(FrameTimings timings)
    {
        if (timings.Paint <= TimeSpan.Zero)
            return "has no Paint time";
        if (timings.Present <= TimeSpan.Zero)
            return "has no Present time";
        if (timings.Record != TimeSpan.Zero)
            return FormattableString.Invariant($"has a Record time of {timings.Record.TotalMilliseconds} ms");
        return null;
    }

    private static SceneResult Failure(SceneDefinition scene, FormattableString message) =>
        SceneResult.Failure(scene.Id, message.ToString(CultureInfo.InvariantCulture));
}
