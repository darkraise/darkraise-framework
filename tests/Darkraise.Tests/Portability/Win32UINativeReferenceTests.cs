using System.Diagnostics;
using System.Globalization;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Portability;

public class Win32UINativeReferenceTests(ITestOutputHelper output)
{
    private static readonly string[] Categories = ["constant", "direct2d", "pinvoke", "type"];

    [Fact]
    public void Win32UI_native_references_match_the_baseline()
    {
        string repository = CallSiteCensus.RepositoryRoot();
        Stopwatch watch = Stopwatch.StartNew();
        NativeReferenceCount measured = Win32UINativeReferences.CountDirectory(
            Path.Combine(repository, "src", "Darkraise.Win32UI")
        );
        watch.Stop();

        foreach (string category in Categories)
            output.WriteLine($"{category}: {measured.Files.Values.Sum(counts => counts.GetValueOrDefault(category))}");
        output.WriteLine($"files: {measured.Files.Count}");
        output.WriteLine($"elapsed: {watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)} s");

        string baselinePath = Path.Combine(
            repository,
            "tests",
            "Darkraise.Tests",
            "Portability",
            "win32ui-native-references.json"
        );
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> baseline = File.Exists(baselinePath)
            ? NativeReferenceBaseline.Parse(File.ReadAllText(baselinePath))
            : new Dictionary<string, IReadOnlyDictionary<string, int>>();
        IReadOnlyList<string> differences = NativeReferenceBaseline.Compare(baseline, measured.Files);
        string? written = differences.Count > 0 ? WriteMeasured(measured.Files) : null;

        if (measured.Unresolved.Count == 0 && differences.Count == 0)
            return;
        List<string> lines = [.. measured.Unresolved.Select(entry => $"unresolved: {entry}"), .. differences];
        if (written is not null)
            lines.Add($"measured baseline written to {written}");
        Assert.Fail(string.Join("\n", lines));
    }

    [Fact]
    public void A_difference_writes_the_measured_file_outside_the_repository()
    {
        Dictionary<string, IReadOnlyDictionary<string, int>> files = new()
        {
            ["Controls/Window.cs"] = new Dictionary<string, int> { ["pinvoke"] = 1 },
        };

        string path = WriteMeasured(files);
        try
        {
            string full = Path.GetFullPath(path);
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), full, StringComparison.Ordinal);
            Assert.False(
                full.StartsWith(
                    Path.GetFullPath(CallSiteCensus.RepositoryRoot()) + Path.DirectorySeparatorChar,
                    StringComparison.Ordinal
                )
            );
            Assert.Equal(NativeReferenceBaseline.Serialize(files), File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    internal static string WriteMeasured(IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> files)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-win32ui-native-references-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, NativeReferenceBaseline.Serialize(files));
        return path;
    }
}
