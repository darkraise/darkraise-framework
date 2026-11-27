using System.Text.Json;

namespace Darkraise.Imaging.Testing;

public sealed record ConformanceReference(string Library, string Version, string Compiler, string Os, string Canonical);

public sealed record ConformanceCase(
    string Id,
    string Input,
    string Sha256,
    string Outcome,
    string? Reference,
    string? ReferenceMessage,
    string? Pending,
    string ToleranceId
);

public sealed record ConformanceManifest(
    int SchemaVersion,
    string Format,
    string ToleranceId,
    ConformanceReference Reference,
    IReadOnlyList<ConformanceCase> Cases
)
{
    public static ConformanceManifest Load(string path)
    {
        var file =
            JsonSerializer.Deserialize(File.ReadAllText(path), ImagingTestingJsonContext.Default.ConformanceManifestFile)
            ?? throw new InvalidDataException($"{path}: empty manifest");
        string toleranceId = Required(file.ToleranceId, "toleranceId", path);
        var reference = file.Reference ?? throw new InvalidDataException($"{path}: missing reference");
        var cases = (file.Cases ?? throw new InvalidDataException($"{path}: missing cases"))
            .Select(c => new ConformanceCase(
                Required(c.Id, "cases[].id", path),
                Required(c.Input, "cases[].input", path),
                Required(c.Sha256, "cases[].sha256", path),
                Required(c.Outcome, "cases[].outcome", path),
                c.Reference,
                c.ReferenceMessage,
                c.Pending,
                toleranceId
            ))
            .ToArray();
        return new ConformanceManifest(
            file.SchemaVersion,
            Required(file.Format, "format", path),
            toleranceId,
            new ConformanceReference(
                Required(reference.Library, "reference.library", path),
                Required(reference.Version, "reference.version", path),
                Required(reference.Compiler, "reference.compiler", path),
                Required(reference.Os, "reference.os", path),
                Required(reference.Canonical, "reference.canonical", path)
            ),
            cases
        );
    }

    private static string Required(string? value, string field, string path) =>
        value ?? throw new InvalidDataException($"{path}: missing {field}");
}
