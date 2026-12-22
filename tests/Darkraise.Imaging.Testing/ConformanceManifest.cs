using System.Text.Json;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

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
    string ToleranceId,
    ConformanceDecode? Decode = null,
    string? ReferenceSha256 = null,
    IReadOnlyList<string>? Frames = null,
    int? LoopCount = null,
    IReadOnlyList<long>? DelayTicks = null,
    IReadOnlyList<string>? Warnings = null,
    // References of frames decoded one by one through Decode (DDS sub-images), where Frames are DecodeFrames' frames.
    IReadOnlyList<string>? SubImages = null,
    string? PixelFormat = null,
    IReadOnlyList<SizeI>? FrameSizes = null,
    IReadOnlyList<string>? Groups = null,
    string? Oracle = null,
    string? OracleCheck = null,
    int? Width = null,
    int? Height = null,
    int? Channels = null,
    string? Exception = null
);

// The names a manifest's pixelFormat may give: PixelFormat's static members, and the two float formats PFM decodes to.
public static class ConformancePixelFormats
{
    private static readonly (string Name, PixelFormat Format)[] Known =
    [
        (nameof(PixelFormat.Bgra8), PixelFormat.Bgra8),
        (nameof(PixelFormat.Gray8), PixelFormat.Gray8),
        (nameof(PixelFormat.GrayAlpha8), PixelFormat.GrayAlpha8),
        (nameof(PixelFormat.Gray16), PixelFormat.Gray16),
        (nameof(PixelFormat.GrayAlpha16), PixelFormat.GrayAlpha16),
        (nameof(PixelFormat.Rgb8), PixelFormat.Rgb8),
        (nameof(PixelFormat.Rgb16), PixelFormat.Rgb16),
        (nameof(PixelFormat.Rgba8), PixelFormat.Rgba8),
        (nameof(PixelFormat.Rgba16), PixelFormat.Rgba16),
        ("GrayFloat32", new PixelFormat(ColorModel.Gray, SampleType.Float32)),
        ("RgbFloat32", new PixelFormat(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb)),
    ];

    public static bool TryParse(string name, out PixelFormat format)
    {
        foreach (var (known, value) in Known)
            if (known == name)
            {
                format = value;
                return true;
            }
        format = default;
        return false;
    }

    public static string Name(PixelFormat format)
    {
        foreach (var (known, value) in Known)
            if (value == format)
                return known;
        return format.ToString();
    }
}

// A scaled decode: Scale is "1/2", "1/4" or "1/8", run as DecodeRequest.TargetSize = ceil(W/d) x ceil(H/d).
public sealed record ConformanceDecode(string Scale);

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
                toleranceId,
                c.Decode is null ? null : new ConformanceDecode(Required(c.Decode.Scale, "cases[].decode.scale", path)),
                c.ReferenceSha256,
                c.Frames,
                c.LoopCount,
                c.DelayTicks,
                c.Warnings,
                c.SubImages,
                c.PixelFormat,
                c.FrameSizes?.Select(size => FrameSize(size, path)).ToArray(),
                c.Groups,
                c.Oracle,
                c.OracleCheck,
                c.Width,
                c.Height,
                c.Channels,
                c.Exception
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

    private static SizeI FrameSize(int[] size, string path) =>
        size is [var width, var height]
            ? new SizeI(width, height)
            : throw new InvalidDataException($"{path}: cases[].frameSizes holds an entry that is not [width, height]");

    private static string Required(string? value, string field, string path) =>
        value ?? throw new InvalidDataException($"{path}: missing {field}");
}
