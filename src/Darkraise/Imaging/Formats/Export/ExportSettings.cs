using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Transforms;

namespace Darkraise.Imaging.Formats.Export;

public enum ResizeAxis
{
    LongEdge,
    Width,
    Height,
    Percent,
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(JpegOptions), "jpeg")]
[JsonDerivedType(typeof(PngOptions), "png")]
[JsonDerivedType(typeof(TiffOptions), "tiff")]
[JsonDerivedType(typeof(WebPOptions), "webp")]
[JsonDerivedType(typeof(GifOptions), "gif")]
public abstract record FormatOptions;

public sealed record JpegOptions(int Quality, ChromaSubsampling Subsampling) : FormatOptions;

public sealed record PngOptions(PixelDepthOption Depth, bool Alpha) : FormatOptions;

public sealed record TiffOptions(TiffCompression Compression, PixelDepthOption Depth) : FormatOptions;

// The engine ships no WebP codec: the host registers one in EngineOptions.Codecs, and without it
// ExportService refuses a WebP export.
public sealed record WebPOptions(bool Lossless, int Quality) : FormatOptions;

public sealed record GifOptions(bool Dither) : FormatOptions;

// doc 08's resample-filter enum (Stage 4) — the same type Image Size uses, so export resize shares its
// kernels and quality exactly.
public sealed record ResizeOnExport(ResizeAxis Axis, double Value, ResampleFilter Filter);

// Format is a codec format id ("jpeg", "png"), lower-cased however it arrives — including a preset file written
// when this field held FileFormat names ("Jpeg"), which the source-generated reader passes through the constructor.
public sealed record ExportSettings(
    string Format,
    FormatOptions Options,
    ResizeOnExport? Resize,
    MetadataPolicy Metadata,
    ExportColorMode ColorMode
)
{
    public string Format { get; init => field = Normalise(value); } = Normalise(Format);

    private static string Normalise(string format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return format.ToLowerInvariant();
    }
}

/// <summary>
/// What an export reports back. Warnings are lossy-but-successful outcomes (doc 00 rule): the file was
/// written, but something the settings asked for could not be honoured — today, metadata that the
/// destination container cannot carry.
/// </summary>
public sealed record ExportResult(ImmutableArray<Documents.OperationWarning> Warnings);

public sealed record ExportPreset(string Name, ExportSettings Settings);

public sealed record BatchRequest(
    ImmutableArray<string> Inputs,
    string OutputDirectory,
    string NamingPattern,
    ExportSettings Settings
);

public sealed record BatchItemError(string Path, string Message);

public sealed record BatchReport(int Succeeded, int Failed, ImmutableArray<BatchItemError> Errors);

public readonly record struct BatchProgress(int CompletedFiles, int TotalFiles, OperationProgress Current);
