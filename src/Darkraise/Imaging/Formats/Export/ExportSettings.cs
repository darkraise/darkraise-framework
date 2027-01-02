using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;

namespace Darkraise.Imaging.Formats.Export;

/// <summary>What the value of a <see cref="ResizeOnExport"/> measures.</summary>
public enum ResizeAxis
{
    /// <summary>The longer side, in pixels.</summary>
    LongEdge,

    /// <summary>The width, in pixels.</summary>
    Width,

    /// <summary>The height, in pixels.</summary>
    Height,

    /// <summary>Both sides, in percent.</summary>
    Percent,
}

/// <summary>The options of one format of an export.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(JpegOptions), "jpeg")]
[JsonDerivedType(typeof(PngOptions), "png")]
[JsonDerivedType(typeof(TiffOptions), "tiff")]
[JsonDerivedType(typeof(WebPOptions), "webp")]
[JsonDerivedType(typeof(GifOptions), "gif")]
[JsonDerivedType(typeof(BmpOptions), "bmp")]
[JsonDerivedType(typeof(TgaOptions), "tga")]
[JsonDerivedType(typeof(PnmOptions), "pnm")]
[JsonDerivedType(typeof(QoiOptions), "qoi")]
[JsonDerivedType(typeof(IcoOptions), "ico")]
[JsonDerivedType(typeof(AvifOptions), "avif")]
[JsonDerivedType(typeof(HeicOptions), "heic")]
[JsonDerivedType(typeof(JpegXlOptions), "jxl")]
[JsonDerivedType(typeof(Jpeg2000Options), "jpeg2000")]
public abstract record FormatOptions;

/// <summary>An export as JPEG.</summary>
/// <param name="Quality">The quality, 1 to 100.</param>
/// <param name="Subsampling">The form of the colour planes.</param>
public sealed record JpegOptions(int Quality, ChromaSubsampling Subsampling) : FormatOptions;

/// <summary>An export as PNG.</summary>
/// <param name="Depth">The bits a channel.</param>
/// <param name="Alpha">Whether transparency is kept.</param>
public sealed record PngOptions(PixelDepthOption Depth, bool Alpha) : FormatOptions;

/// <summary>An export as TIFF.</summary>
/// <param name="Compression">The compression.</param>
/// <param name="Depth">The bits a channel.</param>
public sealed record TiffOptions(TiffCompression Compression, PixelDepthOption Depth) : FormatOptions;

// The default registry's WebPCodec encodes it (WebPEncoderOptions { Lossless, Quality }); a host whose
// EngineOptions.Codecs holds no codec that encodes webp has ExportService refuse a WebP export.
/// <summary>An export as WebP.</summary>
/// <param name="Lossless">Whether every pixel is kept.</param>
/// <param name="Quality">The quality, 0 to 100.</param>
public sealed record WebPOptions(bool Lossless, int Quality) : FormatOptions;

/// <summary>An export as GIF.</summary>
/// <param name="Dither">Whether colours outside the palette are mixed from dots.</param>
public sealed record GifOptions(bool Dither) : FormatOptions;

// BMP, TGA and an opaque JPEG XL or JPEG 2000 store no alpha channel for a picture without transparency, as the
// AVIF, HEIC and WebP encoders do by themselves. Alpha: false drops the channel of any picture.
/// <summary>An export as BMP.</summary>
/// <param name="Alpha">Whether transparency is kept.</param>
public sealed record BmpOptions(bool Alpha) : FormatOptions;

/// <summary>An export as TGA.</summary>
/// <param name="Alpha">Whether transparency is kept.</param>
/// <param name="Rle">Whether the pixels are run-length compressed.</param>
public sealed record TgaOptions(bool Alpha, bool Rle) : FormatOptions;

// A PPM without alpha and a PAM with it.
/// <summary>An export as PPM, or as PAM with transparency.</summary>
/// <param name="Depth">The bits a channel.</param>
/// <param name="Alpha">Whether transparency is kept.</param>
public sealed record PnmOptions(PixelDepthOption Depth, bool Alpha) : FormatOptions;

/// <summary>An export as QOI.</summary>
/// <param name="Alpha">Whether transparency is kept.</param>
public sealed record QoiOptions(bool Alpha) : FormatOptions;

/// <summary>An export as an icon.</summary>
/// <param name="Sizes">The sides of its images.</param>
public sealed record IcoOptions(IcoSizes Sizes) : FormatOptions;

/// <summary>
/// The sides of the square images an icon export writes. A side longer than the picture's longer one is left out, and a
/// picture smaller than all of the chosen ones is written once at its own size.
/// </summary>
[Flags]
public enum IcoSizes
{
    /// <summary>No size, which an export refuses.</summary>
    None = 0,

    /// <summary>16 pixels.</summary>
    S16 = 1,

    /// <summary>24 pixels.</summary>
    S24 = 2,

    /// <summary>32 pixels.</summary>
    S32 = 4,

    /// <summary>48 pixels.</summary>
    S48 = 8,

    /// <summary>64 pixels.</summary>
    S64 = 16,

    /// <summary>128 pixels.</summary>
    S128 = 32,

    /// <summary>256 pixels.</summary>
    S256 = 64,
}

// Bpc16 is written with 10 bits a channel in AVIF and HEIC, and with 16 in JPEG XL and JPEG 2000. Quality (0 to 100),
// Distance (0.1 to below 20) and Ratio (at least 1, a last ratio of 1 being lossless) mean nothing to a lossless export.
/// <summary>An export as AVIF.</summary>
/// <param name="Lossless">Whether every pixel is kept.</param>
/// <param name="Quality">The quality, 0 to 100.</param>
/// <param name="Depth">The bits a channel; 16 stands for the format's 10.</param>
public sealed record AvifOptions(bool Lossless, int Quality, PixelDepthOption Depth) : FormatOptions;

