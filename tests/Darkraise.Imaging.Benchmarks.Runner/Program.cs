using System.Text.Json;
using Darkraise.Imaging.Benchmarks;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Benchmarks.Runner;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "bench")
        {
            Console.WriteLine("Usage: imaging-bench bench [row id...] [--force-gate]");
            return 2;
        }

        string[] rest = args[1..];
        var harness = new BenchmarkHarness(
            BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath),
            ImagingBenchmarks.Rows(),
            HardwareFingerprint.Current()
        );
        var report = harness.Run(
            new HarnessOptions(
                [.. rest.Where(a => !a.StartsWith("--", StringComparison.Ordinal))],
                Array.IndexOf(rest, "--force-gate") >= 0
            )
        );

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
}
