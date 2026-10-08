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

    /// <summary>
    /// Reads every targets file: the framework's engine rows and a host's own rows load together. A row id may
    /// appear in one file only, and every file must name the same reference machine.
    /// </summary>
    public static BenchmarkTargets Load(params string[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Length == 0)
            throw new ArgumentException("At least one targets file is required.", nameof(paths));

        ReferenceFingerprint? reference = null;
        var rows = new Dictionary<string, BenchTarget>(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            if (!File.Exists(path))
                throw new MissingAssetException($"Benchmark targets not found: {path}");
            var file =
                JsonSerializer.Deserialize(File.ReadAllText(path), BenchmarkJsonContext.Default.TargetsFile)
                ?? throw new MissingAssetException($"Benchmark targets empty: {path}");

            var fileReference = new ReferenceFingerprint(
                file.Reference.CpuBrandRegex,
                file.Reference.MinRamBytes,
                file.Reference.MinOsBuild
            );
            if (reference is { } first && first != fileReference)
                throw new InvalidDataException($"{path} names a different reference machine than {paths[0]}.");
            reference = fileReference;

            foreach (var row in file.Rows)
            {
                if (!rows.TryAdd(row.Id, new BenchTarget(row.Id, row.Target, row.Unit, row.Gated)))
                    throw new InvalidDataException($"Benchmark row '{row.Id}' is defined twice (again in {path}).");
            }
        }

        return new BenchmarkTargets(reference!.Value, rows);
    }

    /// <summary>
    /// Every row id declared by the loaded file. Lets a test assert its pin table covers the whole file,
    /// so a newly added row cannot ship with nothing asserting its gating.
    /// </summary>
    public IReadOnlyCollection<string> RowIds => _rows.Keys;

    public BenchTarget For(string rowId) =>
        _rows.TryGetValue(rowId, out var t) ? t : throw new MissingAssetException($"No benchmark target row '{rowId}'.");
}