/// <summary>An export as HEIC.</summary>
/// <param name="Quality">The quality, 0 to 100.</param>
/// <param name="Depth">The bits a channel; 16 stands for the format's 10.</param>
public sealed record HeicOptions(int Quality, PixelDepthOption Depth) : FormatOptions;

/// <summary>An export as JPEG XL.</summary>
/// <param name="Lossless">Whether every pixel is kept.</param>
/// <param name="Distance">The distance from the picture, 0.1 to below 20; 1 shows no difference to most eyes.</param>
/// <param name="Depth">The bits a channel.</param>
public sealed record JpegXlOptions(bool Lossless, double Distance, PixelDepthOption Depth) : FormatOptions;

/// <summary>An export as JPEG 2000.</summary>
/// <param name="Lossless">Whether every pixel is kept.</param>
/// <param name="Ratio">How many times smaller than the pixels the file gets, at least 1.</param>
/// <param name="Depth">The bits a channel.</param>
public sealed record Jpeg2000Options(bool Lossless, double Ratio, PixelDepthOption Depth) : FormatOptions;

// doc 08's resample-filter enum (Stage 4) — the same type Image Size uses, so export resize shares its
// kernels and quality exactly.
/// <summary>The size of an exported picture.</summary>
/// <param name="Axis">What <paramref name="Value"/> measures.</param>
/// <param name="Value">The size: a finite number above 0.</param>
/// <param name="Filter">The filter of the resizing.</param>
public sealed record ResizeOnExport(ResizeAxis Axis, double Value, ResampleFilter Filter);

// Format is a codec format id ("jpeg", "png"), lower-cased however it arrives — including a preset file written
// when this field held FileFormat names ("Jpeg"), which the source-generated reader passes through the constructor.
/// <summary>How a document is exported.</summary>
/// <param name="Format">The id of the format, such as <c>jpeg</c>.</param>
/// <param name="Options">The options of that format.</param>
/// <param name="Resize">The new size; null keeps the document's.</param>
/// <param name="Metadata">What becomes of the metadata.</param>
/// <param name="ColorMode">What becomes of the colours.</param>
public sealed record ExportSettings(
    string Format,
    FormatOptions Options,
    ResizeOnExport? Resize,
    MetadataPolicy Metadata,
    ExportColorMode ColorMode
)
{
    /// <summary>The id of the format in lower case, such as <c>jpeg</c>.</summary>
    public string Format
    {
        get;
        init => field = Normalise(value);
    } = Normalise(Format);

    // A record's copy constructor skips field initializers, so a `with` that breaks the pair is caught by
    // ExportService.Export calling CheckFormatMatchesOptions again.
    private readonly bool _paired = CheckFormatMatchesOptions(Normalise(Format), Options);

    /// <summary>The codec format id a <see cref="FormatOptions"/> type is written for.</summary>
    public static string FormatIdOf(FormatOptions options) =>
        options switch
        {
            JpegOptions => "jpeg",
            PngOptions => "png",
            TiffOptions => "tiff",
            WebPOptions => "webp",
            GifOptions => "gif",
            BmpOptions => "bmp",
            TgaOptions => "tga",
            PnmOptions => "pnm",
            QoiOptions => "qoi",
            IcoOptions => "ico",
            AvifOptions => "avif",
            HeicOptions => "heic",
            JpegXlOptions => "jxl",
            Jpeg2000Options => "jpeg2000",
            null => throw new ArgumentNullException(nameof(options)),
            _ => throw new ArgumentException($"{options.GetType().Name} names no export format.", nameof(options)),
        };

    internal static bool CheckFormatMatchesOptions(string format, FormatOptions options)
    {
        string expected = FormatIdOf(options);
        if (!string.Equals(format, expected, StringComparison.Ordinal))
            throw new ArgumentException(
                $"Export format '{format}' does not match {options.GetType().Name}, which is for '{expected}'.",
                nameof(format)
            );
        return true;
    }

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

/// <summary>Settings with a name.</summary>
/// <param name="Name">The name.</param>
/// <param name="Settings">The settings.</param>
public sealed record ExportPreset(string Name, ExportSettings Settings);

/// <summary>Files to export alike.</summary>
/// <param name="Inputs">The paths of the files.</param>
/// <param name="OutputDirectory">The folder for the new files.</param>
/// <param name="NamingPattern">The pattern of their names.</param>
/// <param name="Settings">How they are exported.</param>
public sealed record BatchRequest(
    ImmutableArray<string> Inputs,
    string OutputDirectory,
    string NamingPattern,
    ExportSettings Settings
);

/// <summary>A file of a batch that failed.</summary>
/// <param name="Path">The path of the file.</param>
/// <param name="Message">What went wrong.</param>
public sealed record BatchItemError(string Path, string Message);

/// <summary>What became of a batch.</summary>
/// <param name="Succeeded">The number of files that were written.</param>
/// <param name="Failed">The number of files that were not.</param>
/// <param name="Errors">The files that failed.</param>
public sealed record BatchReport(int Succeeded, int Failed, ImmutableArray<BatchItemError> Errors);

/// <summary>How far a batch is.</summary>
/// <param name="CompletedFiles">The number of files that are done.</param>
/// <param name="TotalFiles">The number of all files.</param>
/// <param name="Current">How far the file at work is.</param>
public readonly record struct BatchProgress(int CompletedFiles, int TotalFiles, OperationProgress Current);
