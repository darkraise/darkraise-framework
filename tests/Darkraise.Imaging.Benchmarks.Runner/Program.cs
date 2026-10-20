using System.Text.Json;
using Darkraise.Imaging.Benchmarks;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Benchmarks.Runner;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "bench")
            return Usage();
        if (!HarnessArguments.TryParse(args[1..], out var options, out string? unknown))
        {
            Console.Error.WriteLine($"imaging-bench: unknown option '{unknown}'");
            return Usage();
        }

        var harness = new BenchmarkHarness(
            BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath),
            ImagingBenchmarks.Rows(),
            HardwareFingerprint.Current()
        );
        var report = harness.Run(options);

        Console.WriteLine(
            report.OnReferenceHardware ? "[reference hardware - gating]" : "[non-reference hardware - informational]"
        );
        foreach (var r in report.Results)
        {
            string spread = r.Worst is { } w ? $" [worst {w:F3}]" : "";
            string fps = r.SustainedFps is { } f ? $" [{f:F1} fps]" : "";
            Console.WriteLine($"  {r.Id, -16} {r.Value, 8:F3} (target {r.Target:F3}) {(r.Pass ? "PASS" : "FAIL")}{spread}{fps}");
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(
            Path.Combine("artifacts", "imaging-bench-report.json"),
            JsonSerializer.Serialize(report, BenchmarkJsonContext.Default.BenchmarkReport)
        );
        return report.ExitCode;
    }

    private static int Usage()
    {
        Console.WriteLine($"Usage: imaging-bench bench [row id...] [{HarnessArguments.ForceGate}]");
        return 2;
    }
}
