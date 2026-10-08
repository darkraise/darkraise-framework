using System.Text.Json;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Benchmarks;

public readonly record struct BenchTarget(string Id, double Target, string Unit, bool Gated);

public readonly record struct ReferenceFingerprint(string CpuBrandRegex, long MinRamBytes, int MinOsBuild);

public sealed class BenchmarkTargets
{
    private readonly Dictionary<string, BenchTarget> _rows;
    public ReferenceFingerprint Reference { get; }

    private BenchmarkTargets(ReferenceFingerprint reference, Dictionary<string, BenchTarget> rows)
    {
        Reference = reference;
        _rows = rows;
    }

    public static BenchmarkTargets Load(string path)
    {
        if (!File.Exists(path))
            throw new MissingAssetException($"benchmarks.json not found: {path}");
        var file =
            JsonSerializer.Deserialize(File.ReadAllText(path), BenchmarkJsonContext.Default.TargetsFile)
            ?? throw new MissingAssetException($"benchmarks.json empty: {path}");
        var rows = file.Rows.ToDictionary(r => r.Id, r => new BenchTarget(r.Id, r.Target, r.Unit, r.Gated));
        return new BenchmarkTargets(
            new ReferenceFingerprint(file.Reference.CpuBrandRegex, file.Reference.MinRamBytes, file.Reference.MinOsBuild),
            rows
        );
    }

    /// <summary>
    /// Every row id declared by the loaded file. Lets a test assert its pin table covers the whole file,
    /// so a newly added row cannot ship with nothing asserting its gating.
    /// </summary>
    public IReadOnlyCollection<string> RowIds => _rows.Keys;

    public BenchTarget For(string rowId) =>
        _rows.TryGetValue(rowId, out var t) ? t : throw new MissingAssetException($"No benchmark target row '{rowId}'.");
}
