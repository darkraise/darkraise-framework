using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Editor.Dialogs;

public interface IExportOptionsPane
{
    FormatOptions ToFormatOptions();
}

public sealed class JpegOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private int _quality = 90;
    private ChromaSubsampling _subsampling = ChromaSubsampling.Y420;

    // The JPEG encoder maps 1-100 linearly onto 0.01-1.0; 0 is out of range.
    public int Quality
    {
        get => _quality;
        set => Set(ref _quality, Math.Clamp(value, 1, 100));
    }

    public ChromaSubsampling Subsampling
    {
        get => _subsampling;
        set => Set(ref _subsampling, value);
    }

    public FormatOptions ToFormatOptions() => new JpegOptions(Quality, Subsampling);
}

public sealed class PngOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;
    private bool _alpha = true;

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public bool Alpha
    {
        get => _alpha;
        set => Set(ref _alpha, value);
    }

    public FormatOptions ToFormatOptions() => new PngOptions(Depth, Alpha);
}

public sealed class TiffOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private TiffCompression _compression = TiffCompression.Lzw;
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;

    public TiffCompression Compression
    {
        get => _compression;
        set => Set(ref _compression, value);
    }

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public FormatOptions ToFormatOptions() => new TiffOptions(Compression, Depth);
}

// ExportService encodes WebP through the codec of the host's EngineOptions.Codecs that encodes webp, the default
// registry's WebPCodec unless the host replaces it; without one the WebP row is listed unsupported and an export throws
// CodecUnavailableException.
public sealed class WebPOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _lossless;
    private int _quality = 80;

    public bool Lossless
    {
        get => _lossless;
        set => Set(ref _lossless, value);
    }

    public int Quality
    {
        get => _quality;
        set => Set(ref _quality, Math.Clamp(value, 1, 100));
    }

    public FormatOptions ToFormatOptions() => new WebPOptions(Lossless, Quality);
}

public sealed class GifOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _dither;

    public bool Dither
    {
        get => _dither;
        set => Set(ref _dither, value);
    }

    public FormatOptions ToFormatOptions() => new GifOptions(Dither);
}

public sealed record ExportFormatOption(
    string FormatId,
    string Label,
    string Extension,
    bool IsSupported,
    string? UnsupportedNote
);

public static class ExportFormats
{
    private static readonly (string Id, string Label, string Extension)[] Rows =
    [
        ("jpeg", "JPEG", ".jpg"),
        ("png", "PNG", ".png"),
        ("tiff", "TIFF", ".tif"),
        ("gif", "GIF", ".gif"),
        ("webp", "WebP", ".webp"),
    ];

    // Every row is always listed; one no codec in the registry encodes is offered disabled with the note naming
    // what it needs.
    public static ImmutableArray<ExportFormatOption> For(
        global::Darkraise.Imaging.Codecs.CodecRegistry registry,
        string? webPUnavailableNote = null
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        return
        [
            .. Rows.Select(row =>
            {
                bool supported = registry.Find(row.Id, global::Darkraise.Imaging.Codecs.CodecCapabilities.Encode) is not null;
                string? note =
                    supported ? null
                    : row.Id == "webp" ? webPUnavailableNote ?? ExportService.NoWebPEncoderNote
                    : $"{row.Label} export needs a codec that encodes {row.Id} (EngineOptions.Codecs).";
                return new ExportFormatOption(row.Id, row.Label, row.Extension, supported, note);
            }),
        ];
    }
}
