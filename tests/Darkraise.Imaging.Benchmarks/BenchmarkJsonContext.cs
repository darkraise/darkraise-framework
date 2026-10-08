using System.Text.Json;
using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Benchmarks;

public sealed record TargetsFile(int SchemaVersion, ReferenceDto Reference, TargetRow[] Rows);

public sealed record ReferenceDto(string CpuBrandRegex, long MinRamBytes, int MinOsBuild);

public sealed record TargetRow(string Id, double Target, string Unit, bool Gated);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip
)]
[JsonSerializable(typeof(TargetsFile))]
[JsonSerializable(typeof(BenchmarkReport))]
[JsonSerializable(typeof(SimdSpikeReport))]
public sealed partial class BenchmarkJsonContext : JsonSerializerContext;
