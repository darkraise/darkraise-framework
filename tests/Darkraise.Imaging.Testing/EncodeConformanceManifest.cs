using System.Text.Json;

namespace Darkraise.Imaging.Testing;

public sealed record EncodeConformanceReference(string Library, string Version, string Compiler, string Os);

public sealed record EncodeConformanceSource(string File, string Sha256);

// Each block is a cases/ file the reference encoder wrote into its marker, or null when the case has none.
public sealed record EncodeConformanceMetadata(string? Exif, string? Xmp, string? Icc, string? Iptc);

// Subsampling is "4:4:4", "4:2:2" or "4:2:0", null for a grayscale source; Mode is "baseline", "optimized" or
// "progressive"; Expected is the reference encoder's output, whose bytes the managed encoder must equal.
public sealed record EncodeConformanceCase(
    string Id,
    string Source,
    int Quality,
    string? Subsampling,
    string Mode,
    EncodeConformanceMetadata? Metadata,
    int Orientation,
    string Expected,
    string Sha256
);

/// <summary>An encode corpus's <c>encode.json</c> (tests/assets/verification/conformance/README.md, Encode layout).</summary>
public sealed record EncodeConformanceManifest(
    int SchemaVersion,
    EncodeConformanceReference Reference,
    IReadOnlyList<EncodeConformanceSource> Sources,
    IReadOnlyList<EncodeConformanceCase> Cases
)
{
    public static EncodeConformanceManifest Load(string directory)
    {
        string path = Path.Combine(directory, "encode.json");
        var file =
            JsonSerializer.Deserialize(File.ReadAllText(path), ImagingTestingJsonContext.Default.EncodeManifestFile)
            ?? throw new InvalidDataException($"{path}: empty manifest");
        var reference = file.Reference ?? throw new InvalidDataException($"{path}: missing reference");
        var sources = (file.Sources ?? throw new InvalidDataException($"{path}: missing sources"))
            .Select(s => new EncodeConformanceSource(
                Required(s.File, "sources[].file", path),
                Required(s.Sha256, "sources[].sha256", path)
            ))
            .ToArray();
        var cases = (file.Cases ?? throw new InvalidDataException($"{path}: missing cases"))
            .Select(c => new EncodeConformanceCase(
                Required(c.Id, "cases[].id", path),
                Required(c.Source, "cases[].source", path),
                c.Quality ?? throw new InvalidDataException($"{path}: missing cases[].quality"),
                c.Subsampling,
                Required(c.Mode, "cases[].mode", path),
                c.Metadata is null
                    ? null
                    : new EncodeConformanceMetadata(c.Metadata.Exif, c.Metadata.Xmp, c.Metadata.Icc, c.Metadata.Iptc),
                c.Orientation ?? throw new InvalidDataException($"{path}: missing cases[].orientation"),
                Required(c.Expected, "cases[].expected", path),
                Required(c.Sha256, "cases[].sha256", path)
            ))
            .ToArray();
        return new EncodeConformanceManifest(
            file.SchemaVersion,
            new EncodeConformanceReference(
                Required(reference.Library, "reference.library", path),
                Required(reference.Version, "reference.version", path),
                Required(reference.Compiler, "reference.compiler", path),
                Required(reference.Os, "reference.os", path)
            ),
            sources,
            cases
        );
    }

    private static string Required(string? value, string field, string path) =>
        value ?? throw new InvalidDataException($"{path}: missing {field}");
}
