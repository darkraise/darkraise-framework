using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Resampling;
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

public sealed record JpegOptions(int Quality, ChromaSubsampling Subsampling) : FormatOptions;

public sealed record PngOptions(PixelDepthOption Depth, bool Alpha) : FormatOptions;

public sealed record TiffOptions(TiffCompression Compression, PixelDepthOption Depth) : FormatOptions;

// The default registry's WebPCodec encodes it (WebPEncoderOptions { Lossless, Quality }); a host whose
// EngineOptions.Codecs holds no codec that encodes webp has ExportService refuse a WebP export.
public sealed record WebPOptions(bool Lossless, int Quality) : FormatOptions;

public sealed record GifOptions(bool Dither) : FormatOptions;

// BMP, TGA and an opaque JPEG XL or JPEG 2000 store no alpha channel for a picture without transparency, as the
// AVIF, HEIC and WebP encoders do by themselves. Alpha: false drops the channel of any picture.
public sealed record BmpOptions(bool Alpha) : FormatOptions;

public sealed record TgaOptions(bool Alpha, bool Rle) : FormatOptions;

// A PPM without alpha and a PAM with it.
public sealed record PnmOptions(PixelDepthOption Depth, bool Alpha) : FormatOptions;

public sealed record QoiOptions(bool Alpha) : FormatOptions;

public sealed record IcoOptions(IcoSizes Sizes) : FormatOptions;

/// <summary>
/// The sides of the square images an icon export writes. A side longer than the picture's longer one is left out, and a
/// picture smaller than all of the chosen ones is written once at its own size.
/// </summary>
[Flags]
public enum IcoSizes
{
    None = 0,
    S16 = 1,
    S24 = 2,
    S32 = 4,
    S48 = 8,
    S64 = 16,
    S128 = 32,
    S256 = 64,
}

// Bpc16 is written with 10 bits a channel in AVIF and HEIC, and with 16 in JPEG XL and JPEG 2000. Quality (0 to 100),
// Distance (0.1 to below 20) and Ratio (at least 1, a last ratio of 1 being lossless) mean nothing to a lossless export.
public sealed record AvifOptions(bool Lossless, int Quality, PixelDepthOption Depth) : FormatOptions;

public sealed record HeicOptions(int Quality, PixelDepthOption Depth) : FormatOptions;

public sealed record JpegXlOptions(bool Lossless, double Distance, PixelDepthOption Depth) : FormatOptions;

public sealed record Jpeg2000Options(bool Lossless, double Ratio, PixelDepthOption Depth) : FormatOptions;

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
