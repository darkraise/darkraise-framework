using System.Text.Json;

namespace Darkraise.Imaging.Testing;

public enum ReferenceBasis
{
    Photoshop,
    Self,
    Analytic,
}

public readonly record struct ToleranceSpec(
    double MaxPerChannelDelta,
    double? MeanDelta,
    double? MinSsim,
    double? MinIoU,
    ReferenceBasis Basis,
    string? DecisionRef
);

public sealed class ToleranceTable
{
    private readonly Dictionary<(string Suite, string Op, BitDepth Depth), ToleranceSpec> _rows =
        new();
    public IReadOnlyCollection<(string Suite, string Op, BitDepth Depth)> Keys => _rows.Keys;

    public static ToleranceTable Load(string path)
    {
        if (!File.Exists(path))
            throw new MissingAssetException($"tolerances.json not found: {path}");
        var file =
            JsonSerializer.Deserialize(
                File.ReadAllText(path),
                ImagingTestingJsonContext.Default.ToleranceFile
            ) ?? throw new MissingAssetException($"tolerances.json empty: {path}");
        var table = new ToleranceTable();
        foreach (var r in file.Rows)
        {
            int slash = r.Id.IndexOf('/');
            string suite = r.Id[..slash],
                op = r.Id[(slash + 1)..];
            var basis = Enum.Parse<ReferenceBasis>(r.Basis, ignoreCase: true);
            var spec = new ToleranceSpec(
                r.MaxPerChannelDelta,
                r.MeanDelta,
                r.MinSsim,
                r.MinIoU,
                basis,
                r.DecisionRef
            );
            foreach (var d in ParseDepths(r.Depth))
                table._rows[(suite, op, d)] = spec;
        }
        return table;
    }

    private static IEnumerable<BitDepth> ParseDepths(JsonElement depth)
    {
        if (depth.ValueKind == JsonValueKind.String)
            return [BitDepth.Eight, BitDepth.Sixteen]; // "both"
        return depth.GetInt32() == 16 ? [BitDepth.Sixteen] : [BitDepth.Eight];
    }

    public ToleranceSpec For(string suiteId, string opId, BitDepth depth) =>
        _rows.TryGetValue((suiteId, opId, depth), out var spec)
            ? spec
            : throw new MissingAssetException(
                $"No tolerance row for ({suiteId}/{opId}, {depth}). A missing row is a hard failure (doc 14)."
            );
}
